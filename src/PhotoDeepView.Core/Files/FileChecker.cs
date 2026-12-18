using PhotoDeepView.Core.Hashing;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Files;

/// <summary>État du fichier d'une photo indexée.</summary>
public enum FileState
{
    /// <summary>Le fichier est à sa place.</summary>
    Online,

    /// <summary>Son disque externe n'est pas branché : la fiche, la vignette et l'aperçu restent consultables.</summary>
    Offline,

    /// <summary>Le disque est là, mais le fichier n'est plus à ce chemin et n'a pas été retrouvé (« Introuvable »).</summary>
    Missing,

    /// <summary>Le fichier a été retrouvé à un autre emplacement, en attente de confirmation (2.6).</summary>
    Moved,
}

/// <summary>Noms des quatre états du fichier d'origine (2.6).</summary>
public static class FileStates
{
    public static readonly IReadOnlyList<FileState> All = [FileState.Online, FileState.Offline, FileState.Moved, FileState.Missing];

    public static string Label(FileState state) => state switch
    {
        FileState.Online => L.T("Disponible"),
        FileState.Offline => L.T("Disque hors ligne"),
        FileState.Moved => L.T("Déplacée"),
        _ => L.T("Introuvable"),
    };
}

/// <summary>Ce qu'il faut savoir d'une photo indexée pour vérifier son fichier.</summary>
public sealed record FileRow(long Id, string Path, long SizeBytes, string Sha256);

/// <summary>Une photo introuvable retrouvée ailleurs : même nom, même taille et même contenu (SHA-256).</summary>
public sealed record MovedFile(long PhotoId, string OldPath, string NewPath);

/// <summary>Résultat d'une vérification : l'état de chaque photo et le volume des photos hors ligne.</summary>
public sealed record FileCheckReport(IReadOnlyDictionary<long, FileState> States, IReadOnlyDictionary<string, IReadOnlyList<long>> OfflineByVolume)
{
    public IReadOnlyList<long> With(FileState state) => States.Where(s => s.Value == state).Select(s => s.Key).Order().ToList();
}

/// <summary>
/// Vérifie les fichiers des photos indexées et retrouve les fichiers déplacés. Ne fait que lire le disque :
/// rien n'est déplacé, renommé ni supprimé.
/// </summary>
public static class FileChecker
{
    public static FileState StateOf(string path) =>
        File.Exists(path) ? FileState.Online : VolumeInfo.IsMounted(path) ? FileState.Missing : FileState.Offline;

    public static FileCheckReport Check(IEnumerable<FileRow> rows, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var states = new Dictionary<long, FileState>();
        var offline = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        var mounted = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var done = 0;
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var root = VolumeInfo.ExternalRootOf(row.Path);
            FileState state;
            if (root is not null && !(mounted.TryGetValue(root, out var isMounted) ? isMounted : mounted[root] = Directory.Exists(root)))
            {
                // Disque débranché : inutile d'interroger chaque fichier.
                state = FileState.Offline;
                if (!offline.TryGetValue(root, out var list)) offline[root] = list = [];
                list.Add(row.Id);
            }
            else
            {
                state = File.Exists(row.Path) ? FileState.Online : FileState.Missing;
            }
            states[row.Id] = state;
            if (++done % 200 == 0) progress?.Report(done);
        }
        progress?.Report(done);
        return new FileCheckReport(states, offline.ToDictionary(o => o.Key, o => (IReadOnlyList<long>)o.Value, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Cherche dans ces dossiers (et leurs sous-dossiers) les photos introuvables : un fichier de même nom et de même taille,
    /// dont le contenu (SHA-256) est identique. Un fichier déjà indexé ailleurs n'est pas proposé.
    /// </summary>
    public static async Task<IReadOnlyList<MovedFile>> FindMovedAsync(IReadOnlyList<FileRow> missing, IEnumerable<string> folders,
        IReadOnlySet<string> alreadyIndexed, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var wanted = missing.GroupBy(m => (Name: Path.GetFileName(m.Path).ToUpperInvariant(), m.SizeBytes))
            .ToDictionary(g => g.Key, g => g.ToList());
        if (wanted.Count == 0) return [];
        var candidates = new Dictionary<long, List<string>>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        foreach (var folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            progress?.Report(folder);
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (alreadyIndexed.Contains(file)) continue;
                var name = Path.GetFileName(file).ToUpperInvariant();
                long size;
                try
                {
                    size = new FileInfo(file).Length;
                }
                catch (IOException)
                {
                    continue;
                }
                if (!wanted.TryGetValue((name, size), out var rows)) continue;
                foreach (var row in rows)
                {
                    if (!candidates.TryGetValue(row.Id, out var list)) candidates[row.Id] = list = [];
                    if (!list.Contains(file, StringComparer.OrdinalIgnoreCase)) list.Add(file);
                }
            }
        }

        var moved = new List<MovedFile>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in missing)
        {
            if (!candidates.TryGetValue(row.Id, out var files)) continue;
            foreach (var file in files.Where(f => !used.Contains(f)))
            {
                progress?.Report(file);
                string sha;
                try
                {
                    sha = await FileHasher.Sha256Async(file, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                if (!string.Equals(sha, row.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
                moved.Add(new MovedFile(row.Id, row.Path, file));
                used.Add(file);
                break;
            }
        }
        return moved;
    }
}
