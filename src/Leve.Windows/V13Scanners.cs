using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Leve.Core;
using Microsoft.Win32;

namespace Leve.Windows;

/// <summary>Nome, núcleos e threads do processador, como o Windows os vê agora (SMT desligado na BIOS aparece aqui).</summary>
public static class CpuScanner
{
    private const int RelationProcessorCore = 0;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, byte[]? buffer, ref uint length);

    public static string? Name()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
        return (key?.GetValue("ProcessorNameString") as string)?.Trim();
    }

    public static CpuInfo? Read()
    {
        if (Name() is not { Length: > 0 } name) return null;

        uint length = 0;
        GetLogicalProcessorInformationEx(RelationProcessorCore, null, ref length);
        if (length == 0) return null;
        var buffer = new byte[length];
        if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length)) return null;

        // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX: um registro por núcleo; +4 tamanho, +30 nº de grupos, +32 máscaras (16 bytes cada).
        int cores = 0, threads = 0;
        for (var offset = 0; offset + 32 <= length;)
        {
            var size = BitConverter.ToInt32(buffer, offset + 4);
            if (size < 48) return null;
            cores++;
            var groups = BitConverter.ToUInt16(buffer, offset + 30);
            for (var g = 0; g < groups; g++) threads += BitOperations.PopCount(BitConverter.ToUInt64(buffer, offset + 32 + g * 16));
            offset += size;
        }
        return cores == 0 ? null : new CpuInfo(name, cores, threads);
    }
}

