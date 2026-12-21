using PhotoDeepView.Core.Localization;
namespace PhotoDeepView.Core.Scanning;

/// <summary>Parcourt un dossier (et, si demandé, ses sous-dossiers) à la recherche d'images.</summary>
public sealed class PhotoScanner(bool includeSubfolders = true, ScanRules? rules = null)
{
    public bool IncludeSubfolders { get; } = includeSubfolders;

    /// <summary>2.11 : dossiers et fichiers ignorés (null : aucune règle).</summary>
    public ScanRules Rules { get; } = rules ?? ScanRules.None;

    private static EnumerationOptions Options => new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        MatchCasing = MatchCasing.CaseInsensitive,
    };

    /// <summary>
    /// Images de plusieurs dossiers, chacun avec son option « sous-dossiers ». Un fichier présent dans deux dossiers
    /// de la liste (dossier inclus dans un autre) n'est renvoyé qu'une fois ; un dossier introuvable est ignoré.
    /// </summary>
    public static IEnumerable<string> ScanAll(IEnumerable<Settings.PhotoFolderSetting> folders, CancellationToken cancellationToken = default,
        ScanRules? rules = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (!System.IO.Directory.Exists(folder.Path)) continue;
            foreach (var path in new PhotoScanner(folder.IncludeSubfolders, rules).Scan(folder.Path, cancellationToken))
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

        // 2.11 : parcours dossier par dossier, pour sauter un dossier ignoré sans lire son contenu (node_modules : des
        // dizaines de milliers de fichiers). Le dossier choisi par l'utilisateur n'est jamais écarté.
        var pending = new Stack<string>();
        pending.Push(rootFolder);
        var isRoot = true;
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            List<string> files;
            try
            {
                files = System.IO.Directory.EnumerateFiles(folder, "*", Options).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                isRoot = false;
                continue; // dossier disparu ou illisible pendant le parcours
            }
            if (!isRoot && Rules.SkipSoftwareFolders && ScanRules.ContainsSoftware(files))
            {
                continue; // dossier d'un logiciel : ses images sont des icônes et des boutons
            }
            isRoot = false;
            foreach (var path in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (SupportedFormats.IsSupported(path)) yield return path;
            }
            if (!IncludeSubfolders) continue;
            List<string> subfolders;
            try
            {
                subfolders = System.IO.Directory.EnumerateDirectories(folder, "*", Options).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            // Ordre alphabétique, comme dans l'Explorateur et le Finder (la pile inverse l'ordre).
            subfolders.Sort(StringComparer.OrdinalIgnoreCase);
            for (var i = subfolders.Count - 1; i >= 0; i--)
            {
                if (!Rules.IsExcludedFolderName(Path.GetFileName(subfolders[i]))) pending.Push(subfolders[i]);
            }
        }
    }
}
