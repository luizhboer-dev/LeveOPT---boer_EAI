using Leve.Core;

namespace Leve.Core.Tests;

public class GameProfileTests
{
    private static readonly string[] LatencySuspects = ["power.leve-plan", "gaming.mmcss-10", "gaming.mpo-off"];

    [Fact]
    public void Latency_suspects_are_never_preselected()
    {
        Assert.All(LatencySuspects, id => Assert.Equal(Profiles.None, Catalog.Find(id)!.Profiles));
    }

    [Fact]
    public void Game_profile_is_low_risk_and_never_touches_services_or_apps()
    {
        var game = Catalog.All.Where(t => t.Profiles.HasFlag(Profiles.Game)).ToList();

        Assert.True(game.Count >= 8);
        Assert.All(game, t =>
        {
            Assert.Equal(Risk.Low, t.Risk);
            Assert.False(t.OptIn, t.Id);
            Assert.All(t.Actions, a => Assert.True(a.Target.Type == TargetType.Registry, t.Id));
        });
    }

    [Fact]
    public void Dynamic_gaming_tweaks_enter_the_game_profile()
    {
        var (startup, _) = DynamicCatalog.FromStartup(
        [
            new StartupEntry("Steam", "steam.exe", StartupSource.UserRun),
            new StartupEntry("Docker Desktop", "docker.exe", StartupSource.UserRun),
        ]);
        Assert.True(startup[0].Profiles.HasFlag(Profiles.Game));
        Assert.False(startup[1].Profiles.HasFlag(Profiles.Game));
        Assert.True(AgentCatalog.Create(@"C:\Leve\Leve.Agent.exe").Profiles.HasFlag(Profiles.Game));
        Assert.True(HardwareCatalog.UsbAndPcie(LevePlan.Balanced)!.Profiles.HasFlag(Profiles.Game));
    }

    [Fact]
    public void Mmcss_uses_the_lowest_value_windows_really_accepts()
    {
        // Documentação do MMCSS: abaixo de 10 o Windows volta para 20.
        var action = Assert.IsType<SetValue>(Assert.Single(Catalog.Find("gaming.mmcss-10")!.Actions));
        Assert.Equal(StateValue.DWord(10), action.Value);
    }
}

public class CpuRulesTests
{
    [Theory]
    [InlineData("AMD Ryzen 9 7950X3D 16-Core Processor", true)]
    [InlineData("AMD Ryzen 9 9900X3D 12-Core Processor", true)]
    [InlineData("AMD Ryzen 9 9955HX3D 16-Core Processor", true)]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", false)]
    [InlineData("AMD Ryzen 7 9800X3D 8-Core Processor", false)]
    [InlineData("AMD Ryzen 9 7950X 16-Core Processor", false)]
    public void Dual_ccd_x3d_is_recognized(string name, bool expected) => Assert.Equal(expected, CpuRules.IsDualCcdX3D(name));

    [Theory]
    [InlineData("AMD Ryzen 7 7800X3D 8-Core Processor", true)]
    [InlineData("AMD Ryzen 5 5600 6-Core Processor", true)]
    [InlineData("AMD Ryzen 5 3500X 6-Core Processor", false)]
    [InlineData("13th Gen Intel(R) Core(TM) i7-13700K", true)]
    [InlineData("Intel(R) Core(TM) i7-9700K CPU @ 3.60GHz", false)]
    [InlineData("Intel(R) Core(TM) Ultra 7 265K", false)]
    public void Smt_support_is_only_claimed_when_known(string name, bool expected) => Assert.Equal(expected, CpuRules.HasSmt(name));

    [Fact]
    public void Leve_plan_is_hidden_on_dual_ccd_x3d_because_it_disables_core_parking()
    {
        var plan = Catalog.Find("power.leve-plan")!;
        Assert.False(plan.IsApplicable(new SystemFacts { IsDualCcdX3D = true }));
        Assert.True(plan.IsApplicable(new SystemFacts()));
    }
}

public class PowerIndexTests
{
    [Fact]
    public void Usb_and_pcie_change_only_the_plan_in_use_and_round_trip()
    {
        var tweak = HardwareCatalog.UsbAndPcie("381B4222-F694-41F0-9685-FF5BB260DF2E")!;
        Assert.Equal(3, tweak.Actions.Count);
        foreach (var action in tweak.Actions)
        {
            Assert.True(PowerIndex.TryParse(action.Target.Name, out var index));
            Assert.Equal(Guid.Parse(LevePlan.Balanced), index.Scheme);
            Assert.Equal(StateValue.DWord(0), Assert.IsType<SetValue>(action).Value);
        }
    }

