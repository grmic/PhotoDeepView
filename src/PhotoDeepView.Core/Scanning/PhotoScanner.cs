namespace PhotoDeepView.Core.Scanning;

/// <summary>Parcourt un dossier et ses sous-dossiers à la recherche d'images.</summary>
public sealed class PhotoScanner
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        MatchCasing = MatchCasing.CaseInsensitive,
    };

    /// <summary>Renvoie les chemins complets des images trouvées, au fil de l'eau.</summary>
    public IEnumerable<string> Scan(string rootFolder, CancellationToken cancellationToken = default)
    {
        if (!System.IO.Directory.Exists(rootFolder))
        {
            throw new DirectoryNotFoundException($"Dossier introuvable : {rootFolder}");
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
