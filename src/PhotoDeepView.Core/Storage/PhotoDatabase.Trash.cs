using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Backup;

namespace PhotoDeepView.Core.Storage;

/// <summary>Une photo retirée de la base et gardée dans la corbeille.</summary>
public sealed record TrashEntry(long Id, long PhotoId, string Path, string Sha256, string Reason, DateTimeOffset DeletedUtc)
{
    public string FileName => System.IO.Path.GetFileName(Path.Replace('\\', '/'));

    /// <summary>Jours restants avant l'effacement définitif.</summary>
    public int DaysLeft(int retentionDays, DateTimeOffset now) =>
        Math.Max(0, (int)Math.Ceiling((DeletedUtc.AddDays(retentionDays) - now).TotalDays));
}

/// <summary>Résultat d'une restauration depuis la corbeille.</summary>
public enum RestoreOutcome
{
    /// <summary>La fiche est revenue telle qu'elle était.</summary>
    Restored,

    /// <summary>La photo avait été indexée à nouveau entre-temps : son travail humain a été réappliqué sur la nouvelle fiche.</summary>
    Merged,

    NotFound,
}

/// <summary>
/// 2.6 : corbeille de la base. Retirer une photo de l'index la met ici avec toute sa fiche (description, métadonnées,
/// visages, mots-clés, séries, tirages…) pendant un délai (30 jours par défaut) où elle peut être restaurée.
/// Les fichiers originaux ne sont jamais touchés.
/// </summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Tables liées à une photo par photo_id, gardées dans la corbeille (les colonnes id sont recréées).</summary>
    private static readonly string[] TrashTables =
    [
        "metadata", "lightroom_refs", "embeddings", "annotations", "series_photos", "photo_keywords", "publish_texts",
        "print_records", "description_translations", "photo_tech", "pending_faces", "web_images", "web_image_pages",
        "photo_nature",
    ];

    /// <summary>Tables dont la colonne id est propre à la ligne (renumérotée à la restauration).</summary>
    private static readonly HashSet<string> TablesWithOwnId = ["annotations", "print_records"];

    /// <summary>Met des photos à la corbeille (et les retire de l'index). Renvoie le nombre de photos mises à la corbeille.</summary>
    public int MoveToTrash(IEnumerable<long> ids, string reason = "")
    {
        var count = 0;
        var now = Iso(DateTimeOffset.UtcNow);
        // Instantanés d'abord (lecture), puis une seule transaction pour les écritures.
        var payloads = ids.Distinct().Select(id => (Id: id, Payload: Snapshot(id))).Where(p => p.Payload is not null).ToList();
        using var tx = _connection.BeginTransaction();
        foreach (var (id, payload) in payloads)
        {
            var photo = payload!["photo"]!.AsObject();
            Execute("INSERT INTO trash (photo_id, path, sha256, reason, deleted_utc, payload) VALUES ($id, $p, $s, $r, $now, $json);", tx,
                ("$id", id), ("$p", (string)photo["path"]!), ("$s", (string)photo["sha256"]!), ("$r", reason), ("$now", now),
                ("$json", payload!.ToJsonString()));
            Execute("DELETE FROM photos WHERE id = $id;", tx, ("$id", id));
            count++;
        }
        tx.Commit();
        return count;
    }

    private JsonObject? Snapshot(long id, SqliteTransaction? tx = null)
    {
        var photo = Rows("SELECT * FROM photos WHERE id = $id;", tx, id).FirstOrDefault();
        if (photo is null) return null;
        var tables = new JsonObject();
        foreach (var table in TrashTables)
        {
            var rows = Rows($"SELECT * FROM {table} WHERE photo_id = $id;", tx, id);
            if (rows.Count > 0) tables[table] = new JsonArray([.. rows]);
        }
        var faces = Rows("SELECT * FROM faces WHERE photo_id = $id;", tx, id);
        var rejections = Rows("SELECT r.* FROM face_rejections r JOIN faces f ON f.id = r.face_id WHERE f.photo_id = $id;", tx, id);
        // Images web dont cette photo était l'original : le lien sera refait à la restauration.
        var webLinks = new JsonArray();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT photo_id FROM web_images WHERE original_id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) webLinks.Add(r.GetInt64(0));
        }
        return new JsonObject
        {
            ["photo"] = photo,
            ["tables"] = tables,
            ["faces"] = new JsonArray([.. faces]),
            ["face_rejections"] = new JsonArray([.. rejections]),
            ["web_originals"] = webLinks,
            // Pour réappliquer le travail humain si la photo a été indexée à nouveau entre-temps.
            ["human"] = JsonSerializer.SerializeToNode(ExportPhoto(id, 1), HumanWorkFile.Json),
        };
    }

    private List<JsonObject> Rows(string sql, SqliteTransaction? tx, long id)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        var rows = new List<JsonObject>();
        while (r.Read())
        {
            var row = new JsonObject();
            for (var i = 0; i < r.FieldCount; i++)
            {
                row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i) switch
                {
                    byte[] bytes => new JsonObject { ["base64"] = Convert.ToBase64String(bytes) },
                    long l => JsonValue.Create(l),
                    double d => JsonValue.Create(d),
                    string s => JsonValue.Create(s),
                    var other => JsonValue.Create(Convert.ToString(other, CultureInfo.InvariantCulture)),
                };
            }
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>Photos de la corbeille, la plus récemment retirée d'abord.</summary>
    public IReadOnlyList<TrashEntry> GetTrash()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, photo_id, path, sha256, reason, deleted_utc FROM trash ORDER BY deleted_utc DESC, id DESC;";
        using var r = cmd.ExecuteReader();
        var list = new List<TrashEntry>();
        while (r.Read())
        {
            list.Add(new TrashEntry(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture)));
        }
        return list;
    }

    public int CountTrash() => Convert.ToInt32(Scalar("SELECT count(*) FROM trash;"), CultureInfo.InvariantCulture);

    /// <summary>Efface définitivement de la corbeille (les fichiers originaux ne sont pas touchés).</summary>
    public int DeleteFromTrash(IEnumerable<long> trashIds)
    {
        var n = 0;
        using var tx = _connection.BeginTransaction();
        foreach (var id in trashIds.Distinct())
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM trash WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            n += cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return n;
    }

    /// <summary>Efface les photos restées plus de <paramref name="retentionDays"/> jours dans la corbeille.</summary>
    public int PurgeTrash(int retentionDays, DateTimeOffset? now = null)
    {
        var cutoff = Iso((now ?? DateTimeOffset.UtcNow).ToUniversalTime().AddDays(-Math.Max(1, retentionDays)));
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM trash WHERE deleted_utc < $c;";
        cmd.Parameters.AddWithValue("$c", cutoff);
        return cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Remet une photo de la corbeille dans la base, avec toute sa fiche. Si la photo a été indexée à nouveau entre-temps
    /// (même chemin), son travail humain est réappliqué sur la nouvelle fiche. Le chemin est retiré des exclusions.
    /// </summary>
    public (RestoreOutcome Outcome, long PhotoId) RestoreFromTrash(long trashId)
    {
        string? json;
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT payload FROM trash WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", trashId);
            json = cmd.ExecuteScalar() as string;
        }
        if (json is null || JsonNode.Parse(json) is not JsonObject payload) return (RestoreOutcome.NotFound, 0);
        var photo = payload["photo"]!.AsObject();
        var path = (string)photo["path"]!;
        RemoveExclusions([path]);

        if (GetByPath(path) is { } current)
        {
            if (payload["human"]?.Deserialize<HumanWorkPhoto>(HumanWorkFile.Json) is { } work)
            {
                ApplyPhotoWork(current.Id, work, replaceConflicts: false);
            }
            DeleteFromTrash([trashId]);
            return (RestoreOutcome.Merged, current.Id);
        }

        using var tx = _connection.BeginTransaction();
        var oldId = (long)photo["id"]!;
        var idFree = Scalar2Tx("SELECT count(*) FROM photos WHERE id = $id;", tx, ("$id", oldId)) is long n && n == 0;
        var newId = Insert("photos", photo, tx, skip: idFree ? null : "id");
        foreach (var (table, rows) in payload["tables"]!.AsObject())
        {
            if (!TrashTables.Contains(table)) continue;
            foreach (var row in rows!.AsArray().OfType<JsonObject>())
            {
                row["photo_id"] = newId;
                TryInsert(table, row, tx, skip: TablesWithOwnId.Contains(table) ? "id" : null);
            }
        }
        var faceIds = new Dictionary<long, long>();
        foreach (var face in payload["faces"]!.AsArray().OfType<JsonObject>())
        {
            var old = (long)face["id"]!;
            face["photo_id"] = newId;
            // Une personne effacée entre-temps : le visage revient sans nom.
            if (face["person_id"] is { } person && Scalar2Tx("SELECT count(*) FROM persons WHERE id = $p;", tx, ("$p", (long)person!)) is long c && c == 0)
            {
                face["person_id"] = null;
            }
            if (TryInsert("faces", face, tx, skip: "id") is { } created) faceIds[old] = created;
        }
        foreach (var rejection in payload["face_rejections"]!.AsArray().OfType<JsonObject>())
        {
            if (!faceIds.TryGetValue((long)rejection["face_id"]!, out var faceId)) continue;
            rejection["face_id"] = faceId;
            TryInsert("face_rejections", rejection, tx);
        }
        foreach (var web in payload["web_originals"]?.AsArray() ?? [])
        {
            Execute("UPDATE web_images SET original_id = $o WHERE photo_id = $p AND original_id IS NULL;", tx, ("$o", newId), ("$p", (long)web!));
        }
        Execute("DELETE FROM trash WHERE id = $id;", tx, ("$id", trashId));
        tx.Commit();
        return (RestoreOutcome.Restored, newId);
    }

    private long? TryInsert(string table, JsonObject row, SqliteTransaction tx, string? skip = null)
    {
        // Une ligne qui ne peut plus revenir (série ou site web effacé entre-temps) est laissée de côté.
        Execute("SAVEPOINT trash_row;", tx);
        try
        {
            var id = Insert(table, row, tx, skip);
            Execute("RELEASE trash_row;", tx);
            return id;
        }
        catch (SqliteException)
        {
            Execute("ROLLBACK TO trash_row; RELEASE trash_row;", tx);
            return null;
        }
    }

    /// <summary>Insère une ligne gardée en JSON, avec les seules colonnes que la table a encore. Renvoie le rowid.</summary>
    private long Insert(string table, JsonObject row, SqliteTransaction tx, string? skip = null)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = _connection.CreateCommand())
        {
            info.Transaction = tx;
            info.CommandText = $"SELECT name FROM pragma_table_info('{table}');";
            using var r = info.ExecuteReader();
            while (r.Read()) columns.Add(r.GetString(0));
        }
        var values = row.Where(kv => columns.Contains(kv.Key) && !string.Equals(kv.Key, skip, StringComparison.OrdinalIgnoreCase)).ToList();
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"INSERT INTO {table} ({string.Join(", ", values.Select(v => "\"" + v.Key + "\""))}) "
                          + $"VALUES ({string.Join(", ", values.Select((_, i) => "$v" + i))}) RETURNING rowid;";
        for (var i = 0; i < values.Count; i++)
        {
            cmd.Parameters.AddWithValue("$v" + i, values[i].Value switch
            {
                null => DBNull.Value,
                JsonObject o when o["base64"] is { } b => Convert.FromBase64String((string)b!),
                JsonValue v when v.TryGetValue<long>(out var l) => l,
                JsonValue v when v.TryGetValue<double>(out var d) => d,
                JsonValue v => (object)(v.GetValue<string>()),
                var other => other.ToJsonString(),
            });
        }
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
