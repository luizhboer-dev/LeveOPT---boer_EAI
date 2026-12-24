using System.Globalization;

namespace Leve.Core;

/// <summary>Um monitor ativo: taxa atual e a maior taxa que ele aceita NA RESOLUÇÃO ATUAL.</summary>
public sealed record DisplayInfo(string DeviceName, string Description, int Width, int Height, int CurrentHz, int MaxHz)
{
    /// <summary>Margem de 5 Hz: um modo 59,94 aparece como 59 e 60 e não é "taxa errada".</summary>
    public bool BelowMax => MaxHz - CurrentHz >= 5;
}

/// <summary>Um pente de memória lido do SMBIOS (tipo 17).</summary>
public sealed record MemoryModule(int SizeMb, int RatedMts, int ConfiguredMts, MemoryKind Kind);

public enum MemoryKind { Unknown, Ddr3, Ddr4, Ddr5, Lpddr4, Lpddr5 }

public enum DiagnosticLevel { Ok, Info, Warn }

/// <summary>Uma linha da tela > diagnóstico. FixTweakId aponta para o ajuste que corrige (quando o Leve consegue).</summary>
public sealed record DiagnosticItem(string Title, string Detail, DiagnosticLevel Level, string? FixTweakId = null);

public sealed record DriveSpace(string Name, long FreeBytes, long TotalBytes, bool HasGames);

public sealed record DiagnosticInput(
    IReadOnlyList<DisplayInfo> Displays,
    IReadOnlyList<MemoryModule> Memory,
    DateTime? GpuDriverDate,
    string? GpuName,
    IReadOnlyList<DriveSpace> Drives,
    bool IsLaptop,
    DateTime Now)
{
    // v1.3. Null = não foi possível ler: nada é dito, para nunca acusar um problema que não foi visto.
    public CpuInfo? Cpu { get; init; }
    public IReadOnlyList<GpuBar> GpuBars { get; init; } = [];
    public RamUse? Ram { get; init; }
    public StabilityEvents? Stability { get; init; }
    public string? ActivePowerScheme { get; init; }
    public bool? SecureBoot { get; init; }
    public bool? Tpm2 { get; init; }

    /// <summary>Integridade de memória (HVCI) rodando agora, e não só configurada.</summary>
    public bool? MemoryIntegrity { get; init; }
    public IReadOnlyList<RegistryFinding>? Registry { get; init; }
}

public sealed record CpuInfo(string Name, int Cores, int Threads);

/// <summary>Memória de vídeo e a maior janela dela que o processador enxerga no barramento PCI Express.</summary>
public sealed record GpuBar(string Name, ulong VramBytes, ulong LargestWindowBytes)
{
    public bool CoversVram => VramBytes > 0 && LargestWindowBytes >= VramBytes / 10 * 9;
}

public sealed record ProcessRam(string Name, long Mb);

public sealed record RamUse(long TotalMb, long AvailableMb, IReadOnlyList<ProcessRam> Top);

/// <summary>Eventos dos últimos 30 dias no log do Windows.</summary>
public sealed record StabilityEvents(int UnexpectedShutdowns, int BlueScreens, int HardwareErrors, int DisplayResets)
{
    public bool Any => UnexpectedShutdowns + BlueScreens + HardwareErrors + DisplayResets > 0;
}