/// <summary>
/// Resizable BAR visto pelo Windows: a maior janela de memória que cada placa de vídeo recebeu no barramento.
/// Janelas de 4 GB ou mais são um tipo de recurso à parte (ResType_MemLarge). Quem lê só o tipo comum, como o WMI
/// (Win32_DeviceMemoryAddress), enxerga a janela de 256 MB e conclui errado que o recurso está desligado.
/// </summary>
public static class GpuBarScanner
{
    private const string DisplayClassGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    private const uint FilterClass = 0x200;
    private const uint FilterPresent = 0x100;
    private const uint AllocLogConf = 2;
    private const uint ResTypeMem = 1;
    private const uint ResTypeMemLarge = 7;

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_List_SizeW(out uint length, string filter, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, uint length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern uint CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_First_Log_Conf(out IntPtr logConf, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Free_Log_Conf_Handle(IntPtr logConf);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Next_Res_Des(out IntPtr next, IntPtr current, uint forResource, out uint resourceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Free_Res_Des_Handle(IntPtr resDes);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Res_Des_Data_Size(out uint size, IntPtr resDes, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Res_Des_Data(IntPtr resDes, [Out] byte[] buffer, uint length, uint flags);

    public static IReadOnlyList<GpuBar> Scan()
    {
        const uint flags = FilterClass | FilterPresent;
        if (CM_Get_Device_ID_List_SizeW(out var length, DisplayClassGuid, flags) != 0 || length < 2) return [];
        var buffer = new char[length];
        if (CM_Get_Device_ID_ListW(DisplayClassGuid, buffer, length, flags) != 0) return [];

        var result = new List<GpuBar>();
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        foreach (var id in new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            using var device = root.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{id}");
            if (device?.GetValue("Driver") is not string driver) continue; // "{classe}\0000"
            using var software = root.OpenSubKey($@"SYSTEM\CurrentControlSet\Control\Class\{driver}");
            if (software?.GetValue("HardwareInformation.qwMemorySize") is not long vram || vram <= 0) continue;
            if (CM_Locate_DevNodeW(out var node, id, 0) != 0) continue;

            var name = software.GetValue("DriverDesc") as string ?? "placa de vídeo";
            result.Add(new GpuBar(name, (ulong)vram, LargestWindow(node)));
        }
        return result;
    }

    private static ulong LargestWindow(uint node)
    {
        if (CM_Get_First_Log_Conf(out var conf, node, AllocLogConf) != 0) return 0;
        try
        {
            return Math.Max(LargestWindow(conf, ResTypeMem), LargestWindow(conf, ResTypeMemLarge));
        }
        finally
        {
            CM_Free_Log_Conf_Handle(conf);
        }
    }

    private static ulong LargestWindow(IntPtr conf, uint type)
    {
        ulong largest = 0;
        var current = conf; // a primeira chamada parte da configuração; as seguintes, do recurso anterior
        while (CM_Get_Next_Res_Des(out var next, current, type, out _, 0) == 0)
        {
            if (current != conf) CM_Free_Res_Des_Handle(current);
            current = next;

            // MEM_DES e MEM_LARGE_DES começam iguais: quantidade, tipo (4 bytes cada), início e fim (8 bytes cada).
            if (CM_Get_Res_Des_Data_Size(out var size, current, 0) != 0 || size < 24) continue;
            var data = new byte[size];
            if (CM_Get_Res_Des_Data(current, data, size, 0) != 0) continue;
            var start = BitConverter.ToUInt64(data, 8);
            var end = BitConverter.ToUInt64(data, 16);
            if (end > start) largest = Math.Max(largest, end - start + 1);
        }
        if (current != conf) CM_Free_Res_Des_Handle(current);
        return largest;
    }
}

/// <summary>Leituras da v1.3 para a tela > diagnóstico. Só leitura; falha vira "não sei" (null), nunca um alerta.</summary>
public static class HardwareScanner
{
    private const long Mb = 1024 * 1024;

    [DllImport("tbs.dll")]
    private static extern uint Tbsi_GetDeviceInfo(uint size, [Out] uint[] info);

    public static T? Try<T>(Func<T?> read) where T : class
    {
        try { return read(); }
        catch (Exception) { return null; }
    }

    public static RamUse? Ram()
    {
        var memory = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref memory)) return null;

        var byName = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == 0) continue; // sistema e serviços: o usuário não fecha
                    byName[process.ProcessName] = byName.GetValueOrDefault(process.ProcessName) + process.WorkingSet64 / Mb;
                }
                catch (InvalidOperationException)
                {
                    // o processo fechou durante a listagem
                }
            }
        }
        var top = byName.Where(p => p.Value >= 300 && !p.Key.Equals("Leve", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Value).Take(4).Select(p => new ProcessRam(p.Key, p.Value)).ToList();
        return new RamUse((long)memory.ullTotalPhys / Mb, (long)memory.ullAvailPhys / Mb, top);
    }

    public static StabilityEvents? Stability() => new(
        CountEvents("Microsoft-Windows-Kernel-Power", "EventID=41"),
        CountEvents("Microsoft-Windows-WER-SystemErrorReporting", "EventID=1001"),
        CountEvents("Microsoft-Windows-WHEA-Logger", "(Level=1 or Level=2 or Level=3)"),
        CountEvents("Display", "EventID=4101"));

    private static int CountEvents(string provider, string condition)
    {
        const long days30 = 30L * 24 * 60 * 60 * 1000;
        var xpath = $"*[System[Provider[@Name='{provider}'] and {condition} and TimeCreated[timediff(@SystemTime) <= {days30.ToString(CultureInfo.InvariantCulture)}]]]";
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath));
        var count = 0;
        while (count < 999 && reader.ReadEvent() is { } record)
        {
            record.Dispose();
            count++;
        }
        return count;
    }

    public static bool? SecureBoot()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State");
            return key?.GetValue("UEFISecureBootEnabled") is int enabled ? enabled == 1 : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int informationClass, uint[] information, uint length, out uint returned);

    /// <summary>Integridade de memória em execução, pelo estado de integridade de código do kernel.</summary>
    public static bool? MemoryIntegrity()
    {
        const int systemCodeIntegrityInformation = 103;
        const uint hvciKernelEnabled = 0x400; // CODEINTEGRITY_OPTION_HVCI_KMCI_ENABLED
        try
        {
            var info = new uint[] { 8, 0 }; // tamanho, opções
            return NtQuerySystemInformation(systemCodeIntegrityInformation, info, 8, out _) == 0 ? (info[1] & hvciKernelEnabled) != 0 : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static bool? Tpm2()
    {
        const uint tpmNotFound = 0x8028400F;
        const uint version20 = 2;
        try
        {
            var info = new uint[4]; // TPM_DEVICE_INFO: estrutura, versão do TPM, interface, revisão
            return Tbsi_GetDeviceInfo(16, info) switch
            {
                0 => info[1] == version20,
                tpmNotFound => false,
                _ => null,
            };
        }
        catch (Exception)
        {
            return null;
        }
    }
}

/// <summary>Ponto de restauração do Windows antes de aplicar.</summary>
public static class RestorePoint
{
    /// <summary>
    /// Garante um ponto das últimas 24 h; lança exceção se não houver. O Windows cria no máximo um por dia
    /// (dentro desse prazo o comando só avisa), por isso o resultado é conferido pela lista.
    /// </summary>
    public static void Ensure() => ProcessRunner.PowerShell(
        "$ErrorActionPreference = 'Stop'; "
        + "Checkpoint-Computer -Description 'LeveOPT' -RestorePointType MODIFY_SETTINGS -WarningAction SilentlyContinue; "
        + "$p = Get-ComputerRestorePoint | Sort-Object SequenceNumber | Select-Object -Last 1; "
        + "if (-not $p -or $p.ConvertToDateTime($p.CreationTime) -lt (Get-Date).AddHours(-25)) { throw 'o Windows não criou o ponto' }",
        timeoutMs: 120_000);
}
