using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Lightroom;

/// <summary>
/// Lit un catalogue Lightroom Classic (.lrcat, base SQLite) en lecture seule.
/// Le chemin complet d'une photo = AgLibraryRootFolder.absolutePath + AgLibraryFolder.pathFromRoot + AgLibraryFile.idx_filename.
/// </summary>
public sealed class LightroomCatalogReader
{
    private const string BaseQuery = """
        SELECT f.id_local, r.absolutePath, fo.pathFromRoot, f.idx_filename, {0}, {1}
        FROM AgLibraryFile f
        JOIN AgLibraryFolder fo ON fo.id_local = f.folder
        JOIN AgLibraryRootFolder r ON r.id_local = fo.rootFolder
        {2}
        """;

    /// <summary>Cherche les fichiers .lrcat dans un dossier et ses sous-dossiers.</summary>
    public static IEnumerable<string> FindCatalogs(string folder) =>
        Directory.EnumerateFiles(folder, "*.lrcat", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MatchCasing = MatchCasing.CaseInsensitive,
        });

    /// <summary>Renvoie toutes les photos référencées par le catalogue.</summary>
    public IReadOnlyList<LightroomReference> ReadAll(string catalogPath)
    {
        try
        {
            return ReadFrom(catalogPath, catalogPath);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) // SQLITE_BUSY / SQLITE_LOCKED : Lightroom est ouvert
        {
            var copy = CopyToTemp(catalogPath);
            try
            {
                return ReadFrom(copy, catalogPath);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                TryDelete(copy);
            }
        }
    }

    /// <summary>
    /// Mots-clés des fichiers donnés, avec leur hiérarchie (« Lieux|Suisse|Lavaux »), lus en lecture seule dans le catalogue.
    /// Un catalogue sans tables de mots-clés renvoie une liste vide.
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<string[]>> ReadKeywords(string catalogPath, IEnumerable<long> fileIds)
    {
        var wanted = fileIds.ToHashSet();
        try
        {
            return ReadKeywordsFrom(catalogPath, wanted);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6) // Lightroom est ouvert : on lit une copie
        {
            var copy = CopyToTemp(catalogPath);
            try
            {
                return ReadKeywordsFrom(copy, wanted);
            }
            finally
            {
                SqliteConnection.ClearAllPools();
                TryDelete(copy);
            }
        }
    }

    private static Dictionary<long, IReadOnlyList<string[]>> ReadKeywordsFrom(string dbPath, HashSet<long> wanted)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }
        var result = new Dictionary<long, IReadOnlyList<string[]>>();
        if (!tables.Contains("AgLibraryKeyword") || !tables.Contains("AgLibraryKeywordImage") || !tables.Contains("Adobe_images")) return result;

        // Arbre des mots-clés : la racine de Lightroom n'a pas de nom.
        var nodes = new Dictionary<long, (string? Name, long? Parent)>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id_local, name, parent FROM AgLibraryKeyword;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                nodes[r.GetInt64(0)] = (r.IsDBNull(1) ? null : r.GetValue(1)?.ToString(), r.IsDBNull(2) ? null : Convert.ToInt64(r.GetValue(2), System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        string[] PathOf(long id)
        {
            var path = new List<string>();
            for (long? current = id; current is { } c && nodes.TryGetValue(c, out var node) && path.Count < 50; current = node.Parent)
            {
                if (!string.IsNullOrWhiteSpace(node.Name)) path.Insert(0, node.Name.Trim());
            }
            return [.. path];
        }

        var lists = new Dictionary<long, List<string[]>>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT i.rootFile, ki.tag FROM AgLibraryKeywordImage ki JOIN Adobe_images i ON i.id_local = ki.image;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (r.IsDBNull(0) || r.IsDBNull(1)) continue;
                var file = Convert.ToInt64(r.GetValue(0), System.Globalization.CultureInfo.InvariantCulture);
                if (!wanted.Contains(file)) continue;
                var path = PathOf(Convert.ToInt64(r.GetValue(1), System.Globalization.CultureInfo.InvariantCulture));
                if (path.Length == 0) continue;
                if (!lists.TryGetValue(file, out var list)) lists[file] = list = [];
                if (!list.Any(p => p.SequenceEqual(path, StringComparer.OrdinalIgnoreCase))) list.Add(path);
            }
        }
        foreach (var (file, list) in lists) result[file] = list;
        return result;
    }

    private static List<LightroomReference> ReadFrom(string dbPath, string reportedCatalogPath)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString();

        using var connection = new SqliteConnection(cs);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = BuildQuery(connection);

        var results = new List<LightroomReference>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var root = reader.GetString(1);
            var sub = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            var name = reader.GetString(3);
            results.Add(new LightroomReference(reportedCatalogPath, Combine(root, sub, name), reader.GetInt64(0))
            {
                CaptureTime = reader.IsDBNull(4) ? null : ParseCaptureTime(reader.GetValue(4)?.ToString()),
                CameraModel = reader.IsDBNull(5) ? null : reader.GetValue(5)?.ToString(),
            });
        }
        return results;
    }

    /// <summary>
    /// Date et appareil viennent de tables (Adobe_images, AgHarvestedExifMetadata, AgInternedExifCameraModel)
    /// qu'on n'utilise que si elles existent, pour rester compatible avec les différentes versions de Lightroom.
    /// Une copie virtuelle partage le fichier de l'original : on garde une seule ligne par fichier.
    /// </summary>
    private static string BuildQuery(SqliteConnection connection)
    {
        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }

        var hasImages = tables.Contains("Adobe_images");
        var hasCamera = hasImages && tables.Contains("AgHarvestedExifMetadata") && tables.Contains("AgInternedExifCameraModel");
        var joins = "";
        if (hasImages)
        {
            joins += "LEFT JOIN Adobe_images i ON i.id_local = (SELECT min(id_local) FROM Adobe_images WHERE rootFile = f.id_local)\n";
        }
        if (hasCamera)
        {
            joins += "LEFT JOIN AgHarvestedExifMetadata em ON em.image = i.id_local\n"
                   + "LEFT JOIN AgInternedExifCameraModel cm ON cm.id_local = em.cameraModelRef\n";
        }
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, BaseQuery,
            hasImages ? "i.captureTime" : "NULL", hasCamera ? "cm.value" : "NULL", joins);
    }

    /// <summary>Lightroom écrit la date sous la forme « 2019-05-12T14:23:11 », parfois avec fractions ou fuseau : on garde l'heure locale.</summary>
    internal static DateTime? ParseCaptureTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length < 19)
        {
            return null;
        }
        return DateTime.TryParseExact(text[..19], "yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var d) ? d : null;
    }

    internal static string Combine(string root, string sub, string name)
    {
        var sep = root.Contains('\\') && !root.Contains('/') ? '\\' : '/';
        var path = root.TrimEnd('/', '\\');
        if (!string.IsNullOrEmpty(sub))
        {
            path += sep + sub.Trim('/', '\\').Replace('/', sep);
        }
        return path + sep + name;
    }

    private static string CopyToTemp(string catalogPath)
    {
        var copy = Path.Combine(Path.GetTempPath(), $"{TempPrefix}{Guid.NewGuid():N}.lrcat");
        using (var source = new FileStream(catalogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var target = File.Create(copy))
        {
            source.CopyTo(target);
        }
        var wal = catalogPath + "-wal";
        if (File.Exists(wal))
        {
            using var source = new FileStream(wal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var target = File.Create(copy + "-wal");
            source.CopyTo(target);
        }
        return copy;
    }

    private const string TempPrefix = "pdv-lrcat-copy-";

    /// <summary>
    /// Supprime la copie temporaire et ses fichiers -wal/-shm. Garde-fou : ne supprime rien qui ne soit pas
    /// une copie créée par <see cref="CopyToTemp"/> (dossier temporaire du système, nom « pdv-lrcat-copy-… »),
    /// pour ne jamais pouvoir toucher un catalogue ou une photo de l'utilisateur.
    /// </summary>
    internal static void TryDelete(string copy)
    {
        if (!IsOwnTempCopy(copy))
        {
            return;
        }
        foreach (var f in new[] { copy, copy + "-wal", copy + "-shm" })
        {
            try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    internal static bool IsOwnTempCopy(string path)
    {
        var full = Path.GetFullPath(path);
        var temp = Path.GetFullPath(Path.GetTempPath());
        return string.Equals(Path.GetDirectoryName(full)?.TrimEnd(Path.DirectorySeparatorChar),
                   temp.TrimEnd(Path.DirectorySeparatorChar), StringComparison.Ordinal)
               && Path.GetFileName(full).StartsWith(TempPrefix, StringComparison.Ordinal)
               && full.EndsWith(".lrcat", StringComparison.Ordinal);
    }

}
