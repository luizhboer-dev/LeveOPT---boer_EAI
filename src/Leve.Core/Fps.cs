using System.Globalization;
using System.Text.Json;

namespace Leve.Core;

/// <summary>Resumo de uma captura do PresentMon. Temperaturas são null quando o hardware não informa.</summary>
public sealed record FrameStats(
    int Frames,
    double AvgFps,
    double OnePercentLowFps,
    double P99FrameTimeMs,
    IReadOnlyList<double> SegmentFps,
    double? GpuTempMax,
    double? CpuTempMax)
{
    /// <summary>Do início do quadro até ele aparecer na tela, em média (ms). Null se o PresentMon não informou.</summary>
    public double? LatencyMs { get; init; }

    /// <summary>Latência média por trecho da captura, para medir o ruído.</summary>
    public IReadOnlyList<double>? SegmentLatency { get; init; }

    /// <summary>Do toque no mouse/teclado até a tela, em média (ms), quando houve entradas suficientes.</summary>
    public double? InputLatencyMs { get; init; }

    /// <summary>Parte do tempo em que a placa de vídeo esteve ocupada (0 a 1).</summary>
    public double? GpuBusyShare { get; init; }

    /// <summary>O que segura o FPS nesta captura.</summary>
    public string Bottleneck => GpuBusyShare switch
    {
        null => string.Empty,
        >= 0.93 => "limite: placa de vídeo",
        >= 0.85 => "CPU e GPU equilibradas",
        _ => "limite: CPU, RAM ou um teto de FPS",
    };

    /// <summary>O que fazer com o resultado. Vazio quando o PresentMon não informou o uso da placa de vídeo.</summary>
    public string Advice => GpuBusyShare switch
    {
        null => string.Empty,
        >= 0.93 => "a placa de vídeo está no máximo: a fila de quadros enche e a latência sobe. Ligue Reflex/Anti-Lag no jogo ou limite o FPS um pouco abaixo desta média; para mais FPS, baixe os gráficos ou use FSR/DLSS.",
        >= 0.85 => "CPU e placa de vídeo estão perto do limite juntas: bom ponto. Para mais FPS, seria preciso aliviar as duas.",
        _ => "a placa de vídeo está sobrando: baixar os gráficos quase não muda o FPS. Se não há limite de FPS ligado, quem segura é a CPU ou a RAM; veja > diagnóstico.",
    };

    public static FrameStats? Compute(PresentMonData data)
    {
        const int minimumInputs = 30;
        const int segments = 6;
        if (Compute(data.FrameTimes, data.GpuTemps, data.CpuTemps, segments) is not { } stats) return null;

        var latency = data.DisplayLatencies.Where(l => l is > 0 and < 1000).ToList();
        var hasLatency = latency.Count >= segments * 10;
        var input = data.InputLatencies.Where(l => l is > 0 and < 1000).ToList();
        var frameTotal = data.FrameTimes.Sum();
        return stats with
        {
            LatencyMs = hasLatency ? latency.Average() : null,
            SegmentLatency = hasLatency ? latency.Chunk((latency.Count + segments - 1) / segments).Select(c => c.Average()).ToList() : null,
            InputLatencyMs = input.Count >= minimumInputs ? input.Average() : null,
            GpuBusyShare = data.GpuBusy.Count > 0 && frameTotal > 0 ? Math.Clamp(data.GpuBusy.Sum() / frameTotal, 0, 1) : null,
        };
    }

    public static FrameStats? Compute(IReadOnlyList<double> frameTimesMs, IReadOnlyList<double>? gpuTemps = null,
        IReadOnlyList<double>? cpuTemps = null, int segments = 6)
    {
        // Descarta lixo: frames de 0 ms ou travadas acima de 1 s (tela de carregamento) distorcem a média.
        var frames = frameTimesMs.Where(f => f > 0 && f < 1000).ToList();
        if (frames.Count < segments * 10) return null; // amostra pequena demais para concluir algo

        var avgFps = 1000.0 / frames.Average();
        var sorted = frames.OrderBy(f => f).ToList();
        var p99 = sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(sorted.Count * 0.99) - 1)];

        var size = frames.Count / segments;
        var segmentFps = Enumerable.Range(0, segments)
            .Select(i => 1000.0 / frames.Skip(i * size).Take(i == segments - 1 ? frames.Count - i * size : size).Average())
            .ToList();

        return new FrameStats(frames.Count, avgFps, 1000.0 / p99, p99, segmentFps, Max(gpuTemps), Max(cpuTemps));
    }

    private static double? Max(IReadOnlyList<double>? values)
    {
        var valid = values?.Where(v => v > 0 && v < 150).ToList();
        return valid is { Count: > 0 } ? valid.Max() : null;
    }
}

