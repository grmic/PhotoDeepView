using System.Globalization;
using PhotoDeepView.Core.Publishing;

namespace PhotoDeepView.Core.Storage;

/// <summary>Textes de publication validés (légende, réseaux, texte alternatif), par langue.</summary>
public sealed partial class PhotoDatabase
{
    public IReadOnlyList<PublishText> GetPublishTexts(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT kind, language, text, model, updated_utc FROM publish_texts WHERE photo_id = $p ORDER BY language, kind;";
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<PublishText>();
        while (r.Read())
        {
            list.Add(new PublishText(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>Enregistre un texte (ou l'efface s'il est vide).</summary>
    public void SavePublishText(long photoId, string kind, string language, string text, string? model)
    {
        if (!PublishKinds.All.Contains(kind)) throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        language = string.IsNullOrWhiteSpace(language) ? "fr" : language.Trim().ToLowerInvariant();
        text = text.Trim();
        if (text.Length == 0)
        {
            Execute("DELETE FROM publish_texts WHERE photo_id = $p AND kind = $k AND language = $l;", null,
                ("$p", photoId), ("$k", kind), ("$l", language));
            return;
        }
        Execute("""
            INSERT INTO publish_texts (photo_id, kind, language, text, model, updated_utc) VALUES ($p, $k, $l, $t, $m, $u)
            ON CONFLICT (photo_id, kind, language) DO UPDATE SET text = excluded.text, model = excluded.model, updated_utc = excluded.updated_utc;
            """, null, ("$p", photoId), ("$k", kind), ("$l", language), ("$t", text), ("$m", (object?)model ?? DBNull.Value),
            ("$u", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
    }

    /// <summary>Nombre de photos qui ont au moins un texte de publication.</summary>
    public int CountPhotosWithPublishTexts() =>
        Convert.ToInt32(Scalar("SELECT count(DISTINCT photo_id) FROM publish_texts;"), CultureInfo.InvariantCulture);
}
