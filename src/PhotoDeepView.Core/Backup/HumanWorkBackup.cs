using System.Globalization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Backup;

/// <summary>
/// Sauvegarde automatique du travail humain (2.6) : un fichier JSON par jour dans un dossier choisi (par défaut à côté
/// de la base), réécrit seulement si quelque chose a changé. Les 30 derniers jours sont gardés.
/// </summary>
public static class HumanWorkBackup
{
    public const string Prefix = "travail-humain-";
    public const int DefaultKeep = 30;

    /// <summary>Dossier par défaut : « &lt;nom de la base&gt;-travail-humain », à côté de la base.</summary>
    public static string DefaultFolder(string databasePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? ".", Path.GetFileNameWithoutExtension(databasePath) + "-travail-humain");

    public static string FolderFor(string databasePath, string? configured) =>
        string.IsNullOrWhiteSpace(configured) ? DefaultFolder(databasePath) : configured.Trim();

    /// <summary>Sauvegardes du dossier, la plus récente d'abord.</summary>
    public static IReadOnlyList<FileInfo> List(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        return new DirectoryInfo(folder).GetFiles(Prefix + "*.json")
            .OrderByDescending(f => f.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Écrit la sauvegarde du jour si le travail humain a changé depuis la dernière. Renvoie le fichier écrit,
    /// ou null si rien n'a changé.
    /// </summary>
    public static string? Run(PhotoDatabase db, string folder, int keep = DefaultKeep, DateTimeOffset? now = null, string? appVersion = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var work = db.ExportHumanWork() with { ExportedUtc = at.ToUniversalTime(), AppVersion = appVersion };
        var latest = List(folder).FirstOrDefault();
        if (latest is not null && Comparable(work) == ComparableFromFile(latest.FullName)) return null;
        if (latest is null && work.IsEmpty) return null; // rien à sauvegarder encore

        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, Prefix + at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");
        // Écriture dans un fichier temporaire puis remplacement : une coupure ne laisse pas de fichier à moitié écrit.
        var temp = target + ".tmp";
        File.WriteAllText(temp, work.ToJson());
        File.Move(temp, target, overwrite: true);
        foreach (var old in List(folder).Skip(Math.Max(1, keep)))
        {
            try
            {
                old.Delete();
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return target;
    }

    private static string Comparable(HumanWorkFile work) => (work with { ExportedUtc = null, AppVersion = null }).ToJson();

    private static string? ComparableFromFile(string path)
    {
        try
        {
            return Comparable(HumanWorkFile.Load(path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