public enum CaptureLabel { A, B }

public sealed record CaptureRecord(CaptureLabel Label, string Game, DateTimeOffset At, int Seconds, FrameStats Stats);

public enum FpsVerdict { Better, Worse, Inconclusive }

public static class FpsComparison
{
    /// <summary>
    /// B (com otimização) contra A (sem). Só declara melhora/piora se a diferença passar de 3% E do ruído medido
    /// (variação entre os trechos de cada captura). O 1% low não pode cair junto.
    /// Latência conta igual: se ela sobe mais que 5%, 0,5 ms e o ruído, o resultado é "piorou" mesmo com FPS maior.
    /// </summary>
    public static (FpsVerdict Verdict, string Text) Compare(FrameStats a, FrameStats b)
    {
        var deltaAvg = (b.AvgFps - a.AvgFps) / a.AvgFps;
        var deltaLow = (b.OnePercentLowFps - a.OnePercentLowFps) / a.OnePercentLowFps;
        var noise = 2 * Math.Sqrt(Variance(a.SegmentFps) / a.SegmentFps.Count + Variance(b.SegmentFps) / b.SegmentFps.Count) / a.AvgFps;
        var threshold = Math.Max(0.03, noise);

        var deltaLatency = a.LatencyMs is { } la && b.LatencyMs is { } lb ? lb - la : (double?)null;
        var latencyNoise = Math.Max(0.5, Math.Max(0.05 * (a.LatencyMs ?? 0), 2 * StandardError(a.SegmentLatency, b.SegmentLatency)));

        var verdict =
            deltaLatency > latencyNoise || deltaAvg < -threshold || deltaLow < -threshold ? FpsVerdict.Worse :
            deltaAvg > threshold || deltaLatency < -latencyNoise ? FpsVerdict.Better :
            FpsVerdict.Inconclusive;

        var text = verdict switch
        {
            FpsVerdict.Better => "melhorou",
            FpsVerdict.Worse => "piorou",
            _ => "inconclusivo",
        };
        var latencyText = deltaLatency is { } d
            ? $" · latência {(d >= 0 ? "+" : "−")}{Math.Abs(d).ToString("0.0", CultureInfo.InvariantCulture)} ms"
            : string.Empty;
        return (verdict, $"{text} · média {Signed(deltaAvg)} · 1% low {Signed(deltaLow)}{latencyText} · ruído ±{(threshold * 100).ToString("0.0", CultureInfo.InvariantCulture)}%");
    }

    private static double StandardError(IReadOnlyList<double>? a, IReadOnlyList<double>? b) =>
        a is null || b is null ? 0 : Math.Sqrt(Variance(a) / a.Count + Variance(b) / b.Count);

