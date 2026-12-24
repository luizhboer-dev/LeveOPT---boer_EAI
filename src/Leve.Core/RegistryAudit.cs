using static Leve.Core.Hive;

namespace Leve.Core;

/// <summary>Um ponto do Registro fora do padrão do Windows e o ajuste que o devolve (com snapshot e desfazer).</summary>
public sealed record RegistryFinding(string Title, string Detail, DiagnosticLevel Level, Tweak Fix);

/// <summary>
/// Procura valores deixados por outros otimizadores nos pontos que afetam jogos. Só lê; quem decide voltar ao padrão é o usuário.
/// Warn = não funciona como prometem ou tem risco. Info = é só diferente do padrão e pode ter sido escolha sua.
/// </summary>
public static class RegistryAudit
{
    private const string Multimedia = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Control = @"SYSTEM\CurrentControlSet\Control";
    private const string Ifeo = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    private const string ForcedPriority =
        "outro programa mandou o Windows mudar a prioridade do jogo. Pode tirar CPU do áudio, do mouse e do anti-cheat.";

    /// <param name="Default">Valor que o Windows traz; Absent quando ele não existe numa instalação limpa.</param>
    private sealed record Value(Target Target, StateValue Default);

    /// <param name="Judge">Recebe os valores fora do padrão; devolve null quando não há o que dizer.</param>
    private sealed record Rule(string Id, string Title, IReadOnlyList<Value> Values, Func<IReadOnlyList<StateValue>, (DiagnosticLevel, string)?> Judge);

    private static Value Reg(string path, string name, StateValue @default) => new(Target.Reg(HKLM, path, name), @default);

    private static Func<IReadOnlyList<StateValue>, (DiagnosticLevel, string)?> Always(DiagnosticLevel level, string text) => _ => (level, text);

    private static uint? Number(StateValue value) =>
        value.Kind == ValueKind.DWord && uint.TryParse(value.Data, out var number) ? number : null;

