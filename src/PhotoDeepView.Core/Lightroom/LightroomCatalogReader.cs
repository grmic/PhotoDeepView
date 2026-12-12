using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Lightroom;

/// <summary>
/// Lit un catalogue Lightroom Classic (.lrcat, base SQLite) en lecture seule.
/// Le chemin complet d'une photo = AgLibraryRootFolder.absolutePath + AgLibraryFolder.pathFromRoot + AgLibraryFile.idx_filename.
/// </summary>
public sealed class LightroomCatalogReader
{
    private const string Query = """
        SELECT f.id_local, r.absolutePath, fo.pathFromRoot, f.idx_filename
        FROM AgLibraryFile f
        JOIN AgLibraryFolder fo ON fo.id_local = f.folder
        JOIN AgLibraryRootFolder r ON r.id_local = fo.rootFolder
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
        command.CommandText = Query;

        var results = new List<LightroomReference>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var root = reader.GetString(1);
            var sub = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            var name = reader.GetString(3);
            results.Add(new LightroomReference(reportedCatalogPath, Combine(root, sub, name), reader.GetInt64(0)));
        }
        return results;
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
