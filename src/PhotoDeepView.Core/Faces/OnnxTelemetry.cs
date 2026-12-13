using System.Runtime.InteropServices;

namespace PhotoDeepView.Core.Faces;

/// <summary>
/// Coupe la télémétrie d'ONNX Runtime (événements « 1DS » envoyés à Microsoft sous macOS, mis en file dans
/// ~/Library/Application Support/Microsoft/DeveloperTools/.onnxruntime/onnxruntime.db). La variable ORT_DISABLE_TELEMETRY
/// doit être dans l'environnement natif du processus avant le premier appel à ONNX Runtime : sous macOS et Linux,
/// Environment.SetEnvironmentVariable ne modifie que la copie de .NET, d'où l'appel direct à setenv de la libc.
/// </summary>
public static partial class OnnxTelemetry
{
    public const string Variable = "ORT_DISABLE_TELEMETRY";

    private static int _done;

    /// <summary>À appeler au tout début du programme, et de toute façon avant de charger les modèles de visages.</summary>
    public static void Disable()
    {
        if (Interlocked.Exchange(ref _done, 1) == 1) return;
        Environment.SetEnvironmentVariable(Variable, "1");
        if (!OperatingSystem.IsWindows())
        {
            SetEnv(Variable, "1", 1);
        }
    }

    /// <summary>Valeur vue par le code natif (libc), pour vérifier que la variable est bien en place.</summary>
    public static string? NativeValue() =>
        OperatingSystem.IsWindows() ? Environment.GetEnvironmentVariable(Variable) : Marshal.PtrToStringUTF8(GetEnv(Variable));

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetEnv(string name, string value, int overwrite);

    [LibraryImport("libc", EntryPoint = "getenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr GetEnv(string name);
}