    private static double Variance(IReadOnlyList<double> values)
    {
        if (values.Count < 2) return 0;
        var mean = values.Average();
        return values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1);
    }

    private static string Signed(double ratio) =>
        (ratio >= 0 ? "+" : "−") + Math.Abs(ratio * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

/// <summary>As colunas do CSV que o Leve usa. Cada lista só tem os quadros em que o valor existe ("NA" é pulado).</summary>
public sealed record PresentMonData
{
    public List<double> FrameTimes { get; init; } = [];
    public List<double> DisplayLatencies { get; init; } = [];
    public List<double> InputLatencies { get; init; } = [];
    public List<double> GpuBusy { get; init; } = [];
    public List<double> GpuTemps { get; init; } = [];
    public List<double> CpuTemps { get; init; } = [];
}

/// <summary>Leitura do CSV do PresentMon 1.x e 2.x (nomes de coluna variam entre versões).</summary>
public static class PresentMonCsv
{
    private static readonly string[] FrameTimeColumns = ["MsBetweenPresents", "msBetweenPresents", "FrameTime"];
    private static readonly string[] GpuTempColumns = ["GPUTemperature", "GpuTemperature"];
    private static readonly string[] CpuTempColumns = ["CPUTemperature", "CpuTemperature"];

    private static readonly string[] LatencyColumns = ["DisplayLatency", "MsDisplayLatency"];
    private static readonly string[] InputColumns = ["MsAllInputToPhotonLatency", "AllInputToPhotonLatency"];
    private static readonly string[] GpuBusyColumns = ["MsGPUBusy", "GPUBusy", "msGPUActive"];

    public static (List<double> FrameTimes, List<double> GpuTemps, List<double> CpuTemps) Parse(IEnumerable<string> lines)
    {
        var data = Read(lines);
        return (data.FrameTimes, data.GpuTemps, data.CpuTemps);
    }

    public static PresentMonData Read(IEnumerable<string> lines)
    {
        var data = new PresentMonData();
        int frameIndex = -1, gpuIndex = -1, cpuIndex = -1, latencyIndex = -1, inputIndex = -1, busyIndex = -1;

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var cells = line.Split(',');

            if (frameIndex < 0)
            {
                frameIndex = IndexOf(cells, FrameTimeColumns);
                gpuIndex = IndexOf(cells, GpuTempColumns);
                cpuIndex = IndexOf(cells, CpuTempColumns);
                latencyIndex = IndexOf(cells, LatencyColumns);
                inputIndex = IndexOf(cells, InputColumns);
                busyIndex = IndexOf(cells, GpuBusyColumns);
                continue; // linha de cabeçalho (ou lixo antes dele)
            }

            if (TryCell(cells, frameIndex, out var ft)) data.FrameTimes.Add(ft);
            if (TryCell(cells, gpuIndex, out var g)) data.GpuTemps.Add(g);
            if (TryCell(cells, cpuIndex, out var c)) data.CpuTemps.Add(c);
            if (TryCell(cells, latencyIndex, out var l)) data.DisplayLatencies.Add(l);
            if (TryCell(cells, inputIndex, out var i)) data.InputLatencies.Add(i);
            if (TryCell(cells, busyIndex, out var b)) data.GpuBusy.Add(b);
        }
        return data;
    }

    private static int IndexOf(string[] header, string[] names)
    {
        for (var i = 0; i < header.Length; i++)
            if (names.Contains(header[i].Trim(), StringComparer.Ordinal)) return i;
        return -1;
    }

    private static bool TryCell(string[] cells, int index, out double value)
    {
        value = 0;
        return index >= 0 && index < cells.Length
            && double.TryParse(cells[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}

/// <summary>Capturas guardadas em %LOCALAPPDATA%\Leve\fps.json (as 50 mais recentes).</summary>
public sealed class CaptureStore(string path)
{
    public List<CaptureRecord> Load()
    {
        try
        {
            return AtomicFile.ReadJson<List<CaptureRecord>>(path) ?? new List<CaptureRecord>();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Add(CaptureRecord record)
    {
        var all = Load();
        all.Add(record);
        AtomicFile.WriteJson(path, all.OrderByDescending(c => c.At).Take(50).ToList());
    }
}
