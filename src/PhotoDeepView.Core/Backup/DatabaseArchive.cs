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

    /// <summary>2.9 : ce que l'anonymisation a retiré ou remplacé (vide : archive complète).</summary>
    public IReadOnlyList<string> Anonymized { get; init; } = [];

    /// <summary>2.9 : nombre d'aperçus des photos joints à l'archive.</summary>
    public int Previews { get; init; }
}

/// <summary>2.9 : options d'une archive à partager.</summary>
public sealed record ShareOptions
{
    /// <summary>Photos à mettre dans l'archive (null : toute la base).</summary>
    public IReadOnlyCollection<long>? PhotoIds { get; init; }

    public AnonymizeOptions Anonymize { get; init; } = new();

    /// <summary>Côté long des aperçus joints, en pixels (0 : aucun aperçu).</summary>
    public int PreviewSize { get; init; } = 1024;

    /// <summary>Mot de passe de chiffrement (null : archive non chiffrée).</summary>
    public string? Password { get; init; }
}

/// <summary>Avancement de la préparation d'une archive à partager.</summary>
public sealed record ShareProgress(int Done, int Total);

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

    /// <summary>Taille maximale d'un aperçu accepté à l'import.</summary>
    internal const long MaxPreviewBytes = 20L << 20;

    private const string PreviewsFolder = "previews/";

    /// <summary>
    /// 2.9 : archive à partager. Une copie de la base est réduite aux photos choisies, anonymisée, compactée (les
    /// données retirées ne restent pas dans le fichier), accompagnée d'aperçus sans métadonnées, puis chiffrée si un
    /// mot de passe est donné. La base ouverte n'est jamais modifiée.
    /// </summary>
    /// <param name="previewSource">Image de départ d'un aperçu (fichier original ou image en cache), ou null.</param>
    public static async Task<ArchiveManifest> ExportSharedAsync(string databasePath, string archivePath, IEnumerable<string> photoFolders,
        string appVersion, ShareOptions options, Func<Models.PhotoRecord, CancellationToken, Task<byte[]?>> previewSource,
        IProgress<ShareProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (File.Exists(archivePath)) throw new IOException(L.F("« {0} » existe déjà : choisissez un autre nom.", Path.GetFileName(archivePath)));
        if (options.Password is { } password && ArchiveCrypto.CheckPassword(password) is { } weak) throw new ArgumentException(weak);
        var folders = photoFolders.ToList();
        var work = Path.Combine(Path.GetTempPath(), "pdv-share-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        var partial = archivePath + ".partiel";
        try
        {
            var copy = Path.Combine(work, "copie.db");
            var compact = Path.Combine(work, DatabaseEntry);
            using (var db = new PhotoDatabase(databasePath)) db.BackupTo(copy);
            PhotoDatabase.CloseAll(copy);
            IReadOnlyList<string> anonymized;
            List<Models.PhotoRecord> photos;
            using (var db = new PhotoDatabase(copy))
            {
                db.KeepOnlyPhotos(options.PhotoIds);
                // Les photos et leurs fichiers d'origine sont lus avant l'anonymisation des chemins.
                photos = db.GetAllPaths().Select(db.GetByPath).OfType<Models.PhotoRecord>().ToList();
                anonymized = options.Anonymize.Any ? db.Anonymize(options.Anonymize, folders) : [];
                db.RebuildFullText();
                db.CompactCopyTo(compact);
            }
            PhotoDatabase.CloseAll(copy);
            IReadOnlyList<string> paths;
            using (var db = new PhotoDatabase(compact)) paths = db.GetAllPaths();
            PhotoDatabase.CloseAll(compact);

            var manifest = new ArchiveManifest
            {
                AppVersion = appVersion,
                Schema = PhotoDatabase.ReadSchemaVersion(compact),
                CreatedUtc = DateTimeOffset.UtcNow,
                Platform = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux",
                DatabaseName = options.Anonymize.Any ? "PhotoDeepView.db" : Path.GetFileName(databasePath),
                Photos = paths.Count,
                Roots = PathRemapper.FindRoots(paths, options.Anonymize.Paths == SharePathMode.Keep ? folders : []).Select(r => new ArchiveRoot(r.Root, r.Photos)).ToList(),
                Anonymized = anonymized,
            };

            var zipPath = options.Password is null ? partial : Path.Combine(work, "archive.zip");
            File.Delete(partial);
            var previews = 0;
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(compact, DatabaseEntry, CompressionLevel.Optimal);
                if (options.PreviewSize > 0)
                {
                    var written = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i < photos.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        progress?.Report(new ShareProgress(i, photos.Count));
                        var photo = photos[i];
                        if (!Imaging.ThumbnailCache.IsSha256(photo.Sha256) || !written.Add(photo.Sha256)) continue;
                        byte[]? source;
                        try
                        {
                            source = await previewSource(photo, cancellationToken).ConfigureAwait(false);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ImageMagick.MagickException)
                        {
                            source = null;
                        }
                        if (source is null || CleanPreview(source, options.PreviewSize) is not { } clean) continue;
                        using var entry = zip.CreateEntry(PreviewsFolder + photo.Sha256 + ".jpg", CompressionLevel.NoCompression).Open();
                        await entry.WriteAsync(clean, cancellationToken).ConfigureAwait(false);
                        previews++;
                    }
                    progress?.Report(new ShareProgress(photos.Count, photos.Count));
                }
                manifest = manifest with { Previews = previews };
                using var stream = zip.CreateEntry(ManifestEntry).Open();
                JsonSerializer.Serialize(stream, manifest, Json);
            }
            if (options.Password is { } pass) ArchiveCrypto.Encrypt(zipPath, partial, pass);
            File.Move(partial, archivePath); // n'écrase pas : une archive incomplète ne porte jamais le nom final
            return manifest;
        }
        finally
        {
            TryDeleteFile(partial);
            TryDelete(work);
        }
    }

    /// <summary>
    /// Aperçu à partager : orienté, réduit, réencodé en JPEG <b>sans aucune métadonnée</b> (ni GPS, ni numéro de
    /// série, ni profil). Null si l'image n'est pas lisible.
    /// </summary>
    public static byte[]? CleanPreview(byte[] image, int size)
    {
        try
        {
            using var magick = new ImageMagick.MagickImage(image, ImageMagick.MagickFormat.Jpeg);
            magick.AutoOrient();
            if (magick.Width > size || magick.Height > size) magick.Resize(new ImageMagick.MagickGeometry((uint)size, (uint)size));
            magick.Strip();
            magick.Format = ImageMagick.MagickFormat.Jpeg;
            magick.Quality = 85;
            return magick.ToByteArray();
        }
        catch (ImageMagick.MagickException)
        {
            return null;
        }
    }

    /// <summary>
    /// 2.9 : copie les aperçus d'une archive dans <paramref name="folder"/> (« empreinte-suffixe.jpg »), pour consulter
    /// les photos sans leurs fichiers. Seuls les noms d'empreinte valides, les JPEG et les tailles raisonnables sont
    /// acceptés ; un aperçu déjà présent n'est pas remplacé. Renvoie le nombre d'aperçus copiés.
    /// </summary>
    public static int ExtractPreviews(string archivePath, string folder, string suffix)
    {
        var manifest = ReadManifest(archivePath);
        if (manifest.Previews <= 0) return 0;
        Directory.CreateDirectory(folder);
        var copied = 0;
        using var zip = ZipFile.OpenRead(archivePath);
        foreach (var entry in zip.Entries)
        {
            if (copied >= manifest.Previews) break;
            if (!entry.FullName.StartsWith(PreviewsFolder, StringComparison.Ordinal) || !entry.FullName.EndsWith(".jpg", StringComparison.Ordinal)) continue;
            var sha = entry.FullName[PreviewsFolder.Length..^4];
            if (!Imaging.ThumbnailCache.IsSha256(sha) || entry.Length is <= 3 or > MaxPreviewBytes) continue;
            var target = Path.Combine(folder, $"{sha}{suffix}.jpg");
            if (File.Exists(target)) continue;
            if (FreeSpace(folder) is { } free && entry.Length > free - FreeSpaceMargin) break;
            using var input = entry.Open();
            var bytes = new byte[entry.Length];
            input.ReadExactly(bytes);
            if (bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF) continue;
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, target, overwrite: false);
            copied++;
        }
        return copied;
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
