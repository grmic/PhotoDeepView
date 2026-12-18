using System.IO.Compression;
using System.Text.Json;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Backup;

/// <summary>Un dossier racine de la base archivée et son nombre de photos.</summary>
public sealed record ArchiveRoot(string Path, int Photos);

/// <summary>Description d'une archive de base (fichier manifest.json dans l'archive).</summary>
public sealed record ArchiveManifest
{
    public int Format { get; init; } = 1;
    public string AppVersion { get; init; } = string.Empty;
    public int Schema { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public string Platform { get; init; } = string.Empty;
    public string DatabaseName { get; init; } = string.Empty;
    public int Photos { get; init; }
    public IReadOnlyList<ArchiveRoot> Roots { get; init; } = [];
}

/// <summary>
/// L'archive désigne des ordinateurs du réseau (\\serveur\…). Sous Windows, les contacter leur présente l'identité
/// de la session : l'import ne le fait qu'avec l'accord de l'utilisateur.
/// </summary>
public sealed class NetworkPathsException(IReadOnlyList<string> servers)
    : IOException(L.F("Cette base désigne des dossiers sur d'autres ordinateurs du réseau ({0}). Indiquez des dossiers de cet ordinateur, ou autorisez les chemins réseau dans la fenêtre d'import.", string.Join(", ", servers)))
{
    public IReadOnlyList<string> Servers { get; } = servers;
}

/// <summary>Résultat d'une importation.</summary>
public sealed record ImportResult(string DatabasePath, string? BackupPath, int Photos, int Remapped, int Conflicts, int MissingFiles);

/// <summary>
/// Archive de sauvegarde et de transfert (.pdvarchive) : une copie cohérente de la base et sa description, dans un zip.
/// Les photos elles-mêmes ne sont pas dans l'archive. À l'import, les dossiers racine peuvent être remplacés
/// (Mac → Windows…) et une base existante est d'abord sauvegardée ; rien n'est jamais écrasé sans copie.
/// </summary>
public static class DatabaseArchive
{
    public const string Extension = ".pdvarchive";
    private const string DatabaseEntry = "PhotoDeepView.db";
    private const string ManifestEntry = "manifest.json";

    /// <summary>Taille maximale de la description d'une archive (quelques kilo-octets en pratique).</summary>
    internal const long MaxManifestBytes = 1 << 20;

    /// <summary>Marge d'espace disque laissée libre après extraction de la base.</summary>
    internal const long FreeSpaceMargin = 512L << 20;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Crée l'archive d'une base. Refuse d'écraser un fichier existant.</summary>
    public static ArchiveManifest Export(string databasePath, string archivePath, IEnumerable<string> photoFolders, string appVersion)
    {
        if (File.Exists(archivePath)) throw new IOException(L.F("« {0} » existe déjà : choisissez un autre nom.", Path.GetFileName(archivePath)));
        var work = Path.Combine(Path.GetTempPath(), "pdv-archive-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        try
        {
            var copy = Path.Combine(work, DatabaseEntry);
            IReadOnlyList<string> paths;
            using (var db = new PhotoDatabase(databasePath))
            {
                db.BackupTo(copy);
                paths = db.GetAllPaths();
            }
            PhotoDatabase.CloseAll(copy);
            var manifest = new ArchiveManifest
            {
                AppVersion = appVersion,
                Schema = PhotoDatabase.ReadSchemaVersion(copy),
                CreatedUtc = DateTimeOffset.UtcNow,
                Platform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux",
                DatabaseName = Path.GetFileName(databasePath),
                Photos = paths.Count,
                Roots = PathRemapper.FindRoots(paths, photoFolders).Select(r => new ArchiveRoot(r.Root, r.Photos)).ToList(),
            };
            var partial = archivePath + ".partiel";
            File.Delete(partial);
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(copy, DatabaseEntry, CompressionLevel.Optimal);
                using var stream = zip.CreateEntry(ManifestEntry).Open();
                JsonSerializer.Serialize(stream, manifest, Json);
            }
            File.Move(partial, archivePath); // n'écrase pas : une archive incomplète ne porte jamais le nom final
            return manifest;
        }
        finally
        {
            TryDelete(work);
        }
    }

