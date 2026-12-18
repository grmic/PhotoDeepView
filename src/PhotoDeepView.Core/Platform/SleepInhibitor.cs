using System.Diagnostics;
using System.Runtime.InteropServices;
using PhotoDeepView.Core.Diagnostics;

namespace PhotoDeepView.Core.Platform;

/// <summary>
/// Empêche la mise en veille de l'ordinateur pendant une longue tâche (indexation…), 2.1. L'écran peut s'éteindre.
/// macOS : <c>caffeinate -i -m -s -w &lt;pid&gt;</c>, qui s'arrête aussi tout seul si PhotoDeepView se ferme.
/// Windows : <c>SetThreadExecutionState</c> sur un fil dédié. Linux : <c>systemd-inhibit</c> s'il est présent.
/// Les demandes s'empilent : la veille redevient possible quand la dernière tâche se termine.
/// </summary>
public static partial class SleepInhibitor
{
    private static readonly object Lock = new();
    private static int _count;
    private static IDisposable? _active;

    /// <summary>La veille est bloquée en ce moment.</summary>
    public static bool IsActive
    {
        get
        {
            lock (Lock) return _active is not null;
        }
    }

    /// <summary>Bloque la veille jusqu'à <see cref="IDisposable.Dispose"/> ; sans effet si le système ne le permet pas.</summary>
    public static IDisposable Acquire(string reason)
    {
        lock (Lock)
        {
            if (_count++ == 0)
            {
                try
                {
                    _active = Start(reason);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException
                                               or DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException)
                {
                    ErrorLog.Shared?.Write("ATTENTION", "Veille", null, "Impossible d'empêcher la mise en veille.", ex);
                    _active = null;
                }
            }
        }
        return new Release();
    }

    private static IDisposable? Start(string reason)
    {
        if (OperatingSystem.IsMacOS())
        {
            return StartProcess("/usr/bin/caffeinate", ["-i", "-m", "-s", "-w", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }
        if (OperatingSystem.IsWindows()) return new WindowsAssertion();
        if (OperatingSystem.IsLinux() && File.Exists("/usr/bin/systemd-inhibit"))
        {
            return StartProcess("/usr/bin/systemd-inhibit", ["--what=idle:sleep", "--who=PhotoDeepView", "--why=" + reason, "--mode=block",
                "tail", "--pid=" + Environment.ProcessId, "-f", "/dev/null"]);
        }
        return null;
    }

    private static ProcessHandle? StartProcess(string file, IEnumerable<string> arguments)
    {
        if (!File.Exists(file)) return null;
        var start = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        var process = Process.Start(start);
        return process is null ? null : new ProcessHandle(process);
    }

    private static void ReleaseOne()
    {
        IDisposable? toStop = null;
        lock (Lock)
        {
            if (_count == 0) return;
            if (--_count == 0)
            {
                toStop = _active;
                _active = null;
            }
        }
        toStop?.Dispose();
    }

    private sealed class Release : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) ReleaseOne();
        }
    }

    private sealed class ProcessHandle(Process process) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (!process.HasExited) process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Déjà arrêté.
            }
            process.Dispose();
        }
    }

    /// <summary>
    /// Windows : l'état « système requis » vaut pour le fil qui le demande, tant qu'il vit. Un fil dédié le garde
    /// pendant la tâche, puis le rend.
    /// </summary>
    private sealed partial class WindowsAssertion : IDisposable
    {
        private const uint EsContinuous = 0x80000000;
        private const uint EsSystemRequired = 0x00000001;
        private readonly ManualResetEventSlim _stop = new();
        private readonly Thread _thread;

        public WindowsAssertion()
        {
            using var started = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                SetThreadExecutionState(EsContinuous | EsSystemRequired);
                started.Set();
                _stop.Wait();
                SetThreadExecutionState(EsContinuous);
            }) { IsBackground = true, Name = "PhotoDeepView anti-veille" };
            _thread.Start();
            started.Wait(TimeSpan.FromSeconds(5));
        }

        public void Dispose()
        {
            _stop.Set();
            _thread.Join(TimeSpan.FromSeconds(5));
            _stop.Dispose();
        }

        [LibraryImport("kernel32.dll")]
        private static partial uint SetThreadExecutionState(uint flags);
    }
}
