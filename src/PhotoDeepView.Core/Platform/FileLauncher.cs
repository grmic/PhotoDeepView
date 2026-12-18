using System.Diagnostics;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Platform;

/// <summary>
/// « Afficher dans le dossier » (Finder, Explorateur) et « Ouvrir le fichier » (application par défaut du système).
/// Les chemins passent en argument, jamais dans une ligne de commande interprétée par un shell.
/// </summary>
public static class FileLauncher
{
    /// <summary>Au plus ce nombre de photos ouvertes d'un coup, pour ne pas lancer des centaines de fenêtres.</summary>
    public const int MaxOpenAtOnce = 10;

    public enum Os
    {
        Windows,
        MacOS,
        Linux,
    }

    public static Os Current => OperatingSystem.IsWindows() ? Os.Windows : OperatingSystem.IsMacOS() ? Os.MacOS : Os.Linux;

    /// <summary>Commande qui montre le fichier sélectionné dans son dossier (ou ouvre le dossier sous Linux).</summary>
    public static ProcessStartInfo RevealCommand(string path, Os os)
    {
        switch (os)
        {
            case Os.Windows:
                // Explorateur : « /select, » suivi du chemin entre guillemets (un chemin Windows ne contient jamais de guillemet).
                return new ProcessStartInfo("explorer.exe") { Arguments = $"/select,\"{path}\"", UseShellExecute = false };
            case Os.MacOS:
                var mac = new ProcessStartInfo("open") { UseShellExecute = false };
                mac.ArgumentList.Add("-R");
                mac.ArgumentList.Add(path);
                return mac;
            default:
                var linux = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                linux.ArgumentList.Add(Path.GetDirectoryName(path) ?? path);
                return linux;
        }
    }

    /// <summary>Commande qui ouvre le fichier avec l'application par défaut.</summary>
    public static ProcessStartInfo OpenCommand(string path, Os os)
    {
        switch (os)
        {
            case Os.Windows:
                return new ProcessStartInfo(path) { UseShellExecute = true };
            case Os.MacOS:
                var mac = new ProcessStartInfo("open") { UseShellExecute = false };
                mac.ArgumentList.Add(path);
                return mac;
            default:
                var linux = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                linux.ArgumentList.Add(path);
                return linux;
        }
    }

    /// <summary>Montre la photo dans son dossier. Renvoie un message d'erreur, ou null si tout va bien.</summary>
    public static string? Reveal(string path)
    {
        if (!File.Exists(path))
        {
            var folder = Path.GetDirectoryName(path);
            if (folder is null || !Directory.Exists(folder)) return L.F("Fichier introuvable : {0}", path);
            return Start(OpenCommand(folder, Current)) ?? L.F("Fichier introuvable, dossier ouvert : {0}", folder);
        }
        return Start(RevealCommand(path, Current));
    }

    /// <summary>Ouvre la photo avec l'application par défaut. Renvoie un message d'erreur, ou null.</summary>
    /// <remarks>
    /// Seuls les fichiers d'image reconnus sont ouverts : un chemin venu d'une base piégée qui désignerait un programme
    /// (.exe, .app, script…) n'est jamais lancé.
    /// </remarks>
    public static string? Open(string path) =>
        !Scanning.SupportedFormats.IsSupported(path) ? L.F("Ce fichier n'est pas une photo reconnue : il n'est pas ouvert ({0}).", path)
        : File.Exists(path) ? Start(OpenCommand(path, Current))
        : L.F("Fichier introuvable : {0}", path);

    /// <summary>Ouvre un PDF créé par PhotoDeepView (impression de la planche-contact). Renvoie un message d'erreur, ou null.</summary>
    /// <remarks>Seuls les fichiers .pdf sont ouverts, jamais un programme.</remarks>
    public static string? OpenDocument(string path) =>
        !string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase) ? L.F("Ce fichier n'est pas un PDF : il n'est pas ouvert ({0}).", path)
        : File.Exists(path) ? Start(OpenCommand(path, Current))
        : L.F("Fichier introuvable : {0}", path);

    /// <summary>Ouvre un dossier dans le Finder ou l'Explorateur (journal des erreurs). Renvoie un message d'erreur, ou null.</summary>
    public static string? OpenFolder(string folder) =>
        Directory.Exists(folder) ? Start(OpenCommand(folder, Current)) : L.F("Dossier introuvable : {0}", folder);

    private static string? Start(ProcessStartInfo command)
    {
        try
        {
            using var process = Process.Start(command);
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return L.F("Impossible d'ouvrir : {0}", ex.Message);
        }
    }
}