    /// <summary>Lit la description d'une archive, sans rien extraire.</summary>
    public static ArchiveManifest ReadManifest(string archivePath)
    {
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            var entry = zip.GetEntry(ManifestEntry);
            if (entry is null || zip.GetEntry(DatabaseEntry) is null || entry.Length > MaxManifestBytes) throw new InvalidDataException(L.T("Ce fichier n'est pas une archive PhotoDeepView."));
            using var stream = entry.Open();
            return JsonSerializer.Deserialize<ArchiveManifest>(stream, Json) ?? throw new InvalidDataException(L.T("Ce fichier n'est pas une archive PhotoDeepView."));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException(L.T("Ce fichier n'est pas une archive PhotoDeepView."), ex);
        }
    }

    /// <summary>
    /// Importe une archive dans <paramref name="destinationPath"/>. Si ce fichier existe, il est d'abord sauvegardé
    /// (copie « .avant-import-…bak » à côté), puis remplacé. Les dossiers racine sont remplacés selon <paramref name="mappings"/>.
    /// </summary>
    /// <remarks>
    /// L'archive peut venir de quelqu'un d'autre : la base n'est acceptée que si elle ne contient ni règle inconnue
    /// (vue, déclencheur), ni empreinte invalide, ni, sauf <paramref name="allowNetworkPaths"/>, chemin réseau Windows.
    /// </remarks>
    public static ImportResult Import(string archivePath, string destinationPath, IEnumerable<RootMapping> mappings, bool allowNetworkPaths = false)
    {
        var manifest = ReadManifest(archivePath);
        if (manifest.Schema > PhotoDatabase.SchemaVersion) throw new NewerDatabaseException(manifest.Schema);
        destinationPath = Path.GetFullPath(destinationPath);
        var folder = Path.GetDirectoryName(destinationPath)!;
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, $".pdv-import-{Guid.NewGuid():N}.db");
        try
        {
            ExtractChecked(archivePath, folder, temp);
            int photos, remapped, conflicts, missing;
            using (var db = new PhotoDatabase(temp)) // met à jour une base plus ancienne
            {
                CheckOpened(db);
                (remapped, conflicts) = db.RemapPaths(new PathRemapper(mappings));
                // Avant toute vérification de fichier : vérifier qu'un fichier existe suffit à contacter un serveur réseau.
                var network = db.GetNetworkPaths();
                if (network.Count > 0 && !allowNetworkPaths)
                {
                    throw new NetworkPathsException(network.Select(PhotoDatabase.ServerOf).Distinct(StringComparer.OrdinalIgnoreCase).Order().Take(5).ToList());
                }
                var paths = db.GetAllPaths();
                photos = paths.Count;
                missing = paths.Count(p => !File.Exists(p));
                if (db.BackupPath is { } migrationCopy) TryDeleteFile(migrationCopy); // copie de la base temporaire : inutile
            }
            PhotoDatabase.CloseAll(temp);

            string? backup = null;
            if (File.Exists(destinationPath))
            {
                backup = $"{destinationPath}.avant-import-{DateTime.Now:yyyyMMdd-HHmmss}.bak";
                for (var n = 2; File.Exists(backup); n++) backup = $"{destinationPath}.avant-import-{DateTime.Now:yyyyMMdd-HHmmss}-{n}.bak";
                if (!PhotoDatabase.IsPhotoDeepViewDatabase(destinationPath))
                {
                    throw new InvalidDataException(L.T("Le fichier de destination n'est pas une base PhotoDeepView : il n'est pas remplacé."));
                }
                using (var current = new PhotoDatabase(destinationPath)) current.BackupTo(backup);
                PhotoDatabase.CloseAll(destinationPath);
                // SQLite supprime le journal (-wal) à la fermeture de la dernière connexion. S'il est encore là,
                // la base est ouverte ailleurs (autre fenêtre de PhotoDeepView, autre ordinateur, synchronisation) :
                // la remplacer ferait rejouer ce journal sur la nouvelle base. On abandonne sans rien changer.
                if (File.Exists(destinationPath + "-wal"))
                {
                    throw new IOException(L.T("La base à remplacer est encore ouverte ailleurs (une autre fenêtre de PhotoDeepView, un autre ordinateur ou une synchronisation). Fermez-la, puis recommencez : rien n'a été changé."));
                }
                TryDeleteFile(destinationPath + "-shm");
                if (File.Exists(destinationPath + "-shm"))
                {
                    throw new IOException(L.T("La base à remplacer est encore ouverte ailleurs (une autre fenêtre de PhotoDeepView, un autre ordinateur ou une synchronisation). Fermez-la, puis recommencez : rien n'a été changé."));
                }
            }
            File.Move(temp, destinationPath, overwrite: true);
            return new ImportResult(destinationPath, backup, photos, remapped, conflicts, missing);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            TryDeleteFile(temp);
            TryDeleteFile(temp + "-wal");
            TryDeleteFile(temp + "-shm");
        }
    }

    /// <summary>
    /// 2.7 : chemins des photos et des catalogues Lightroom d'une archive, pour l'aperçu de la table de correspondance.
    /// L'archive passe les mêmes vérifications qu'à l'importation ; la copie extraite est ensuite effacée.
    /// </summary>
    public static (IReadOnlyList<string> Photos, IReadOnlyList<string> Catalogs) ReadContent(string archivePath)
    {
        var manifest = ReadManifest(archivePath);
        if (manifest.Schema > PhotoDatabase.SchemaVersion) throw new NewerDatabaseException(manifest.Schema);
        var folder = Path.Combine(Path.GetTempPath(), "pdv-preview-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var temp = Path.Combine(folder, DatabaseEntry);
        try
        {
            ExtractChecked(archivePath, folder, temp);
            using var db = new PhotoDatabase(temp);
            CheckOpened(db);
            var result = (db.GetAllPaths(), db.GetLightroomCatalogs());
            if (db.BackupPath is { } migrationCopy) TryDeleteFile(migrationCopy);
            return result;
        }
        finally
        {
            PhotoDatabase.CloseAll(temp);
            TryDelete(folder);
        }
    }

    /// <summary>Extrait la base de l'archive et vérifie, sans l'ouvrir, que c'est bien une base PhotoDeepView sans règle inconnue.</summary>
    private static void ExtractChecked(string archivePath, string folder, string temp)
    {
        using (var zip = ZipFile.OpenRead(archivePath))
        {
            var entry = zip.GetEntry(DatabaseEntry)!;
            // Taille annoncée vérifiée avant d'extraire (.NET refuse ensuite toute donnée au-delà) : pas de disque saturé.
            if (FreeSpace(folder) is { } free && entry.Length > free - FreeSpaceMargin)
            {
                throw new IOException(L.F("Pas assez de place sur le disque pour importer cette base ({0} Mo nécessaires).", entry.Length >> 20));
            }
            entry.ExtractToFile(temp);
        }
        if (!PhotoDatabase.IsPhotoDeepViewDatabase(temp)) throw new InvalidDataException(L.T("Ce fichier n'est pas une archive PhotoDeepView."));
        PhotoDatabase.RejectForeignSchemaObjects(temp);
    }

    /// <summary>Vérifications faites une fois la base extraite ouverte (et mise à jour).</summary>
    private static void CheckOpened(PhotoDatabase db)
    {
        db.RestoreCanonicalTriggers();
        if (db.CountInvalidFingerprints() > 0) throw new InvalidDataException(L.T("Cette archive contient des empreintes de photo invalides : elle n'est pas importée."));
    }

    /// <summary>Espace libre du disque qui contient le dossier, ou null s'il est inconnu.</summary>
    private static long? FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
