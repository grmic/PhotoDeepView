using System.Diagnostics;
using System.Runtime.InteropServices;
using PhotoDeepView.Core.Diagnostics;

namespace PhotoDeepView.Core.Embedded;

/// <summary>Carte graphique vue par le moteur.</summary>
/// <param name="SharedMemory">Elle utilise la mémoire de l'ordinateur (Mac Apple Silicon, puce graphique intégrée).</param>
public sealed record GpuInfo(string Name, long TotalMemory, long FreeMemory, bool SharedMemory);

/// <summary>Ce qui compte dans l'ordinateur pour choisir un modèle.</summary>
/// <param name="AppleSilicon">Mac Apple Silicon : mémoire partagée et calcul rapide.</param>
public sealed record MachineInfo(long TotalMemory, long AvailableMemory, int Cores, GpuInfo? Gpu, bool AppleSilicon)
{
    /// <summary>Une vraie carte graphique, avec sa propre mémoire.</summary>
    public bool HasDedicatedGpu => Gpu is { SharedMemory: false };
}

/// <summary>Lit la mémoire de l'ordinateur, sans rien lancer.</summary>
public static partial class SystemMemory
{
    /// <summary>Mémoire totale et mémoire encore disponible, en octets (0 si le système ne le dit pas).</summary>
    public static (long Total, long Available) Read()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return ReadWindows();
            if (OperatingSystem.IsMacOS()) return ReadMac();
            if (OperatingSystem.IsLinux()) return ParseMemInfo(File.ReadAllLines("/proc/meminfo"));
        }
        catch (Exception ex) when (ex is IOException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException)
        {
            ErrorLog.Shared?.Write("ATTENTION", "Mémoire", null, "Mémoire disponible inconnue.", ex);
        }
        return (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, 0);
    }

    internal static (long Total, long Available) ParseMemInfo(IEnumerable<string> lines)
    {
        long total = 0, available = 0;
        foreach (var line in lines)
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !long.TryParse(parts[1], out var kb)) continue;
            if (parts[0] == "MemTotal:") total = kb * 1024;
            else if (parts[0] == "MemAvailable:") available = kb * 1024;
        }
        return (total, available);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    private static (long, long) ReadWindows()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? ((long)status.TotalPhys, (long)status.AvailPhys) : (GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, 0);
    }

    [LibraryImport("libc", EntryPoint = "sysctlbyname", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SysctlByName(string name, out long value, ref nint size, nint newValue, nint newSize);

    private static (long, long) ReadMac()
    {
        nint size = sizeof(long);
        if (SysctlByName("hw.memsize", out var total, ref size, 0, 0) != 0) total = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/vm_stat") { RedirectStandardOutput = true, UseShellExecute = false });
        if (process is null) return (total, 0);
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit(2000);
        return (total, ParseVmStat(text));
    }

    /// <summary>
    /// Mémoire que macOS peut donner tout de suite : pages libres, inactives, spéculatives et purgeables. Les pages
    /// « libres » seules sont toujours très peu nombreuses : macOS remplit la mémoire de fichiers déjà lus.
    /// </summary>
    internal static long ParseVmStat(string text)
    {
        long pageSize = 16384, pages = 0;
        foreach (var line in text.Split('\n'))
        {
            if (line.Contains("page size of", StringComparison.Ordinal))
            {
                var digits = new string(line[line.IndexOf("page size of", StringComparison.Ordinal)..].Where(char.IsAsciiDigit).ToArray());
                if (long.TryParse(digits, out var size)) pageSize = size;
                continue;
            }
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0) continue;
            if (line[..colon] is "Pages free" or "Pages inactive" or "Pages speculative" or "Pages purgeable"
                && long.TryParse(line[(colon + 1)..].Trim().TrimEnd('.'), out var n))
            {
                pages += n;
            }
        }
        return pages * pageSize;
    }
}