    private static readonly IReadOnlyList<Rule> Rules =
    [
        new("mmcss", "SystemResponsiveness", [Reg(Multimedia, "SystemResponsiveness", StateValue.DWord(20))], values => Number(values[0]) switch
        {
            null => (DiagnosticLevel.Warn, "o valor tem o tipo errado e o Windows o ignora."),
            100 => (DiagnosticLevel.Warn, "está em 100, que desliga o agendador de multimídia do Windows (MMCSS)."),
            < 10 or > 100 => (DiagnosticLevel.Warn, $"está em {values[0]}, mas o Windows só aceita de 10 a 100 e usa 20 no lugar: o ajuste não faz nada."),
            var n => (DiagnosticLevel.Info, $"está em {n} (padrão 20; o Windows arredonda para {n / 10 * 10}). Sem ganho comprovado em jogos: se a latência subiu, teste o padrão."),
        }),
        new("network-throttling", "NetworkThrottlingIndex", [Reg(Multimedia, "NetworkThrottlingIndex", StateValue.DWord(10))],
            Always(DiagnosticLevel.Info, "fora do padrão (10). Afeta o limite de pacotes durante áudio e vídeo; sem ganho comprovado em jogos.")),
        new("games-task", "prioridades em Tasks\\Games",
        [
            Reg(Multimedia + @"\Tasks\Games", "GPU Priority", StateValue.DWord(8)),
            Reg(Multimedia + @"\Tasks\Games", "Priority", StateValue.DWord(2)),
            Reg(Multimedia + @"\Tasks\Games", "Scheduling Category", StateValue.Text("Medium")),
            Reg(Multimedia + @"\Tasks\Games", "SFIO Priority", StateValue.Text("Normal")),
        ], Always(DiagnosticLevel.Info, "fora do padrão. A Microsoft documenta que GPU Priority e SFIO Priority não são usados; o resto só vale para jogos que se registram no MMCSS.")),
        new("priority-separation", "Win32PrioritySeparation", [Reg(Control + @"\PriorityControl", "Win32PrioritySeparation", StateValue.DWord(2))],
            Always(DiagnosticLevel.Info, "fora do padrão (2). O padrão já favorece o programa em primeiro plano.")),
        new("mouse-queue", "fila do mouse reduzida", [Reg(@"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", StateValue.Absent)], Queue),
        new("keyboard-queue", "fila do teclado reduzida", [Reg(@"SYSTEM\CurrentControlSet\Services\kbdclass\Parameters", "KeyboardDataQueueSize", StateValue.Absent)], Queue),
        new("timer", "GlobalTimerResolutionRequests", [Reg(Control + @"\Session Manager\kernel", "GlobalTimerResolutionRequests", StateValue.Absent)],
            values => Number(values[0]) is 0 ? null : (DiagnosticLevel.Info, "qualquer programa aberto muda o relógio do sistema inteiro. O jogo já pede o que precisa sozinho; isto só gasta energia.")),
        new("power-throttling", "PowerThrottlingOff", [Reg(Control + @"\Power\PowerThrottling", "PowerThrottlingOff", StateValue.Absent)],
            values => Number(values[0]) is 0 ? null : (DiagnosticLevel.Warn, "impede o Windows de economizar nos programas de fundo e anula parte do Modo Jogo do Leve.")),
        new("tdr", "proteção do driver de vídeo desligada", [Reg(Control + @"\GraphicsDrivers", "TdrLevel", StateValue.Absent)],
            values => Number(values[0]) is 0 ? (DiagnosticLevel.Warn, "TdrLevel em 0: se o driver de vídeo travar, o Windows não o reinicia e a tela fica congelada ou preta.") : null),
        new("system-cache", "LargeSystemCache", [Reg(Control + @"\Session Manager\Memory Management", "LargeSystemCache", StateValue.DWord(0))],
            Always(DiagnosticLevel.Warn, "modo de servidor de arquivos: tira RAM do jogo.")),
        new("paging-executive", "DisablePagingExecutive", [Reg(Control + @"\Session Manager\Memory Management", "DisablePagingExecutive", StateValue.DWord(0))],
            Always(DiagnosticLevel.Info, "mantém o núcleo do Windows sempre na RAM. Sem ganho em jogos e com menos RAM livre.")),
        new("mitigations", "proteções da CPU desligadas (Spectre/Meltdown)",
        [
            Reg(Control + @"\Session Manager\Memory Management", "FeatureSettingsOverride", StateValue.Absent),
            Reg(Control + @"\Session Manager\Memory Management", "FeatureSettingsOverrideMask", StateValue.Absent),
        ], values => Number(values[0]) is 3 ? (DiagnosticLevel.Warn, "abre falhas de segurança conhecidas em troca de ganho perto de zero em CPUs atuais.") : null),
        new("cod-priority", "prioridade forçada do Call of Duty", [Reg(Ifeo + @"\cod.exe\PerfOptions", "CpuPriorityClass", StateValue.Absent)],
            Always(DiagnosticLevel.Info, ForcedPriority)),
        new("bf6-priority", "prioridade forçada do Battlefield 6", [Reg(Ifeo + @"\bf6.exe\PerfOptions", "CpuPriorityClass", StateValue.Absent)],
            Always(DiagnosticLevel.Info, ForcedPriority)),
    ];

    private static (DiagnosticLevel, string)? Queue(IReadOnlyList<StateValue> values) => Number(values[0]) is { } size and < 100
        ? (DiagnosticLevel.Warn, $"está em {size} (padrão 100). É o tamanho da fila, e não o atraso: diminuir não baixa a latência e pode perder movimentos em mouse rápido.")
        : null;

    public static IReadOnlyList<string> RuleIds => Rules.Select(r => r.Id).ToList();

    public static IReadOnlyList<RegistryFinding> Scan(ISystemAccess system)
    {
        var findings = new List<RegistryFinding>();
        foreach (var rule in Rules)
        {
            List<(Value Value, StateValue Current)> changed;
            try
            {
                changed = rule.Values.Select(v => (Value: v, Current: system.Read(v.Target)))
                    .Where(x => x.Current.Kind != ValueKind.Absent && x.Current != x.Value.Default)
                    .ToList();
            }
            catch (SystemAccessException)
            {
                continue; // ilegível: não dá para afirmar nada
            }
            if (changed.Count == 0 || rule.Judge(changed.Select(x => x.Current).ToList()) is not var (level, detail)) continue;

            findings.Add(new RegistryFinding(rule.Title, detail, level, new Tweak
            {
                Id = "registry." + rule.Id,
                Title = $"Padrão do Windows: {rule.Title}",
                Area = Area.Gaming,
                Description = "Volta ao valor que o Windows traz de fábrica.",
                Profiles = Profiles.None,
                Restart = Restart.Reboot,
                Actions = changed.Select(x => (TweakAction)new SetValue(x.Value.Target, x.Value.Default)).ToList(),
            }));
        }
        return findings;
    }
}
