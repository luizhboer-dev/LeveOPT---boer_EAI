using System.Text.RegularExpressions;
using static Leve.Core.Hive;

namespace Leve.Core;

/// <summary>Uma placa de rede física e as palavras-chave de economia de energia que o driver dela realmente expõe.</summary>
public sealed record NetworkAdapterInfo(string ClassSubkey, string Description, IReadOnlyDictionary<string, string> PowerKeywords);

/// <summary>
/// Uma opção de um plano de energia, na tomada: "ac/{plano}/{subgrupo}/{opção}". O plano faz parte do nome, então desfazer
/// volta o valor no plano certo mesmo que outro esteja ativo. Só aceita as opções da lista abaixo.
/// </summary>
public readonly record struct PowerIndex(Guid Scheme, Guid Subgroup, Guid Setting)
{
    private static readonly Guid Usb = new("2a737441-1930-4402-8d77-b2bebba308a3");
    private static readonly Guid Pcie = new("501a4d13-42af-4429-9fd1-a8218c268e20");

    public static readonly (Guid Subgroup, Guid Setting)[] Allowed =
    [
        (Usb, new("48e6b7a6-50f5-4782-a5d4-53bb8f07e226")),  // suspensão seletiva USB
        (Usb, new("d4e98f31-5ffe-4ce1-be31-1b38b384c009")),  // economia da ligação USB 3
        (Pcie, new("ee12f906-d277-404b-b6da-e5fa1a576df5")), // economia do PCI Express (ASPM)
    ];

    public string TargetName => $"ac/{Scheme:D}/{Subgroup:D}/{Setting:D}";

    public static bool TryParse(string name, out PowerIndex index)
    {
        index = default;
        var parts = name.Split('/');
        if (parts.Length != 4 || parts[0] != "ac" || !Guid.TryParseExact(parts[1], "D", out var scheme)
            || !Guid.TryParseExact(parts[2], "D", out var subgroup) || !Guid.TryParseExact(parts[3], "D", out var setting)
            || !Allowed.Contains((subgroup, setting))) return false;
        index = new PowerIndex(scheme, subgroup, setting);
        return true;
    }
}

/// <summary>O que se pode afirmar de um processador só pelo nome. Na dúvida, devolve falso e nada é dito ao usuário.</summary>
public static class CpuRules
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex DualCcdX3D = new(@"\b(79[05]0X3D|99[05]0X3D|7945HX3D|9955HX3D)\b", Options);
    private static readonly Regex X3D = new(@"\d(HX|X)3D\b", Options);
    private static readonly Regex RyzenWithSmt = new(@"Ryzen \d (PRO )?[5789]\d{3}", Options);
    private static readonly Regex IntelWithHt = new(@"\bi[3579]-1[0-4]\d{2,3}", Options);

    public static bool IsDualCcdX3D(string cpuName) => DualCcdX3D.IsMatch(cpuName);

    public static bool IsX3D(string cpuName) => X3D.IsMatch(cpuName);

    /// <summary>Verdadeiro só para famílias em que todos os modelos têm duas threads por núcleo (nos Intel híbridos, nos núcleos P).</summary>
    public static bool HasSmt(string cpuName) => RyzenWithSmt.IsMatch(cpuName) || IntelWithHt.IsMatch(cpuName);
}

/// <summary>Ajustes da v1.1 montados a partir do hardware e dos jogos encontrados NESTE PC.</summary>
public static class HardwareCatalog
{
    public const string DirectXPreferences = @"Software\Microsoft\DirectX\UserGpuPreferences";
    public const string NetworkClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    /// <summary>
    /// Palavras-chave de economia de energia de drivers Intel/Realtek/Killer. Só as que JÁ existem no driver são
    /// alteradas (para "0" = desligado); nada é criado às cegas.
    /// </summary>
    public static readonly string[] PowerSavingKeywords =
    [
        "*EEE", "EEE", "EEELinkAdvertisement", "AdvancedEEE", "EnableGreenEthernet", "GreenEthernet",
        "PowerSavingMode", "ULPMode", "*SelectiveSuspend", "EnablePowerManagement", "GigaLite",
    ];

