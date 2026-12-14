using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Series;

namespace PhotoDeepView.Core.Storage;

/// <summary>Une série (ou un projet) : des photos choisies par l'utilisateur, dans un ordre.</summary>
public sealed record PhotoSeries(long Id, string Name, string Note, int Count, DateTimeOffset CreatedUtc);

/// <summary>Séries et projets (v1.5). Retirer une photo d'une série ou supprimer une série ne touche jamais aux photos.</summary>
public sealed partial class PhotoDatabase
{
    public IReadOnlyList<PhotoSeries> GetSeries()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT s.id, s.name, s.note, s.created_utc, (SELECT count(*) FROM series_photos sp WHERE sp.series_id = s.id)
            FROM series s ORDER BY s.name COLLATE NOCASE;
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<PhotoSeries>();
        while (r.Read())
        {
            list.Add(new PhotoSeries(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(4),
                DateTimeOffset.Parse(r.GetString(3), CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Série de ce nom (casse et accents ignorés), ou null.</summary>
    public PhotoSeries? FindSeries(string name)
    {
        var folded = Fold(name.Trim());
        return GetSeries().FirstOrDefault(s => Fold(s.Name) == folded);
    }

    /// <summary>Crée une série avec ces photos, dans cet ordre. Refuse un nom déjà pris.</summary>
    public long CreateSeries(string name, IEnumerable<long> photoIds, string note = "")
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException(L.T("Donnez un nom à la série."));
        if (FindSeries(name) is not null) throw new InvalidOperationException(L.F("Une série « {0} » existe déjà.", name));
        using var tx = _connection.BeginTransaction();
        Execute("INSERT INTO series (name, note, created_utc) VALUES ($n, $note, $t);", tx,
            ("$n", name), ("$note", note), ("$t", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
        var id = Convert.ToInt64(Scalar2Tx("SELECT last_insert_rowid();", tx), CultureInfo.InvariantCulture);
        AddToSeries(id, photoIds, tx);
        tx.Commit();
        return id;
    }

    /// <summary>Ajoute des photos à la fin d'une série (celles qui y sont déjà gardent leur place). Renvoie le nombre ajouté.</summary>
    public int AddToSeries(long seriesId, IEnumerable<long> photoIds) => AddToSeries(seriesId, photoIds, null);

    private int AddToSeries(long seriesId, IEnumerable<long> photoIds, SqliteTransaction? tx)
    {
        var next = Convert.ToInt32(Scalar2Tx("SELECT coalesce(max(position), -1) + 1 FROM series_photos WHERE series_id = $s;", tx, ("$s", seriesId)),
            CultureInfo.InvariantCulture);
        var added = 0;
        foreach (var photoId in photoIds.Distinct())
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT OR IGNORE INTO series_photos (series_id, photo_id, position)
                SELECT $s, $p, $pos WHERE EXISTS (SELECT 1 FROM photos WHERE id = $p);
                """;
            cmd.Parameters.AddWithValue("$s", seriesId);
            cmd.Parameters.AddWithValue("$p", photoId);
            cmd.Parameters.AddWithValue("$pos", next);
            if (cmd.ExecuteNonQuery() > 0)
            {
                next++;
                added++;
            }
        }
        return added;
    }

    /// <summary>Retire des photos d'une série (les photos restent dans la base).</summary>
    public int RemoveFromSeries(long seriesId, IEnumerable<long> photoIds)
    {
        var removed = 0;
        foreach (var photoId in photoIds.Distinct())
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "DELETE FROM series_photos WHERE series_id = $s AND photo_id = $p;";
            cmd.Parameters.AddWithValue("$s", seriesId);
            cmd.Parameters.AddWithValue("$p", photoId);
            removed += cmd.ExecuteNonQuery();
        }
        return removed;
    }

    /// <summary>Change l'ordre d'une série : les photos données d'abord, dans cet ordre, puis les autres.</summary>
    public void ReorderSeries(long seriesId, IReadOnlyList<long> photoIds)
    {
        var order = photoIds.Concat(GetSeriesPhotoIds(seriesId)).Distinct().ToList();
        using var tx = _connection.BeginTransaction();
        for (var i = 0; i < order.Count; i++)
        {
            Execute("UPDATE series_photos SET position = $pos WHERE series_id = $s AND photo_id = $p;", tx,
                ("$pos", i), ("$s", seriesId), ("$p", order[i]));
        }
        tx.Commit();
    }

    public void RenameSeries(long seriesId, string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException(L.T("Donnez un nom à la série."));
        if (FindSeries(name) is { } other && other.Id != seriesId) throw new InvalidOperationException(L.F("Une série « {0} » existe déjà.", name));
        Execute("UPDATE series SET name = $n WHERE id = $id;", null, ("$n", name), ("$id", seriesId));
    }

    public void SetSeriesNote(long seriesId, string note) =>
        Execute("UPDATE series SET note = $n WHERE id = $id;", null, ("$n", note), ("$id", seriesId));

    /// <summary>Supprime la série seulement : ses photos restent dans la base et sur le disque.</summary>
    public void DeleteSeries(long seriesId) => Execute("DELETE FROM series WHERE id = $id;", null, ("$id", seriesId));

    /// <summary>Photos d'une série, dans son ordre.</summary>
    /// <summary>Photos d'une série, dans leur ordre, avec ce qu'il faut pour proposer un ordre d'accrochage.</summary>
    public IReadOnlyList<Series.OrderPhoto> GetOrderPhotos(long seriesId) =>
        GetSeriesPhotoIds(seriesId).Select(GetById).OfType<Models.PhotoRecord>()
            .Select(p => new Series.OrderPhoto(p.Id, System.IO.Path.GetFileName(p.Path), p.Description, GetKeywordNamesOfPhoto(p.Id),
                GetVisualSignature(p.Id), p.TakenAt))
            .ToList();

    public IReadOnlyList<long> GetSeriesPhotoIds(long seriesId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT photo_id FROM series_photos WHERE series_id = $s ORDER BY position, photo_id;";
        cmd.Parameters.AddWithValue("$s", seriesId);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Photos rangées dans au moins une série : elles ne sont plus proposées dans les séances.</summary>
    public IReadOnlySet<long> PhotosInSeries()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT photo_id FROM series_photos;";
        using var r = cmd.ExecuteReader();
        var ids = new HashSet<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Ce qu'il faut pour proposer des séances : date, appareil, position, dossier et personnes nommées.</summary>
    public IReadOnlyList<SessionPhoto> GetSessionPhotos()
    {
        var people = new Dictionary<long, List<string>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = """
                SELECT DISTINCT f.photo_id, p.name FROM faces f JOIN persons p ON p.id = f.person_id
                WHERE f.ignored = 0 ORDER BY p.name;
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                if (!people.TryGetValue(id, out var names)) people[id] = names = [];
                names.Add(r.GetString(1));
            }
        }
        using var c = _connection.CreateCommand();
        c.CommandText = "SELECT id, path, taken_at, camera_model, latitude, longitude FROM photos WHERE taken_at IS NOT NULL;";
        using var reader = c.ExecuteReader();
        var list = new List<SessionPhoto>();
        while (reader.Read())
        {
            if (!DateTimeOffset.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.None, out var taken)) continue;
            var id = reader.GetInt64(0);
            list.Add(new SessionPhoto(id, reader.GetString(1), taken,
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetDouble(4),
                reader.IsDBNull(5) ? null : reader.GetDouble(5),
                people.TryGetValue(id, out var names) ? names : []));
        }
        return list;
    }

    private object? Scalar2Tx(string sql, SqliteTransaction? tx, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteScalar();
    }
}
