using PhotoDeepView.Core.Localization;
namespace PhotoDeepView.Core.Scanning;

/// <summary>Parcourt un dossier (et, si demandé, ses sous-dossiers) à la recherche d'images.</summary>
public sealed class PhotoScanner(bool includeSubfolders = true)
{
    public bool IncludeSubfolders { get; } = includeSubfolders;

    private EnumerationOptions Options => new()
    {
        RecurseSubdirectories = IncludeSubfolders,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        MatchCasing = MatchCasing.CaseInsensitive,
    };

    /// <summary>
    /// Images de plusieurs dossiers, chacun avec son option « sous-dossiers ». Un fichier présent dans deux dossiers
    /// de la liste (dossier inclus dans un autre) n'est renvoyé qu'une fois ; un dossier introuvable est ignoré.
    /// </summary>
    public static IEnumerable<string> ScanAll(IEnumerable<Settings.PhotoFolderSetting> folders, CancellationToken cancellationToken = default)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (!System.IO.Directory.Exists(folder.Path)) continue;
            foreach (var path in new PhotoScanner(folder.IncludeSubfolders).Scan(folder.Path, cancellationToken))
            {
                if (seen.Add(System.IO.Path.GetFullPath(path))) yield return path;
            }
        }
    }

    /// <summary>Renvoie les chemins complets des images trouvées, au fil de l'eau.</summary>
    public IEnumerable<string> Scan(string rootFolder, CancellationToken cancellationToken = default)
    {
        if (!System.IO.Directory.Exists(rootFolder))
        {
            throw new DirectoryNotFoundException(L.F("Dossier introuvable : {0}", rootFolder));
        }

        foreach (var path in System.IO.Directory.EnumerateFiles(rootFolder, "*", Options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SupportedFormats.IsSupported(path))
            {
                yield return path;
            }
        }
    }
}
