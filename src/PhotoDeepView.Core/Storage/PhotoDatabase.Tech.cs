using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.Core.Storage;

/// <summary>2.6 : valeurs techniques des photos (recherche avancée, priorités de l'IA).</summary>
public sealed partial class PhotoDatabase
{
    private void UpsertTech(long photoId, TechnicalInfo info, SqliteTransaction? tx)
    {
        Execute("""
            INSERT INTO photo_tech (photo_id, make, lens, focal_mm, focal35_mm, aperture, iso, exposure_s, width, height, rating, label)
            VALUES ($id, $make, $lens, $f, $f35, $ap, $iso, $exp, $w, $h, $rating, $label)
            ON CONFLICT(photo_id) DO UPDATE SET make = excluded.make, lens = excluded.lens, focal_mm = excluded.focal_mm,
                focal35_mm = excluded.focal35_mm, aperture = excluded.aperture, iso = excluded.iso, exposure_s = excluded.exposure_s,
                width = excluded.width, height = excluded.height, rating = excluded.rating, label = excluded.label;
            """, tx,
            ("$id", photoId),
            ("$make", (object?)info.Make ?? DBNull.Value),
            ("$lens", (object?)info.Lens ?? DBNull.Value),
            ("$f", (object?)info.FocalMm ?? DBNull.Value),
            ("$f35", (object?)info.Focal35Mm ?? DBNull.Value),
            ("$ap", (object?)info.Aperture ?? DBNull.Value),
            ("$iso", (object?)info.Iso ?? DBNull.Value),
            ("$exp", (object?)info.ExposureSeconds ?? DBNull.Value),
            ("$w", (object?)info.Width ?? DBNull.Value),
            ("$h", (object?)info.Height ?? DBNull.Value),
            ("$rating", (object?)info.Rating ?? DBNull.Value),
            ("$label", (object?)info.Label ?? DBNull.Value));
    }

    /// <summary>Migration vers la 2.6 : valeurs techniques tirées des métadonnées déjà enregistrées (sans relire les fichiers).</summary>
    private void BackfillTech(SqliteTransaction tx)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        var names = TechnicalInfo.Tags.Select((t, i) => $"$t{i}").ToList();
        cmd.CommandText = $"SELECT photo_id, directory, tag, value FROM metadata WHERE tag IN ({string.Join(", ", names)}) ORDER BY photo_id, rowid;";
        for (var i = 0; i < names.Count; i++) cmd.Parameters.AddWithValue(names[i], TechnicalInfo.Tags[i]);
        var rows = new List<(long Id, List<MetadataEntry> Entries)>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var id = r.GetInt64(0);
                if (rows.Count == 0 || rows[^1].Id != id) rows.Add((id, []));
                rows[^1].Entries.Add(new MetadataEntry(r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
            }
        }
        foreach (var (id, entries) in rows) UpsertTech(id, TechnicalInfo.FromEntries(entries), tx);
    }

    /// <summary>Valeurs techniques d'une photo (vides si ses métadonnées n'ont pas été lues).</summary>
    public TechnicalInfo GetTech(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT make, lens, focal_mm, focal35_mm, aperture, iso, exposure_s, width, height, rating, label FROM photo_tech WHERE photo_id = $id;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return TechnicalInfo.Empty;
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        double? D(int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
        int? I(int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
        return new TechnicalInfo(S(0), S(1), D(2), D(3), D(4), I(5), D(6), I(7), I(8), I(9), S(10));
    }

    /// <summary>Photos qui remplissent ces critères techniques (toutes si le filtre est vide).</summary>
    public IReadOnlySet<long> IdsMatching(TechnicalFilter filter)
    {
        var parameters = new List<(string Name, object Value)>();
        var condition = filter.ToSql(parameters);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM photos" + (condition is null ? string.Empty : " WHERE " + condition) + ";";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        using var r = cmd.ExecuteReader();
        var ids = new HashSet<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Appareils de la base (« FUJIFILM X-T5 »), du plus fréquent au plus rare, pour la saisie assistée.</summary>
    public IReadOnlyList<string> GetCameraChoices() => Strings("""
        SELECT trim(coalesce(t.make, '') || ' ' || coalesce(p.camera_model, '')) AS name, count(*) AS n
        FROM photos p LEFT JOIN photo_tech t ON t.photo_id = p.id
        WHERE p.camera_model IS NOT NULL AND p.camera_model <> ''
        GROUP BY name ORDER BY n DESC, name LIMIT 200;
        """);

    /// <summary>Objectifs de la base, du plus fréquent au plus rare.</summary>
    public IReadOnlyList<string> GetLensChoices() => Strings("""
        SELECT lens, count(*) AS n FROM photo_tech WHERE lens IS NOT NULL AND lens <> '' GROUP BY lens ORDER BY n DESC, lens LIMIT 200;
        """);

    /// <summary>Étiquettes de couleur présentes dans la base (« Rouge », « Red »…).</summary>
    public IReadOnlyList<string> GetLabelChoices() => Strings("""
        SELECT label, count(*) AS n FROM photo_tech WHERE label IS NOT NULL AND label <> '' GROUP BY label ORDER BY n DESC, label LIMIT 50;
        """);

    private List<string> Strings(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read())
        {
            if (!r.IsDBNull(0) && r.GetString(0).Trim() is { Length: > 0 } s) list.Add(s);
        }
        return list;
    }

    internal static string Iso(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);
}
