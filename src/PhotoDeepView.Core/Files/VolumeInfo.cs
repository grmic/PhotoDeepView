namespace PhotoDeepView.Core.Files;

/// <summary>Disque (volume) d'un chemin : disque externe, clé, NAS… ou disque de l'ordinateur.</summary>
public static class VolumeInfo
{
    /// <summary>
    /// Racine du volume externe qui contient ce chemin (« /Volumes/Photos », « E:\ », « \\nas\photos »), ou null
    /// si le chemin est sur le disque de l'ordinateur. Marche aussi pour des chemins venus d'un autre système.
    /// </summary>
    public static string? ExternalRootOf(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        // Partage réseau Windows : \\serveur\partage
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = path.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? $@"\\{parts[0]}\{parts[1]}" : null;
        }
        // Lecteur Windows : tout autre lecteur que celui du système.
        if (path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0]))
        {
            var drive = char.ToUpperInvariant(path[0]) + @":\";
            return string.Equals(drive, SystemDrive, StringComparison.OrdinalIgnoreCase) ? null : drive;
        }
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // macOS : /Volumes/Nom (le disque de démarrage y figure aussi, sous forme de lien vers « / »).
        if (segments.Length >= 2 && segments[0] == "Volumes")
        {
            var root = "/Volumes/" + segments[1];
            return IsLinkToSystemRoot(root) ? null : root;
        }
        // Linux : /media/utilisateur/Nom, /run/media/utilisateur/Nom, /mnt/Nom
        if (segments.Length >= 3 && segments[0] == "media") return $"/media/{segments[1]}/{segments[2]}";
        if (segments.Length >= 4 && segments[0] == "run" && segments[1] == "media") return $"/run/media/{segments[2]}/{segments[3]}";
        if (segments.Length >= 2 && segments[0] == "mnt") return "/mnt/" + segments[1];
        return null;
    }

    /// <summary>Le volume externe de ce chemin est branché (toujours vrai pour le disque de l'ordinateur).</summary>
    public static bool IsMounted(string path) => ExternalRootOf(path) is not { } root || Directory.Exists(root);

    /// <summary>Nom lisible d'un volume (« Photos », « E: », « nas\photos »).</summary>
    public static string DisplayName(string root) =>
        root.StartsWith(@"\\", StringComparison.Ordinal) ? root.TrimStart('\\')
        : root.Length == 3 && root[1] == ':' ? root[..2]
        : Path.GetFileName(root.TrimEnd('/'));

    private static string SystemDrive =>
        OperatingSystem.IsWindows() ? Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\" : @"C:\";

    private static bool IsLinkToSystemRoot(string root)
    {
        try
        {
            var info = new DirectoryInfo(root);
            return info.Exists && info.LinkTarget is "/" or "/.";
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
