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
public sealed record FileRow(long Id, string Path, long SizeBytes, string Sha256)
{
    /// <summary>Date de prise de vue EXIF enregistrée (2.7 : retrouver un fichier déplacé).</summary>
    public DateTimeOffset? TakenAt { get; init; }

    /// <summary>Empreinte visuelle enregistrée (2.7 : retrouver un fichier renommé ou réenregistré).</summary>
    public ulong? Phash { get; init; }
}

/// <summary>Comment un fichier déplacé a été reconnu (2.7).</summary>
public enum MovedMatch
{
    /// <summary>Même contenu (SHA-256) : c'est le même fichier.</summary>
    Content = 0,

    /// <summary>Même nom, même taille et même date de prise de vue.</summary>
    NameSizeDate = 1,

    /// <summary>Même date de prise de vue et même image (empreinte visuelle), mais fichier différent : à vérifier.</summary>
    Visual = 2,
}

/// <summary>Une photo introuvable retrouvée ailleurs.</summary>
public sealed record MovedFile(long PhotoId, string OldPath, string NewPath)
{
    public MovedMatch Match { get; init; }

    /// <summary>Explication montrée à l'utilisateur.</summary>
    public string MatchLabel => Match switch
    {
        MovedMatch.NameSizeDate => L.T("même nom, même taille, même date"),
        MovedMatch.Visual => L.T("même date et même image, fichier différent : à vérifier"),
        _ => L.T("contenu identique"),
    };
}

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

    /// <summary>Écart maximal d'empreinte visuelle pour reconnaître une photo réenregistrée (bits différents sur 64).</summary>
    public const int VisualMatchDistance = 6;

    /// <summary>
    /// Cherche dans ces dossiers (et leurs sous-dossiers) les photos introuvables, du plus rapide au plus sûr :
    /// <list type="number">
    /// <item>même nom et même taille, puis même date de prise de vue (lue dans l'EXIF) ; sans date, ou si plusieurs
    /// fichiers conviennent, le contenu (SHA-256) tranche ;</item>
    /// <item>pour une photo renommée ou réenregistrée : même date de prise de vue et même image (empreinte visuelle) ;</item>
    /// <item>en dernier, même taille et même contenu (SHA-256), quel que soit le nom.</item>
    /// </list>
    /// Un fichier déjà indexé ailleurs n'est pas proposé. Rien n'est modifié sur le disque.
    /// </summary>
    public static async Task<IReadOnlyList<MovedFile>> FindMovedAsync(IReadOnlyList<FileRow> missing, IEnumerable<string> folders,
        IReadOnlySet<string> alreadyIndexed, IProgress<string>? progress = null, CancellationToken cancellationToken = default,
        Func<string, CancellationToken, Task<ulong?>>? fingerprint = null)
    {
        if (missing.Count == 0) return [];
        var files = new List<(string Path, string Name, long Size)>();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.System };
        foreach (var folder in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            progress?.Report(folder);
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (alreadyIndexed.Contains(file)) continue;
                try
                {
                    files.Add((file, Path.GetFileName(file).ToUpperInvariant(), new FileInfo(file).Length));
                }
                catch (IOException)
                {
                }
            }
        }
        var byNameSize = files.ToLookup(f => (f.Name, f.Size), f => f.Path);
        var bySize = files.ToLookup(f => f.Size, f => f.Path);

        var hashes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        async Task<string?> Sha(string file)
        {
            if (hashes.TryGetValue(file, out var known)) return known;
            progress?.Report(file);
            try
            {
                return hashes[file] = await FileHasher.Sha256Async(file, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return hashes[file] = null;
            }
        }
        var dates = new Dictionary<string, DateTime?>(StringComparer.OrdinalIgnoreCase);
        DateTime? DateOf(string file)
        {
            if (!dates.TryGetValue(file, out var date)) dates[file] = date = ReadTakenAt(file);
            return date;
        }
        static bool SameDate(DateTimeOffset? stored, DateTime? read) =>
            stored is { } s && read is { } r && Math.Abs((s.DateTime - r).TotalSeconds) < 1;

        var moved = new List<MovedFile>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = new List<FileRow>();

        // 1. Même nom et même taille, puis même date ; le contenu tranche s'il le faut.
        foreach (var row in missing)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = byNameSize[(Path.GetFileName(row.Path.Replace('\\', '/')).ToUpperInvariant(), row.SizeBytes)]
                .Where(f => !used.Contains(f)).ToList();
            MovedFile? found = null;
            if (candidates.Count > 0 && row.TakenAt is not null)
            {
                var sameDate = candidates.Where(f => SameDate(row.TakenAt, DateOf(f))).ToList();
                if (sameDate.Count == 1)
                {
                    found = new MovedFile(row.Id, row.Path, sameDate[0]) { Match = MovedMatch.NameSizeDate };
                }
                else
                {
                    candidates = sameDate;
                }
            }
            if (found is null)
            {
                foreach (var file in candidates)
                {
                    if (string.Equals(await Sha(file), row.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        found = new MovedFile(row.Id, row.Path, file) { Match = MovedMatch.Content };
                        break;
                    }
                }
            }
            if (found is null)
            {
                remaining.Add(row);
                continue;
            }
            moved.Add(found);
            used.Add(found.NewPath);
        }

        // 2. Renommée ou réenregistrée : même date de prise de vue et même image.
        if (fingerprint is not null && remaining.Any(r => r.TakenAt is not null && r.Phash is not null))
        {
            var prints = new Dictionary<string, ulong?>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in remaining.Where(r => r.TakenAt is not null && r.Phash is not null).ToList())
            {
                (string File, int Distance)? best = null;
                foreach (var (file, _, _) in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (used.Contains(file) || !SameDate(row.TakenAt, DateOf(file))) continue;
                    if (!prints.TryGetValue(file, out var print))
                    {
                        progress?.Report(file);
                        prints[file] = print = await fingerprint(file, cancellationToken).ConfigureAwait(false);
                    }
                    if (print is not { } p) continue;
                    var distance = Duplicates.VisualFingerprint.Distance(p, row.Phash!.Value);
                    if (distance <= VisualMatchDistance && (best is null || distance < best.Value.Distance)) best = (file, distance);
                }
                if (best is { } b)
                {
                    moved.Add(new MovedFile(row.Id, row.Path, b.File) { Match = MovedMatch.Visual });
                    used.Add(b.File);
                    remaining.Remove(row);
                }
            }
        }

        // 3. En dernier : même taille et même contenu, quel que soit le nom.
        foreach (var row in remaining)
        {
            foreach (var file in bySize[row.SizeBytes].Where(f => !used.Contains(f)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!string.Equals(await Sha(file), row.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
                moved.Add(new MovedFile(row.Id, row.Path, file) { Match = MovedMatch.Content });
                used.Add(file);
                break;
            }
        }
        return moved.OrderBy(m => m.PhotoId).ToList();
    }

    /// <summary>Date de prise de vue EXIF d'un fichier, ou null (fichier illisible ou sans date).</summary>
    public static DateTime? ReadTakenAt(string file)
    {
        try
        {
            var directories = MetadataExtractor.ImageMetadataReader.ReadMetadata(file);
            var sub = directories.OfType<MetadataExtractor.Formats.Exif.ExifSubIfdDirectory>().FirstOrDefault();
            return sub is not null && MetadataExtractor.DirectoryExtensions.TryGetDateTime(sub, MetadataExtractor.Formats.Exif.ExifDirectoryBase.TagDateTimeOriginal, out var dt) ? dt : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MetadataExtractor.ImageProcessingException or ArgumentException)
        {
            return null;
        }
    }
}
