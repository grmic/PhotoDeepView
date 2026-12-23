using System.Diagnostics;
using System.Runtime.InteropServices;
using LLama.Native;
using PhotoDeepView.Core.Diagnostics;

namespace PhotoDeepView.Core.Embedded;

/// <summary>
/// Bibliothèques natives de llama.cpp : chargées à la première utilisation du modèle intégré seulement. Metal sur Mac Apple
/// Silicon, Vulkan sous Windows si la carte graphique le permet, processeur sinon.
/// </summary>
public static unsafe class NativeRuntime
{
    private static readonly object Lock = new();
    private static readonly Queue<string> Recent = new();
    private static bool _ready;
    private static Exception? _failure;
    private static NativeLogConfig.LLamaLogCallback? _log; // gardé : le code natif l'appelle

    /// <summary>Dernière erreur écrite par le moteur, plus parlante que l'exception.</summary>
    public static string? LastError
    {
        get { lock (Recent) return Recent.LastOrDefault(); }
    }

    /// <summary>Charge les bibliothèques. Lève <see cref="EmbeddedEngineException"/> si elles manquent sur cet ordinateur.</summary>
    public static void EnsureReady()
    {
        lock (Lock)
        {
            if (_ready) return;
            if (_failure is null)
            {
                try
                {
                    _log = OnLog;
                    if (!NativeLibraryConfig.LLama.LibraryHasLoaded)
                    {
                        NativeLibraryConfig.All.WithCuda(false).WithVulkan(OperatingSystem.IsWindows()).WithAutoFallback(true).WithLogCallback(_log);
                    }
                    NativeApi.llama_empty_call();
                    QuietVision();
                    _ready = true;
                    return;
                }
                catch (Exception ex)
                {
                    _failure = ex;
                }
            }
            throw new EmbeddedEngineException(Localization.L.F("Le moteur du modèle intégré ne démarre pas sur cet ordinateur ({0}). LM Studio et Ollama restent utilisables.",
                (_failure.InnerException ?? _failure).Message.Split('\n')[0]), _failure);
        }
    }

    /// <summary>
    /// La partie vision du moteur a son propre journal, que LLamaSharp ne redirige pas : elle écrirait dans la console chaque
    /// étape et le texte des demandes.
    /// </summary>
    private static void QuietVision()
    {
        NativeApi.MtmdDefaultMarker(); // charge la bibliothèque
        if (LoadedLibrary("mtmd") is not { } mtmd) return;
        foreach (var name in (string[])["mtmd_log_set", "mtmd_helper_log_set"])
        {
            if (!NativeLibrary.TryGetExport(mtmd, name, out var set)) continue;
            ((delegate* unmanaged[Cdecl]<delegate* unmanaged[Cdecl]<int, nint, nint, void>, nint, void>)set)(&OnVisionLog, 0);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnVisionLog(int level, nint text, nint data)
    {
        if (level == NativeErrorLevel) OnLog(LLamaLogLevel.Error, Marshal.PtrToStringUTF8(text) ?? string.Empty);
    }

    private const int NativeErrorLevel = 4; // GGML_LOG_LEVEL_ERROR

    private static void OnLog(LLamaLogLevel level, string message)
    {
        if (level != LLamaLogLevel.Error || string.IsNullOrWhiteSpace(message)) return;
        lock (Recent)
        {
            Recent.Enqueue(message.Trim());
            while (Recent.Count > 20) Recent.Dequeue();
        }
    }

    /// <summary>Description de l'ordinateur vue par le moteur (mémoire, carte graphique). Lent la première fois : hors de l'interface.</summary>
    public static MachineInfo DescribeMachine()
    {
        var (total, available) = SystemMemory.Read();
        GpuInfo? gpu = null;
        try
        {
            EnsureReady();
            gpu = FindGpu();
        }
        catch (EmbeddedEngineException ex)
        {
            ErrorLog.Shared?.Write("ATTENTION", "Modèle intégré", null, "Moteur indisponible.", ex);
        }
        var appleSilicon = OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
        return new MachineInfo(total, available, Environment.ProcessorCount, gpu, appleSilicon);
    }

    private const int DeviceGpu = 1, DeviceIntegratedGpu = 2;

    /// <summary>La carte graphique qui servira : celle qui a sa propre mémoire d'abord. Null : processeur seul.</summary>
    public static GpuInfo? FindGpu()
    {
        if (LoadedLibrary("ggml-base") is not { } ggml) return null;
        var type = (delegate* unmanaged[Cdecl]<nint, int>)NativeLibrary.GetExport(ggml, "ggml_backend_dev_type");
        var description = (delegate* unmanaged[Cdecl]<nint, nint>)NativeLibrary.GetExport(ggml, "ggml_backend_dev_description");
        var memory = (delegate* unmanaged[Cdecl]<nint, nuint*, nuint*, void>)NativeLibrary.GetExport(ggml, "ggml_backend_dev_memory");
        var found = new List<GpuInfo>();
        for (nuint i = 0; i < NativeApi.ggml_backend_dev_count(); i++)
        {
            var device = NativeApi.ggml_backend_dev_get(i);
            var kind = type(device);
            if (kind is not (DeviceGpu or DeviceIntegratedGpu)) continue;
            nuint free = 0, all = 0;
            memory(device, &free, &all);
            found.Add(new GpuInfo(Marshal.PtrToStringUTF8(description(device)) ?? "GPU", (long)all, (long)free,
                SharedMemory: kind == DeviceIntegratedGpu || OperatingSystem.IsMacOS()));
        }
        return found.OrderBy(g => g.SharedMemory).ThenByDescending(g => g.TotalMemory).FirstOrDefault();
    }

    /// <summary>Une bibliothèque déjà chargée par LLamaSharp, pour les fonctions qu'il n'expose pas (nom et mémoire de la carte, journal).</summary>
    private static nint? LoadedLibrary(string name)
    {
        string? path;
        if (OperatingSystem.IsMacOS())
        {
            var rid = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64";
            path = Path.Combine(AppContext.BaseDirectory, "runtimes", rid, "native", $"lib{name}.dylib");
        }
        else
        {
            using var process = Process.GetCurrentProcess();
            path = process.Modules.Cast<ProcessModule>().Select(m => m.FileName)
                .FirstOrDefault(f => Path.GetFileName(f).Contains(name, StringComparison.OrdinalIgnoreCase));
        }
        return path is not null && NativeLibrary.TryLoad(path, out var handle) ? handle : null;
    }
}