public static class Diagnostics
{
    public static string RefreshTweakId(DisplayInfo display) =>
        "display.refresh." + new string(display.DeviceName.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>
    /// Monitor abaixo da taxa nativa (ex.: 60 Hz num monitor de 144 Hz). Fora de perfil de propósito: trocar o modo
    /// de vídeo pede confirmação na tela ("manter / voltar em 15 s"), como o próprio Windows faz.
    /// </summary>
    public static Tweak RefreshTweak(DisplayInfo display) => new()
    {
        Id = RefreshTweakId(display),
        Title = $"Monitor {display.Description}: {display.CurrentHz} Hz → {display.MaxHz} Hz",
        Area = Area.Gaming,
        Description = $"O monitor aceita {display.MaxHz} Hz em {display.Width}×{display.Height}, mas está em {display.CurrentHz} Hz. "
                      + "Não muda o FPS do jogo; muda o quanto dele você VÊ: imagem mais fluida e menos latência.",
        Profiles = Profiles.None,
        Risk = Risk.Low,
        Impact = Impact.Latency,
        Strength = 3,
        Gain = $"fluidez: até {display.MaxHz} quadros/s visíveis em vez de {display.CurrentHz}",
        Note = "aplicado pela tela > diagnóstico, com confirmação; se a imagem não voltar, ela retorna sozinha em 15 s",
        Actions = [new SetValue(Target.Display(display.DeviceName), StateValue.DWord((uint)display.MaxHz))],
    };

    public const string BalancedPlanTweakId = "power.balanced-x3d";

    /// <summary>Volta ao plano Equilibrado, o único que deixa o Windows estacionar o chip sem cache 3D durante o jogo.</summary>
    public static Tweak BalancedPlanTweak { get; } = new()
    {
        Id = BalancedPlanTweakId,
        Title = "Plano Equilibrado (Ryzen X3D de dois chips)",
        Area = Area.Power,
        Description = "Ativa o plano Equilibrado do Windows.",
        Profiles = Profiles.None,
        Impact = Impact.Fps,
        Gain = "o jogo volta a rodar no chip com cache 3D",
        Actions = [new SetValue(Target.Power(LevePlan.ActiveSchemeSetting), StateValue.Text(LevePlan.Balanced))],
    };

    public static IReadOnlyList<DiagnosticItem> Build(DiagnosticInput input)
    {
        var items = new List<DiagnosticItem>();
        AddStability(items, input.Stability); // primeiro: ajustar um PC instável só esconde o problema
        AddCpu(items, input);
        AddGpuBars(items, input.GpuBars);
        AddRam(items, input.Ram);
        AddFirmwareSecurity(items, input);
        if (input.MemoryIntegrity == true)
        {
            items.Add(new DiagnosticItem("Integridade de memória ligada",
                "protege contra drivers maliciosos e custa FPS quando a CPU é o limite: cerca de 5% na média e até 10% no pior jogo, em 1080p com RTX 4090 (Tom's Hardware, 2023); "
                + "com a placa de vídeo no limite, quase nada. É uma troca de segurança por FPS: a opção aparece na caixa vermelha ao aplicar um perfil e nunca vem marcada.",
                DiagnosticLevel.Info));
        }

        // ── Monitores ──────────────────────────────────────────────────────────
        foreach (var d in input.Displays)
        {
            items.Add(d.BelowMax
                ? new DiagnosticItem($"Monitor {d.Description} em {d.CurrentHz} Hz",
                    $"ele aceita {d.MaxHz} Hz nesta resolução ({d.Width}×{d.Height}). É o maior ganho de fluidez possível.",
                    DiagnosticLevel.Warn, RefreshTweakId(d))
                : new DiagnosticItem($"Monitor {d.Description} em {d.CurrentHz} Hz", "já está na taxa máxima.", DiagnosticLevel.Ok));

            if (d.MaxHz >= 100)
            {
                items.Add(new DiagnosticItem($"Limite de FPS para {d.MaxHz} Hz",
                    $"com G-Sync/FreeSync, limite o FPS entre {ReflexCap(d.MaxHz)} e {d.MaxHz - 3} (no jogo ou no painel NVIDIA/AMD) e ligue Reflex/Anti-Lag quando o jogo tiver: "
                    + "menos latência e frametime estável. Sem VRR, ignore.",
                    DiagnosticLevel.Info));
            }
        }

        // ── Memória ────────────────────────────────────────────────────────────
        var installed = input.Memory.Where(m => m.SizeMb > 0).ToList();
        if (installed.Count > 0)
        {
            // Alguns firmwares informam MHz (1600 para DDR4-3200): metade da taxa nominal vira MT/s.
            var configured = installed.Min(m =>
                m.ConfiguredMts <= 0 ? m.RatedMts :
                m.RatedMts > 0 && m.ConfiguredMts * 2 <= m.RatedMts ? m.ConfiguredMts * 2 :
                m.ConfiguredMts);
            var kind = installed[0].Kind;
            var totalGb = installed.Sum(m => m.SizeMb) / 1024.0;
            var summary = $"{installed.Count} pente(s), {totalGb.ToString("0.#", CultureInfo.InvariantCulture)} GB {KindName(kind)} a {configured} MT/s";

            if (!input.IsLaptop && IsJedecDefault(kind, configured))
            {
                items.Add(new DiagnosticItem("RAM na velocidade padrão",
                    summary + ". Kits gamer costumam ser bem mais rápidos (DDR4 3200–3600, DDR5 6000+). Se a etiqueta do seu pente "
                    + "indica mais, ligue o XMP (Intel) ou EXPO (AMD) no BIOS: 5–15% de FPS em jogos limitados pela CPU. O Leve não mexe no BIOS.",
                    DiagnosticLevel.Warn));
            }
            else
            {
                items.Add(new DiagnosticItem("Memória", summary + ".", DiagnosticLevel.Ok));
            }

            if (installed.Count == 1 && !input.IsLaptop)
            {
                items.Add(new DiagnosticItem("Memória em canal único",
                    "só um pente: a placa-mãe roda em single channel. "
                    + (input.Cpu is { } cpu && CpuRules.IsX3D(cpu.Name)
                        ? "No seu X3D o cache compensa quase tudo: dois pentes iguais renderam cerca de 3% na média de 13 jogos com o 9800X3D (Tom's Hardware). O ganho maior é ter mais RAM livre."
                        : "Dois pentes iguais (dual channel) dão 10–20% em jogos limitados pela CPU."),
                    DiagnosticLevel.Info));
            }
        }

        // ── Driver de vídeo ────────────────────────────────────────────────────
        if (input.GpuDriverDate is { } driverDate)
        {
            var age = (input.Now - driverDate).TotalDays;
            items.Add(age > 180
                ? new DiagnosticItem($"Driver de vídeo de {driverDate:dd'/'MM'/'yyyy}",
                    $"{input.GpuName ?? "GPU"}: o driver tem {age / 30:0} meses. Drivers novos trazem otimizações por jogo; atualize pelo app da NVIDIA/AMD/Intel.",
                    DiagnosticLevel.Warn)
                : new DiagnosticItem($"Driver de vídeo de {driverDate:dd'/'MM'/'yyyy}", $"{input.GpuName ?? "GPU"}: recente.", DiagnosticLevel.Ok));
        }

        // ── Disco ──────────────────────────────────────────────────────────────
        foreach (var drive in input.Drives.Where(d => d.TotalBytes > 0))
        {
            var freePercent = 100.0 * drive.FreeBytes / drive.TotalBytes;
            if (freePercent < 10)
            {
                items.Add(new DiagnosticItem($"Disco {drive.Name} quase cheio ({freePercent:0}% livre)",
                    (drive.HasGames ? "tem jogos instalados: " : string.Empty)
                    + "SSD muito cheio fica mais lento para gravar e o Windows perde espaço para cache e atualizações. Use > limpeza ou libere espaço.",
                    DiagnosticLevel.Warn));
            }
        }

        // ── Registro ───────────────────────────────────────────────────────────
        if (input.Registry is { } findings)
        {
            if (findings.Count == 0)
                items.Add(new DiagnosticItem("Registro sem ajustes suspeitos", "nenhum valor de outros otimizadores nos pontos que afetam jogos.", DiagnosticLevel.Ok));
            items.AddRange(findings.Select(f => new DiagnosticItem("Registro: " + f.Title, f.Detail, f.Level, f.Fix.Id)));
        }

        return items;
    }

    /// <summary>Teto que o NVIDIA Reflex usa com VRR: Hz × 3600 / (Hz + 3600).</summary>
    private static int ReflexCap(int hz) => (int)Math.Round(hz * 3600.0 / (hz + 3600));

    private static void AddStability(List<DiagnosticItem> items, StabilityEvents? events)
    {
        if (events is null) return;
        if (!events.Any)
        {
            items.Add(new DiagnosticItem("Sem quedas em 30 dias", "nenhum desligamento inesperado, tela azul ou erro de hardware registrado.", DiagnosticLevel.Ok));
            return;
        }

        var parts = new List<string>();
        if (events.UnexpectedShutdowns > 0) parts.Add($"{events.UnexpectedShutdowns} desligamento(s) inesperado(s)");
        if (events.BlueScreens > 0) parts.Add($"{events.BlueScreens} tela(s) azul(is)");
        if (events.HardwareErrors > 0) parts.Add($"{events.HardwareErrors} erro(s) de hardware (WHEA)");
        if (events.DisplayResets > 0) parts.Add($"{events.DisplayResets} queda(s) do driver de vídeo");
        items.Add(new DiagnosticItem("Instabilidade em 30 dias: " + string.Join(", ", parts),
            "resolva isto antes de buscar FPS e não faça overclock. "
            + (events.HardwareErrors > 0 ? "Erro WHEA aponta para CPU, RAM ou overclock: volte a BIOS ao padrão e teste. " : string.Empty)
            + (events.DisplayResets > 0 ? "Queda do driver de vídeo: reinstale o driver com instalação limpa. " : string.Empty)
            + "Desligar pelo botão e falta de luz também contam como desligamento inesperado.",
            DiagnosticLevel.Warn));
    }

    private static void AddCpu(List<DiagnosticItem> items, DiagnosticInput input)
    {
        if (input.Cpu is not { } cpu) return;

        if (cpu.Cores > 0 && CpuRules.HasSmt(cpu.Name))
        {
            items.Add(cpu.Threads <= cpu.Cores
                ? new DiagnosticItem($"SMT/Hyper-Threading desligado ({cpu.Cores} núcleos, {cpu.Threads} threads)",
                    "algo na BIOS desligou metade das threads. Em placas ASUS costuma ser o Turbo Game Mode; na Gigabyte, o X3D Turbo Mode; "
                    + "ou SMT Control em Disabled. Alguns jogos ganham um pouco assim e outros perdem: deixe em Auto e meça A e B em > fps.",
                    DiagnosticLevel.Warn)
                : new DiagnosticItem("SMT/Hyper-Threading ligado", $"{cpu.Cores} núcleos, {cpu.Threads} threads.", DiagnosticLevel.Ok));
        }

        if (CpuRules.IsDualCcdX3D(cpu.Name) && input.ActivePowerScheme is { } scheme
            && !scheme.Equals(LevePlan.Balanced, StringComparison.OrdinalIgnoreCase))
        {
            items.Add(new DiagnosticItem("Plano de energia errado para o seu X3D",
                "este processador tem dois chips e só um tem o cache 3D. No plano Equilibrado o Windows estaciona o outro durante o jogo; "
                + "planos de alto desempenho podem impedir isso e o jogo cai no chip errado.",
                DiagnosticLevel.Warn, BalancedPlanTweakId));
        }
    }

    private static void AddGpuBars(List<DiagnosticItem> items, IReadOnlyList<GpuBar> bars)
    {
        const ulong gb = 1UL << 30;
        foreach (var bar in bars.Where(b => b.VramBytes >= 3 * gb)) // vídeo integrado não usa Resizable BAR
        {
            items.Add(bar.CoversVram
                ? new DiagnosticItem("Resizable BAR ligado", $"{bar.Name}: o processador acessa os {bar.VramBytes / (double)gb:0} GB da placa.", DiagnosticLevel.Ok)
                : new DiagnosticItem("Resizable BAR não confirmado",
                    $"{bar.Name}: o Windows não mostrou uma janela do tamanho da memória da placa. Confira no AMD Software (Smart Access Memory) "
                    + "ou no NVIDIA App antes de mexer na BIOS. Lá, as opções são Above 4G Decoding e Resize BAR.",
                    DiagnosticLevel.Info));
        }
    }

    private static void AddRam(List<DiagnosticItem> items, RamUse? ram)
    {
        if (ram is null || ram.TotalMb <= 0) return;
        var free = (ram.AvailableMb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
        if (ram.AvailableMb >= 4096)
        {
            items.Add(new DiagnosticItem($"RAM livre: {free} GB", "suficiente para abrir o jogo.", DiagnosticLevel.Ok));
            return;
        }
        var top = string.Join(", ", ram.Top.Select(p => $"{p.Name} ({p.Mb} MB)"));
        items.Add(new DiagnosticItem($"RAM livre: só {free} GB",
            "com pouca RAM o jogo troca dados com o SSD e engasga. " + (top.Length > 0 ? $"Quem mais usa agora: {top}. Feche o que não precisar." : "Feche programas antes de jogar.")
            + " O Modo Xbox do Windows 11 (Configurações > Jogos) economizou cerca de 600 MB num teste, sem mudar o FPS.",
            DiagnosticLevel.Warn));
    }

    private static void AddFirmwareSecurity(List<DiagnosticItem> items, DiagnosticInput input)
    {
        if (input.SecureBoot == false || input.Tpm2 == false)
        {
            var missing = string.Join(" e ", new[] { input.SecureBoot == false ? "Secure Boot" : null, input.Tpm2 == false ? "TPM 2.0" : null }.OfType<string>());
            items.Add(new DiagnosticItem($"Secure Boot/TPM: {missing} desligado",
                "Call of Duty e Battlefield 6 exigem os dois. Antes de ligar na BIOS, abra msinfo32 e confira se o \"Modo da BIOS\" é UEFI; se for Herdado, ligar o Secure Boot impede o Windows de iniciar.",
                DiagnosticLevel.Warn));
        }
        else if (input.SecureBoot == true && input.Tpm2 == true)
        {
            items.Add(new DiagnosticItem("Secure Boot e TPM 2.0 ligados", "como Call of Duty e Battlefield 6 exigem.", DiagnosticLevel.Ok));
        }
    }

    /// <summary>Velocidades JEDEC "de fábrica" sem XMP/EXPO.</summary>
    public static bool IsJedecDefault(MemoryKind kind, int mts) => kind switch
    {
        MemoryKind.Ddr4 => mts is > 0 and <= 2666,
        MemoryKind.Ddr5 => mts is > 0 and <= 4800,
        _ => false,
    };

    private static string KindName(MemoryKind kind) => kind switch
    {
        MemoryKind.Ddr3 => "DDR3",
        MemoryKind.Ddr4 => "DDR4",
        MemoryKind.Ddr5 => "DDR5",
        MemoryKind.Lpddr4 => "LPDDR4",
        MemoryKind.Lpddr5 => "LPDDR5",
        _ => "RAM",
    };
}

/// <summary>Leitura dos pentes de memória a partir da tabela SMBIOS bruta (GetSystemFirmwareTable 'RSMB').</summary>
public static class Smbios
{
    private const byte MemoryDeviceType = 17;
    private const byte EndOfTable = 127;

    public static IReadOnlyList<MemoryModule> ParseMemory(byte[] raw)
    {
        var modules = new List<MemoryModule>();
        if (raw.Length < 8) return modules;

        // RawSMBIOSData: 4 bytes de versão + DWORD tamanho, depois as estruturas.
        var length = BitConverter.ToInt32(raw, 4);
        var end = Math.Min(raw.Length, 8 + Math.Max(0, length));
        var offset = 8;

        while (offset + 4 <= end)
        {
            var type = raw[offset];
            var formatted = raw[offset + 1];
            if (formatted < 4 || offset + formatted > end) break;

            if (type == MemoryDeviceType && formatted >= 0x17)
                modules.Add(ParseMemoryDevice(raw, offset, formatted));
            if (type == EndOfTable) break;

            // Pula a área formatada e a lista de strings (termina em dois zeros).
            var next = offset + formatted;
            while (next + 1 < end && !(raw[next] == 0 && raw[next + 1] == 0)) next++;
            offset = next + 2;
        }
        return modules;
    }

    private static MemoryModule ParseMemoryDevice(byte[] raw, int offset, int formatted)
    {
        int Word(int at) => at + 2 <= formatted ? BitConverter.ToUInt16(raw, offset + at) : 0;
        int DWord(int at) => at + 4 <= formatted ? (int)BitConverter.ToUInt32(raw, offset + at) : 0;

        // Tamanho: 0 = vazio; 0xFFFF = desconhecido; 0x7FFF = usar o tamanho estendido (em MB).
        var size = Word(0x0C);
        var sizeMb = size switch
        {
            0 or 0xFFFF => 0,
            0x7FFF => DWord(0x1C),
            _ when (size & 0x8000) != 0 => (size & 0x7FFF) / 1024, // valor em KB
            _ => size,
        };

        var kind = raw[offset + 0x12] switch
        {
            0x18 => MemoryKind.Ddr3,
            0x1A => MemoryKind.Ddr4,
            0x22 => MemoryKind.Ddr5,
            0x1E => MemoryKind.Lpddr4,
            0x23 => MemoryKind.Lpddr5,
            _ => MemoryKind.Unknown,
        };

        // 0xFFFF = usar o campo estendido de 32 bits (SMBIOS 3.3+).
        var rated = Word(0x15);
        if (rated == 0xFFFF) rated = DWord(0x54);
        var configured = Word(0x20);
        if (configured == 0xFFFF) configured = DWord(0x58);

        return new MemoryModule(sizeMb, rated, configured, kind);
    }
}
