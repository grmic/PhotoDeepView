namespace PhotoDeepView.Core.Export;

/// <summary>Bilan d'une copie.</summary>
public sealed record CopyResult(int Copied, int Renamed, int Missing, int Sidecars, IReadOnlyList<string> Errors);

/// <summary>
/// Copie les fichiers des photos choisies dans un dossier. Ne remplace jamais un fichier existant (nom suivi de « (2) »…),
/// ne déplace ni ne supprime rien. En option, copie aussi les fichiers annexes de même nom (.xmp de Lightroom, .aae…).
/// </summary>
public static class PhotoCopier
{
    /// <summary>Extensions des fichiers annexes copiés avec la photo.</summary>
    public static readonly string[] SidecarExtensions = [".xmp", ".XMP", ".aae", ".AAE"];

    public static async Task<CopyResult> CopyAsync(IReadOnlyList<string> files, string destination, bool includeSidecars,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(destination);
        int copied = 0, renamed = 0, missing = 0, sidecars = 0, done = 0;
        var errors = new List<string>();
        foreach (var file in files.Distinct(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!File.Exists(file))
                {
                    missing++;
                    continue;
                }
                var target = UniquePath(destination, Path.GetFileName(file));
                if (!string.Equals(Path.GetFileName(target), Path.GetFileName(file), StringComparison.Ordinal)) renamed++;
                await CopyFileAsync(file, target, cancellationToken).ConfigureAwait(false);
                copied++;
                if (includeSidecars)
                {
                    foreach (var sidecar in Sidecars(file))
                    {
                        // L'annexe suit le nom de la photo copiée (« IMG_1 (2).xmp » pour « IMG_1 (2).CR3 »).
                        var name = Path.GetFileNameWithoutExtension(target) + Path.GetExtension(sidecar);
                        await CopyFileAsync(sidecar, UniquePath(destination, name), cancellationToken).ConfigureAwait(false);
                        sidecars++;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{Path.GetFileName(file)} : {ex.Message}");
            }
            finally
            {
                progress?.Report(++done);
            }
        }
        return new CopyResult(copied, renamed, missing, sidecars, errors);
    }

    private static IEnumerable<string> Sidecars(string file)
    {
        var folder = Path.GetDirectoryName(file) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(file);
        return SidecarExtensions.Select(ext => Path.Combine(folder, stem + ext)).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Chemin libre dans le dossier : « nom.ext », sinon « nom (2).ext », « nom (3).ext »…</summary>
    internal static string UniquePath(string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, $"{stem} ({n}){ext}");
        return path;
    }

    /// <summary>Copie sans écraser (échoue si la cible est apparue entre-temps) et garde la date de modification.</summary>
    private static async Task CopyFileAsync(string source, string target, CancellationToken cancellationToken)
    {
        await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, useAsync: true))
        await using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
        {
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        }
        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
    }
}