    [Theory]
    [InlineData("active-scheme")]
    [InlineData("ac/x/y/z")]
    [InlineData("ac/381b4222-f694-41f0-9685-ff5bb260df2e/54533251-82be-4824-96c1-47b60b740d00/893dee8e-2bef-41e0-89c6-b55d0929964c")]
    public void Unknown_power_settings_are_rejected(string name) => Assert.False(PowerIndex.TryParse(name, out _));

    [Fact]
    public void Invalid_scheme_offers_nothing() => Assert.Null(HardwareCatalog.UsbAndPcie("lixo"));
}

public class GameRulesV13Tests
{
    [Theory]
    [InlineData("cod.exe", true)]
    [InlineData("cod25-cod.exe", true)]
    [InlineData("BF6.exe", true)]
    [InlineData("VALORANT-Win64-Shipping.exe", true)]
    [InlineData("codex.exe", false)]
    [InlineData("Cyberpunk2077.exe", false)]
    public void Kernel_anticheat_games_are_left_untouched(string exe, bool expected) => Assert.Equal(expected, GameRules.IsHandsOff(exe));

    [Fact]
    public void Battle_net_games_are_found_but_not_the_launcher()
    {
        const string uninstaller = @"""C:\ProgramData\Battle.net\Agent\Blizzard Uninstaller.exe"" --uid=auks";
        Assert.Equal(@"D:\Call of Duty", GameRules.BattleNetFolder(uninstaller, @"D:\Call of Duty\"));
        Assert.Null(GameRules.BattleNetFolder(uninstaller, @"C:\Program Files (x86)\Battle.net"));
        Assert.Null(GameRules.BattleNetFolder(@"C:\outro\uninstall.exe", @"D:\Call of Duty"));
        Assert.Null(GameRules.BattleNetFolder(uninstaller, @"D:\"));
        Assert.Null(GameRules.BattleNetFolder(uninstaller, null));
    }

    [Fact]
    public void Call_of_duty_bootstrapper_is_not_the_game()
    {
        var config = new AgentConfig { GameFolders = [@"D:\Call of Duty"] };
        Assert.False(GameRules.IsGame(@"D:\Call of Duty\_retail_\bootstrapper.exe", config));
        Assert.True(GameRules.IsGame(@"D:\Call of Duty\_retail_\cod.exe", config));
    }
}

public class LatencyTests
{
    private static PresentMonData Data(double frame, double latency, double gpuBusy, int count = 1200) => new()
    {
        FrameTimes = Enumerable.Repeat(frame, count).ToList(),
        DisplayLatencies = Enumerable.Repeat(latency, count).ToList(),
        GpuBusy = Enumerable.Repeat(gpuBusy, count).ToList(),
    };

    [Fact]
    public void Csv_reads_latency_and_gpu_busy_and_skips_na()
    {
        string[] csv =
        [
            "Application,MsBetweenPresents,MsGPUBusy,DisplayLatency,MsAllInputToPhotonLatency",
            "cod.exe,5.0,4.0,10.0,NA",
            "cod.exe,5.0,4.0,NA,18.5",
        ];
        var data = PresentMonCsv.Read(csv);
        Assert.Equal(2, data.FrameTimes.Count);
        Assert.Equal(new[] { 10.0 }, data.DisplayLatencies);
        Assert.Equal(new[] { 4.0, 4.0 }, data.GpuBusy);
        Assert.Equal(new[] { 18.5 }, data.InputLatencies);
    }

    [Fact]
    public void Same_fps_with_more_latency_is_worse()
    {
        var a = FrameStats.Compute(Data(5, 8, 4))!;
        var b = FrameStats.Compute(Data(5, 10, 4))!;

        Assert.Equal(8, a.LatencyMs);
        var (verdict, text) = FpsComparison.Compare(a, b);
        Assert.Equal(FpsVerdict.Worse, verdict);
        Assert.Contains("latência +2.0 ms", text);
    }

    [Fact]
    public void Same_fps_with_less_latency_is_better_and_tiny_changes_are_noise()
    {
        var a = FrameStats.Compute(Data(5, 10, 4))!;
        Assert.Equal(FpsVerdict.Better, FpsComparison.Compare(a, FrameStats.Compute(Data(5, 8, 4))!).Verdict);
        Assert.Equal(FpsVerdict.Inconclusive, FpsComparison.Compare(a, FrameStats.Compute(Data(5, 10.2, 4))!).Verdict);
    }

    [Fact]
    public void More_fps_with_more_latency_is_not_called_better()
    {
        var a = FrameStats.Compute(Data(5, 8, 4))!;
        var b = FrameStats.Compute(Data(4, 11, 4))!;
        Assert.Equal(FpsVerdict.Worse, FpsComparison.Compare(a, b).Verdict);
    }

    [Fact]
    public void Old_captures_without_latency_still_compare()
    {
        var old = FrameStats.Compute(Enumerable.Repeat(5.0, 1200).ToList())!;
        Assert.Null(old.LatencyMs);
        Assert.Equal(FpsVerdict.Inconclusive, FpsComparison.Compare(old, FrameStats.Compute(Data(5, 10, 4))!).Verdict);
    }

    [Theory]
    [InlineData(4.9, "placa de vídeo")]
    [InlineData(3.0, "CPU")]
    public void Bottleneck_follows_the_gpu_busy_share(double gpuBusy, string expected)
    {
        Assert.Contains(expected, FrameStats.Compute(Data(5, 8, gpuBusy))!.Bottleneck);
    }
}

public class RegistryAuditTests
{
    private const string Profile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private static readonly Target Responsiveness = Target.Reg(Hive.HKLM, Profile, "SystemResponsiveness");

    [Fact]
    public void Clean_windows_has_no_findings()
    {
        var system = new FakeSystem();
        Assert.Empty(RegistryAudit.Scan(system));

        system.Seed(Responsiveness, StateValue.DWord(20));
        system.Seed(Target.Reg(Hive.HKLM, Profile, "NetworkThrottlingIndex"), StateValue.DWord(10));
        system.Seed(Target.Reg(Hive.HKLM, Profile + @"\Tasks\Games", "Scheduling Category"), StateValue.Text("Medium"));
        system.Seed(Target.Reg(Hive.HKLM, @"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation"), StateValue.DWord(2));
        Assert.Empty(RegistryAudit.Scan(system));
    }

    [Theory]
    [InlineData(0u, DiagnosticLevel.Warn)]   // o Windows usa 20: o "ajuste" não faz nada
    [InlineData(9u, DiagnosticLevel.Warn)]
    [InlineData(10u, DiagnosticLevel.Info)]
    [InlineData(100u, DiagnosticLevel.Warn)] // desliga o MMCSS
    public void System_responsiveness_is_judged_by_what_windows_does_with_it(uint value, DiagnosticLevel level)
    {
        var system = new FakeSystem();
        system.Seed(Responsiveness, StateValue.DWord(value));
        Assert.Equal(level, Assert.Single(RegistryAudit.Scan(system)).Level);
    }

    [Fact]
    public void Fix_restores_only_what_was_changed_and_can_be_undone()
    {
        var system = new FakeSystem();
        var priority = Target.Reg(Hive.HKLM, Profile + @"\Tasks\Games", "Priority");
        var category = Target.Reg(Hive.HKLM, Profile + @"\Tasks\Games", "Scheduling Category");
        system.Seed(priority, StateValue.DWord(6));
        system.Seed(category, StateValue.Text("High"));

        var finding = Assert.Single(RegistryAudit.Scan(system));
        var fix = finding.Fix;
        Assert.Equal(2, fix.Actions.Count);
        Assert.Equal(Profiles.None, fix.Profiles);

        var engine = new TweakEngine(system, new MemoryStore());
        var snapshot = engine.Apply(engine.BuildPlan([fix]), "teste")!;
        Assert.Empty(RegistryAudit.Scan(system));

        engine.Revert(snapshot);
        Assert.Equal(StateValue.DWord(6), system.Read(priority));
        Assert.Equal(StateValue.Text("High"), system.Read(category));
    }

    [Fact]
    public void Small_mouse_queue_is_flagged_and_removed_but_a_large_one_is_fine()
    {
        var target = Target.Reg(Hive.HKLM, @"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize");
        var system = new FakeSystem();
        system.Seed(target, StateValue.DWord(16));
        var finding = Assert.Single(RegistryAudit.Scan(system));
        Assert.Equal(StateValue.Absent, Assert.IsType<SetValue>(Assert.Single(finding.Fix.Actions)).Value);

        system.Seed(target, StateValue.DWord(100));
        Assert.Empty(RegistryAudit.Scan(system));
    }

    [Fact]
    public void Unreadable_values_do_not_break_the_scan()
    {
        var system = new FakeSystem();
        system.FailReads.Add(Responsiveness.Key);
        Assert.Empty(RegistryAudit.Scan(system));
    }

    [Fact]
    public void Findings_have_unique_ids()
    {
        var ids = RegistryAudit.RuleIds;
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }
}

public class DiagnosticsV13Tests
{
    private const ulong Gb = 1UL << 30;

    private static IReadOnlyList<DiagnosticItem> Build(Func<DiagnosticInput, DiagnosticInput> change) =>
        Diagnostics.Build(change(new DiagnosticInput([], [], null, null, [], false, new DateTime(2026, 12, 24))));

    private static DiagnosticItem? Find(IEnumerable<DiagnosticItem> items, string text) =>
        items.FirstOrDefault(i => i.Title.Contains(text, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void Resizable_bar_is_on_when_a_window_covers_the_vram()
    {
        var items = Build(i => i with { GpuBars = [new GpuBar("RX 9070 GRE", 12 * Gb, 16 * Gb)] });
        Assert.Equal(DiagnosticLevel.Ok, Find(items, "Resizable BAR")!.Level);
    }

    [Theory]
    [InlineData(256UL << 20)]
    [InlineData(0UL)]
    public void Small_window_is_reported_as_unconfirmed_never_as_off(ulong window)
    {
        var item = Find(Build(i => i with { GpuBars = [new GpuBar("RX 9070 GRE", 12 * Gb, window)] }), "Resizable BAR")!;
        Assert.Equal(DiagnosticLevel.Info, item.Level);
        Assert.Contains("não confirmado", item.Title);
        Assert.DoesNotContain("desligado", item.Title + item.Detail);
    }

    [Fact]
    public void Smt_off_is_flagged_on_a_cpu_that_has_it()
    {
        var off = Build(i => i with { Cpu = new CpuInfo("AMD Ryzen 7 7800X3D 8-Core Processor", 8, 8) });
        Assert.Equal(DiagnosticLevel.Warn, Find(off, "SMT")!.Level);
        Assert.Contains("Turbo Game Mode", Find(off, "SMT")!.Detail);

        var on = Build(i => i with { Cpu = new CpuInfo("AMD Ryzen 7 7800X3D 8-Core Processor", 8, 16) });
        Assert.Equal(DiagnosticLevel.Ok, Find(on, "SMT")!.Level);

        Assert.Null(Find(Build(i => i with { Cpu = new CpuInfo("AMD Ryzen 5 3500X 6-Core Processor", 6, 6) }), "SMT"));
    }

    [Fact]
    public void Low_free_ram_names_the_biggest_consumers()
    {
        var item = Find(Build(i => i with { Ram = new RamUse(16000, 1100, [new ProcessRam("AMDChat", 1700)]) }), "RAM livre")!;
        Assert.Equal(DiagnosticLevel.Warn, item.Level);
        Assert.Contains("AMDChat", item.Detail);
        Assert.Equal(DiagnosticLevel.Ok, Find(Build(i => i with { Ram = new RamUse(32000, 20000, []) }), "RAM livre")!.Level);
    }

    [Fact]
    public void Crashes_come_first()
    {
        var items = Build(i => i with
        {
            Cpu = new CpuInfo("AMD Ryzen 7 7800X3D 8-Core Processor", 8, 8),
            Stability = new StabilityEvents(11, 2, 0, 0),
        });
        Assert.Contains("11", items[0].Title);
        Assert.Equal(DiagnosticLevel.Warn, items[0].Level);
        Assert.Equal(DiagnosticLevel.Ok, Build(i => i with { Stability = new StabilityEvents(0, 0, 0, 0) })[0].Level);
    }

    [Fact]
    public void Dual_ccd_x3d_outside_balanced_gets_a_fix()
    {
        var items = Build(i => i with
        {
            Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", 16, 32),
            ActivePowerScheme = LevePlan.HighPerformance,
        });
        Assert.Equal(Diagnostics.BalancedPlanTweakId, Find(items, "plano de energia")!.FixTweakId);

        var balanced = Build(i => i with
        {
            Cpu = new CpuInfo("AMD Ryzen 9 7950X3D 16-Core Processor", 16, 32),
            ActivePowerScheme = LevePlan.Balanced,
        });
        Assert.Null(Find(balanced, "plano de energia"));
    }

    [Fact]
    public void Missing_secure_boot_is_flagged_and_unknown_is_silent()
    {
        Assert.Equal(DiagnosticLevel.Warn, Find(Build(i => i with { SecureBoot = false, Tpm2 = true }), "Secure Boot")!.Level);
        Assert.Equal(DiagnosticLevel.Ok, Find(Build(i => i with { SecureBoot = true, Tpm2 = true }), "Secure Boot")!.Level);
        Assert.Null(Find(Build(i => i), "Secure Boot"));
    }

    [Fact]
    public void Frame_cap_gives_a_range_below_the_refresh_rate()
    {
        var item = Find(Build(i => i with { Displays = [new DisplayInfo(@"\\.\DISPLAY1", "1", 2560, 1440, 210, 210)] }), "Limite de FPS")!;
        Assert.Contains("198", item.Detail);
        Assert.Contains("207", item.Detail);
    }

    [Fact]
    public void Registry_findings_are_listed_with_their_fix()
    {
        var system = new FakeSystem();
        system.Seed(Target.Reg(Hive.HKLM, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "SystemResponsiveness"), StateValue.DWord(0));
        var findings = RegistryAudit.Scan(system);
        var items = Build(i => i with { Registry = findings });
        Assert.Contains(items, i => i.FixTweakId == findings[0].Fix.Id);
        Assert.Contains(Build(i => i with { Registry = [] }), i => i.Level == DiagnosticLevel.Ok && i.Title.Contains("Registro"));
    }
}
