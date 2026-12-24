using System.Text.Json;
using Leve.Core;

namespace Leve.Core.Tests;

/// <summary>v1.3.1: o que a segunda revisão de desempenho mudou.</summary>
public class V131Tests
{
    private static readonly DiagnosticInput Empty = new([], [], null, null, [], false, new DateTime(2026, 12, 24));

    private static DiagnosticItem? Find(DiagnosticInput input, string text) =>
        Diagnostics.Build(input).FirstOrDefault(i => i.Title.Contains(text, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void MemoryIntegrity_IsReportedOnlyWhenRunning()
    {
        var on = Find(Empty with { MemoryIntegrity = true }, "Integridade de memória");
        Assert.Equal(DiagnosticLevel.Info, on!.Level); // troca de segurança por FPS: informa, não acusa
        Assert.Contains("segurança", on.Detail);
        Assert.Null(Find(Empty with { MemoryIntegrity = false }, "Integridade de memória"));
        Assert.Null(Find(Empty, "Integridade de memória"));
    }

    [Theory]
    [InlineData(0.98, "Anti-Lag")]
    [InlineData(0.60, "gráficos")]
    public void Advice_FollowsTheBottleneck(double gpuShare, string expected)
    {
        var frames = Enumerable.Repeat(5.0, 600).ToList();
        var stats = FrameStats.Compute(new PresentMonData { FrameTimes = frames, GpuBusy = frames.Select(f => f * gpuShare).ToList() })!;
        Assert.Contains(expected, stats.Advice);
    }

    [Fact]
    public void Advice_IsEmptyWithoutGpuData() =>
        Assert.Equal(string.Empty, FrameStats.Compute(new PresentMonData { FrameTimes = Enumerable.Repeat(5.0, 600).ToList() })!.Advice);

    [Fact]
    public void Journal_WrittenByOlderAgent_StillLoads()
    {
        const string old = """{"ProcessId":7,"StartTimeTicks":9,"OriginalPriority":32,"EcoApplied":true,"OriginalControlMask":null,"OriginalStateMask":null}""";
        var entry = JsonSerializer.Deserialize<DemotionJournalEntry>(old, JsonSnapshotStore.Json)!;
        Assert.Equal(7, entry.ProcessId);
        Assert.Null(entry.OriginalMemoryPriority);
    }
}
