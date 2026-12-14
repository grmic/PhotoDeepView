using System.Globalization;
using PhotoDeepView.Core.Translation;

namespace PhotoDeepView.Core.Storage;

/// <summary>Traductions des descriptions, une par langue (v1.9). La description d'origine n'est jamais modifiée.</summary>
public sealed partial class PhotoDatabase
{
    public IReadOnlyList<DescriptionTranslation> GetTranslations(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT language, text, source_hash, model, user_edited, updated_utc FROM description_translations WHERE photo_id = $p ORDER BY language;";
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<DescriptionTranslation>();
        while (r.Read())
        {
            list.Add(new DescriptionTranslation(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.GetInt64(4) != 0, DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Enregistre une traduction (vide = supprimée). <paramref name="userEdited"/> : corrigée à la main, jamais retraduite sans demande.</summary>
    public void SaveTranslation(long photoId, string language, string text, string sourceHash, string? model, bool userEdited)
    {
        language = language.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(text))
        {
            Execute("DELETE FROM description_translations WHERE photo_id = $p AND language = $l;", null, ("$p", photoId), ("$l", language));
            return;
        }
        Execute("""
            INSERT INTO description_translations (photo_id, language, text, source_hash, model, user_edited, updated_utc)
            VALUES ($p, $l, $t, $h, $m, $u, $d)
            ON CONFLICT (photo_id, language) DO UPDATE SET text = excluded.text, source_hash = excluded.source_hash,
                model = excluded.model, user_edited = excluded.user_edited, updated_utc = excluded.updated_utc;
            """, null, ("$p", photoId), ("$l", language), ("$t", text.Trim()), ("$h", sourceHash), ("$m", (object?)model ?? DBNull.Value),
            ("$u", userEdited ? 1 : 0), ("$d", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Photos à traduire dans cette langue : décrites, dans une autre langue, sans traduction ou avec une traduction
    /// faite sur une ancienne description. Les traductions corrigées à la main ne sont proposées que si
    /// <paramref name="includeEdited"/> est vrai.
    /// </summary>
    public IReadOnlyList<long> PhotosToTranslate(string language, IEnumerable<long>? among = null, bool includeEdited = false)
    {
        var wanted = among?.ToHashSet();
        var existing = new Dictionary<long, (string Hash, bool Edited)>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT photo_id, source_hash, user_edited FROM description_translations WHERE language = $l;";
            cmd.Parameters.AddWithValue("$l", language.ToLowerInvariant());
            using var r = cmd.ExecuteReader();
            while (r.Read()) existing[r.GetInt64(0)] = (r.GetString(1), r.GetInt64(2) != 0);
        }
        var ids = new List<long>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, description FROM photos WHERE description IS NOT NULL AND trim(description) <> '' ORDER BY id;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                if (wanted is not null && !wanted.Contains(id)) continue;
                if (existing.TryGetValue(id, out var t) && (t.Hash == DescriptionTranslator.Hash(r.GetString(1)) || (t.Edited && !includeEdited))) continue;
                ids.Add(id);
            }
        }
        return ids;
    }

    public int CountTranslations(string language) =>
        Convert.ToInt32(Scalar2("SELECT count(*) FROM description_translations WHERE language = $l;", ("$l", language.ToLowerInvariant())), CultureInfo.InvariantCulture);
}