    /// <summary>
    /// USB e PCI Express sem economia no plano que o usuário JÁ usa, sem trocar de plano nem mexer no clock da CPU.
    /// </summary>
    public static Tweak? UsbAndPcie(string activeScheme)
    {
        if (!Guid.TryParse(activeScheme, out var scheme)) return null;
        return new Tweak
        {
            Id = "power.usb-pcie",
            Title = "USB e PCI Express sem economia",
            Area = Area.Power,
            Description = "Mouse, teclado, controle e placa de vídeo não entram em economia de energia. Muda só essas opções no plano de energia "
                          + "em uso, na tomada: o plano e o clock da CPU continuam os mesmos.",
            Profiles = Profiles.All | Profiles.Game,
            Impact = Impact.Latency,
            Gain = "0% no FPS; elimina a demora para acordar depois de uma pausa",
            Note = "alguns watts a mais com o PC parado",
            Actions = PowerIndex.Allowed
                .Select(a => (TweakAction)new SetValue(Target.Power(new PowerIndex(scheme, a.Subgroup, a.Setting).TargetName), StateValue.DWord(0)))
                .ToList(),
        };
    }

    /// <summary>Notebook com duas GPUs: grava "alto desempenho" (GpuPreference=2) para cada executável de jogo.</summary>
    public static Tweak? GpuPerGame(IEnumerable<string> gameExecutables)
    {
        var exes = gameExecutables
            .Where(e => e.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !e.Contains(';') && !e.Contains('='))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(e => e, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (exes.Count == 0) return null;

        return new Tweak
        {
            Id = "gaming.gpu-per-game",
            Title = $"GPU dedicada para {exes.Count} jogo(s)",
            Area = Area.Gaming,
            Description = "Em notebooks com GPU integrada + dedicada, alguns jogos abrem na integrada e perdem metade do FPS. "
                          + "Grava \"alto desempenho\" para cada jogo encontrado, o mesmo que Configurações > Sistema > Tela > Gráficos.",
            Profiles = Profiles.All | Profiles.Game,
            Restart = Restart.AppRestart,
            AppliesTo = f => f.HasHybridGpu,
            Impact = Impact.Fps,
            Strength = 3,
            Gain = "0% ou 2×–5×: enorme se o jogo estava rodando na GPU integrada",
            Actions = exes.Select(e => (TweakAction)new SetStringFlags(Target.Reg(HKCU, DirectXPreferences, e), [new("GpuPreference", "2")])).ToList(),
        };
    }

    /// <summary>Um ajuste por placa: desliga Energy Efficient Ethernet / Green Ethernet e o "permitir desligar este dispositivo".</summary>
    public static IReadOnlyList<Tweak> NetworkPowerSaving(IEnumerable<NetworkAdapterInfo> adapters)
    {
        var tweaks = new List<Tweak>();
        foreach (var adapter in adapters)
        {
            if (!IsSafeSubkey(adapter.ClassSubkey)) continue;
            var path = $@"{NetworkClass}\{adapter.ClassSubkey}";

            var actions = adapter.PowerKeywords.Keys
                .Where(k => PowerSavingKeywords.Contains(k, StringComparer.OrdinalIgnoreCase))
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                .Select(k => (TweakAction)new SetValue(Target.Reg(HKLM, path, k), StateValue.Text("0")))
                .ToList();
            // 0x18 = "não permitir que o Windows desligue este dispositivo para economizar energia".
            actions.Add(new SetValue(Target.Reg(HKLM, path, "PnPCapabilities"), StateValue.DWord(0x18)));

            tweaks.Add(new Tweak
            {
                Id = $"network.power.{adapter.ClassSubkey}",
                Title = $"Rede sem economia: {adapter.Description}",
                Area = Area.Power,
                Description = "Desliga a economia de energia da placa de rede (EEE/Green Ethernet e desligamento pelo Windows). "
                              + "Algumas placas Realtek/Intel geram picos de ping com isso ligado.",
                Risk = Risk.Medium,
                Profiles = Profiles.Ultra,
                Restart = Restart.Reboot,
                Impact = Impact.Network,
                Gain = "menos picos de ping em algumas placas Realtek/Intel; não muda FPS",
                Note = "a placa reconecta ao reiniciar; em notebook na bateria a rede gasta um pouco mais",
                Actions = actions,
            });
        }
        return tweaks;
    }

    private static bool IsSafeSubkey(string subkey) => subkey.Length == 4 && subkey.All(char.IsAsciiDigit);
}
