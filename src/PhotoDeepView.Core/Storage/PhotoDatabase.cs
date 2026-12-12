using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Storage;

/// <summary>Base SQLite de PhotoDeepView : photos, métadonnées, liens Lightroom, recherche plein texte (FTS5).</summary>
public sealed class PhotoDatabase : IDisposable
{
    private const int SchemaVersion = 1;
    private readonly SqliteConnection _connection;

    public PhotoDatabase(string databasePath)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString());
        _connection.Open();
        Execute("PRAGMA journal_mode = WAL;");
        EnsureSchema();
    }

    private void EnsureSchema()
    {
        var current = Convert.ToInt32(Scalar("PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (current >= SchemaVersion)
        {
            return;
        }

        using var tx = _connection.BeginTransaction();
        Execute("""
            CREATE TABLE IF NOT EXISTS photos (
                id                   INTEGER PRIMARY KEY,
                path                 TEXT NOT NULL UNIQUE,
                sha256               TEXT NOT NULL,
                size_bytes           INTEGER NOT NULL,
                modified_utc         TEXT NOT NULL,
                taken_at             TEXT,
                camera_model         TEXT,
                latitude             REAL,
                longitude            REAL,
                description          TEXT,
                description_language TEXT,
                description_model    TEXT,
                status               INTEGER NOT NULL DEFAULT 0,
                updated_utc          TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_photos_sha256 ON photos(sha256);
            CREATE INDEX IF NOT EXISTS ix_photos_status ON photos(status);

            CREATE TABLE IF NOT EXISTS metadata (
                photo_id  INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                directory TEXT NOT NULL,
                tag       TEXT NOT NULL,
                value     TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_metadata_photo ON metadata(photo_id);

            CREATE TABLE IF NOT EXISTS lightroom_refs (
                photo_id     INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                catalog_path TEXT NOT NULL,
                lr_file_id   INTEGER NOT NULL,
                lr_path      TEXT NOT NULL,
                PRIMARY KEY (photo_id, catalog_path, lr_file_id)
            );

            CREATE VIRTUAL TABLE IF NOT EXISTS photos_fts USING fts5(
                description, path, content='photos', content_rowid='id', tokenize='unicode61 remove_diacritics 2'
            );
            CREATE TRIGGER IF NOT EXISTS photos_ai AFTER INSERT ON photos BEGIN
                INSERT INTO photos_fts(rowid, description, path) VALUES (new.id, new.description, new.path);
            END;
            CREATE TRIGGER IF NOT EXISTS photos_ad AFTER DELETE ON photos BEGIN
                INSERT INTO photos_fts(photos_fts, rowid, description, path) VALUES ('delete', old.id, old.description, old.path);
            END;
            CREATE TRIGGER IF NOT EXISTS photos_au AFTER UPDATE ON photos BEGIN
                INSERT INTO photos_fts(photos_fts, rowid, description, path) VALUES ('delete', old.id, old.description, old.path);
                INSERT INTO photos_fts(rowid, description, path) VALUES (new.id, new.description, new.path);
            END;
            """, tx);
        Execute($"PRAGMA user_version = {SchemaVersion};", tx);
        tx.Commit();
    }

    /// <summary>Insère ou met à jour une photo (clé : chemin) et renvoie son identifiant.</summary>
    public long UpsertPhoto(PhotoRecord photo)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO photos (path, sha256, size_bytes, modified_utc, taken_at, camera_model, latitude, longitude,
                                description, description_language, description_model, status, updated_utc)
            VALUES ($path, $sha, $size, $mod, $taken, $camera, $lat, $lon, $desc, $lang, $model, $status, $now)
            ON CONFLICT(path) DO UPDATE SET
                sha256 = excluded.sha256, size_bytes = excluded.size_bytes, modified_utc = excluded.modified_utc,
                taken_at = excluded.taken_at, camera_model = excluded.camera_model,
                latitude = excluded.latitude, longitude = excluded.longitude,
                description = excluded.description, description_language = excluded.description_language,
                description_model = excluded.description_model, status = excluded.status, updated_utc = excluded.updated_utc
            RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$path", photo.Path);
        cmd.Parameters.AddWithValue("$sha", photo.Sha256);
        cmd.Parameters.AddWithValue("$size", photo.SizeBytes);
        cmd.Parameters.AddWithValue("$mod", photo.ModifiedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$taken", (object?)photo.TakenAt?.ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$camera", (object?)photo.CameraModel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lat", (object?)photo.Latitude ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lon", (object?)photo.Longitude ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$desc", (object?)photo.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lang", (object?)photo.DescriptionLanguage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$model", (object?)photo.DescriptionModel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$status", (int)photo.Status);
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public PhotoRecord? GetByPath(string path) => QueryPhotos("WHERE path = $p", ("$p", path)).FirstOrDefault();

    /// <summary>Une photo déjà décrite qui a la même empreinte (photo déplacée ou dupliquée).</summary>
    public PhotoRecord? FindDescribedBySha256(string sha256) =>
        QueryPhotos("WHERE sha256 = $s AND status = 2 LIMIT 1", ("$s", sha256)).FirstOrDefault();

    public void ReplaceMetadata(long photoId, IEnumerable<MetadataEntry> entries)
    {
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM metadata WHERE photo_id = $id;", tx, ("$id", photoId));
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO metadata (photo_id, directory, tag, value) VALUES ($id, $d, $t, $v);";
        var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
        var pD = cmd.Parameters.Add("$d", SqliteType.Text);
        var pT = cmd.Parameters.Add("$t", SqliteType.Text);
        var pV = cmd.Parameters.Add("$v", SqliteType.Text);
        foreach (var e in entries)
        {
            pId.Value = photoId;
            pD.Value = e.Directory;
            pT.Value = e.Tag;
            pV.Value = (object?)e.Value ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public IReadOnlyList<MetadataEntry> GetMetadata(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT directory, tag, value FROM metadata WHERE photo_id = $id ORDER BY rowid;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<MetadataEntry>();
        while (r.Read())
        {
            list.Add(new MetadataEntry(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        }
        return list;
    }

    public void ReplaceLightroomRefs(long photoId, IEnumerable<LightroomReference> refs)
    {
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM lightroom_refs WHERE photo_id = $id;", tx, ("$id", photoId));
        foreach (var r in refs)
        {
            Execute("""
                INSERT OR IGNORE INTO lightroom_refs (photo_id, catalog_path, lr_file_id, lr_path)
                VALUES ($id, $c, $f, $p);
                """, tx, ("$id", photoId), ("$c", r.CatalogPath), ("$f", r.LightroomFileId), ("$p", r.FilePath));
        }
        tx.Commit();
    }

    public IReadOnlyList<LightroomReference> GetLightroomRefs(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT catalog_path, lr_path, lr_file_id FROM lightroom_refs WHERE photo_id = $id;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<LightroomReference>();
        while (r.Read())
        {
            list.Add(new LightroomReference(r.GetString(0), r.GetString(1), r.GetInt64(2)));
        }
        return list;
    }

    /// <summary>Recherche plein texte dans les descriptions et les chemins (syntaxe FTS5, accents ignorés).</summary>
    public IReadOnlyList<PhotoRecord> Search(string query, int limit = 200)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return QueryPhotos($"ORDER BY id DESC LIMIT {limit}");
        }
        return QueryPhotos(
            $"WHERE id IN (SELECT rowid FROM photos_fts WHERE photos_fts MATCH $q ORDER BY rank LIMIT {limit})",
            ("$q", ToFtsQuery(query)));
    }

    /// <summary>Transforme une saisie libre en requête FTS5 sûre : chaque mot devient un préfixe entre guillemets.</summary>
    internal static string ToFtsQuery(string input) =>
        string.Join(' ', input.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => "\"" + w.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"*"));

    private List<PhotoRecord> QueryPhotos(string where, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT id, path, sha256, size_bytes, modified_utc, taken_at, camera_model, latitude, longitude,
                   description, description_language, description_model, status
            FROM photos {where};
            """;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        using var r = cmd.ExecuteReader();
        var list = new List<PhotoRecord>();
        while (r.Read())
        {
            list.Add(new PhotoRecord
            {
                Id = r.GetInt64(0),
                Path = r.GetString(1),
                Sha256 = r.GetString(2),
                SizeBytes = r.GetInt64(3),
                ModifiedUtc = DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture),
                TakenAt = r.IsDBNull(5) ? null : DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture),
                CameraModel = r.IsDBNull(6) ? null : r.GetString(6),
                Latitude = r.IsDBNull(7) ? null : r.GetDouble(7),
                Longitude = r.IsDBNull(8) ? null : r.GetDouble(8),
                Description = r.IsDBNull(9) ? null : r.GetString(9),
                DescriptionLanguage = r.IsDBNull(10) ? null : r.GetString(10),
                DescriptionModel = r.IsDBNull(11) ? null : r.GetString(11),
                Status = (PhotoStatus)r.GetInt32(12),
            });
        }
        return list;
    }

    private void Execute(string sql, SqliteTransaction? tx = null, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _connection.Dispose();
}
