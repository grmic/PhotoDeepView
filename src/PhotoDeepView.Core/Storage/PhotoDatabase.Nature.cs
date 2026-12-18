using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Nature;

namespace PhotoDeepView.Core.Storage;

/// <summary>2.10 : nature de chaque image (photo, illustration, dessin, capture d'écran, document scanné, image IA).</summary>
public sealed partial class PhotoDatabase
{
    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Ce que la base sait de la nature d'une photo (<see cref="NatureInfo.None"/> si rien).</summary>
    public NatureInfo GetNature(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT nature, confidence, source, reason, meta_nature, meta_confidence, meta_reason,
                   look_nature, look_confidence, look_reason, ai_nature, ai_model, user_edited
            FROM photo_nature WHERE photo_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return NatureInfo.None;
        return new NatureInfo(
            (ImageNature)r.GetInt64(0), r.GetDouble(1), (NatureSource)r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3),
            ReadClue(r, 4, NatureSource.Metadata), ReadClue(r, 7, NatureSource.Analysis),
            r.IsDBNull(10) ? null : (ImageNature)r.GetInt64(10), r.IsDBNull(11) ? null : r.GetString(11), r.GetInt64(12) != 0);
    }

    private static NatureClue? ReadClue(SqliteDataReader r, int first, NatureSource source) =>
        r.IsDBNull(first) ? null
        : new NatureClue((ImageNature)r.GetInt64(first), r.IsDBNull(first + 1) ? 0 : r.GetDouble(first + 1), source,
            r.IsDBNull(first + 2) ? string.Empty : r.GetString(first + 2));

    /// <summary>La nature a déjà été cherchée dans les métadonnées et l'image de cette photo.</summary>
    public bool HasNatureCheck(long photoId) =>
        Scalar2("SELECT 1 FROM photo_nature WHERE photo_id = $id AND checked_utc IS NOT NULL;", ("$id", photoId)) is not null;

    /// <summary>Indices sans IA (métadonnées et analyse locale), puis nouveau classement si la nature n'a pas été choisie à la main.</summary>
    public void SetNatureClues(long photoId, NatureClue? metadata, NatureClue? analysis)
    {
        using var tx = _connection.BeginTransaction();
        EnsureNatureRow(photoId, tx);
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE photo_nature SET meta_nature = $mn, meta_confidence = $mc, meta_reason = $mr,
                    look_nature = $ln, look_confidence = $lc, look_reason = $lr, checked_utc = $now
                WHERE photo_id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", photoId);
            cmd.Parameters.AddWithValue("$mn", metadata is null ? DBNull.Value : (int)metadata.Nature);
            cmd.Parameters.AddWithValue("$mc", metadata is null ? DBNull.Value : metadata.Confidence);
            cmd.Parameters.AddWithValue("$mr", (object?)metadata?.Reason ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ln", analysis is null ? DBNull.Value : (int)analysis.Nature);
            cmd.Parameters.AddWithValue("$lc", analysis is null ? DBNull.Value : analysis.Confidence);
            cmd.Parameters.AddWithValue("$lr", (object?)analysis?.Reason ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.ExecuteNonQuery();
        }
        RecomputeNature(photoId, tx);
        tx.Commit();
    }

    /// <summary>Réponse « NATURE: » du modèle de vision.</summary>
    public void SetAiNature(long photoId, ImageNature nature, string model)
    {
        using var tx = _connection.BeginTransaction();
        EnsureNatureRow(photoId, tx);
        Execute("UPDATE photo_nature SET ai_nature = $n, ai_model = $m WHERE photo_id = $id;", tx,
            ("$id", photoId), ("$n", (int)nature), ("$m", model));
        RecomputeNature(photoId, tx);
        tx.Commit();
    }

    /// <summary>Nature choisie à la main : jamais remplacée par un indice. Null rend la main au classement automatique.</summary>
    public void SetNatureByUser(long photoId, ImageNature? nature)
    {
        using var tx = _connection.BeginTransaction();
        EnsureNatureRow(photoId, tx);
        if (nature is { } chosen)
        {
            Execute("""
                UPDATE photo_nature SET nature = $n, confidence = 1, source = $s, reason = NULL, user_edited = 1, updated_utc = $now
                WHERE photo_id = $id;
                """, tx, ("$id", photoId), ("$n", (int)chosen), ("$s", (int)NatureSource.User), ("$now", Now()));
        }
        else
        {
            Execute("UPDATE photo_nature SET user_edited = 0 WHERE photo_id = $id;", tx, ("$id", photoId));
            RecomputeNature(photoId, tx);
        }
        tx.Commit();
    }

    private void EnsureNatureRow(long photoId, SqliteTransaction tx) =>
        Execute("INSERT OR IGNORE INTO photo_nature (photo_id, updated_utc) SELECT id, $now FROM photos WHERE id = $id;", tx,
            ("$id", photoId), ("$now", Now()));

    /// <summary>Classement retenu d'après les indices enregistrés (sauf choix fait à la main).</summary>
    private void RecomputeNature(long photoId, SqliteTransaction tx)
    {
        var info = GetNatureIn(photoId, tx);
        if (info is null || info.UserEdited) return;
        NatureClue? ai = info.AiNature is { } n && n != ImageNature.Unknown
            ? new NatureClue(n, Natures.AiConfidence, NatureSource.Ai, "ai:" + (info.AiModel ?? "?"))
            : null;
        var best = Natures.Combine(info.Metadata, ai, info.Analysis);
        Execute("""
            UPDATE photo_nature SET nature = $n, confidence = $c, source = $s, reason = $r, updated_utc = $now
            WHERE photo_id = $id AND user_edited = 0;
            """, tx,
            ("$id", photoId), ("$n", (int)(best?.Nature ?? ImageNature.Unknown)), ("$c", best?.Confidence ?? 0),
            ("$s", (int)(best?.Source ?? NatureSource.None)), ("$r", (object?)best?.Reason ?? DBNull.Value), ("$now", Now()));
    }

    private NatureInfo? GetNatureIn(long photoId, SqliteTransaction tx)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT nature, confidence, source, reason, meta_nature, meta_confidence, meta_reason,
                   look_nature, look_confidence, look_reason, ai_nature, ai_model, user_edited
            FROM photo_nature WHERE photo_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return new NatureInfo(
            (ImageNature)r.GetInt64(0), r.GetDouble(1), (NatureSource)r.GetInt64(2), r.IsDBNull(3) ? null : r.GetString(3),
            ReadClue(r, 4, NatureSource.Metadata), ReadClue(r, 7, NatureSource.Analysis),
            r.IsDBNull(10) ? null : (ImageNature)r.GetInt64(10), r.IsDBNull(11) ? null : r.GetString(11), r.GetInt64(12) != 0);
    }

    /// <summary>Nombre de photos par nature (statistiques).</summary>
    public IReadOnlyDictionary<ImageNature, int> CountByNature()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT coalesce(n.nature, 0), count(*) FROM photos p LEFT JOIN photo_nature n ON n.photo_id = p.id GROUP BY 1;";
        using var r = cmd.ExecuteReader();
        var counts = new Dictionary<ImageNature, int>();
        while (r.Read()) counts[(ImageNature)r.GetInt64(0)] = r.GetInt32(1);
        return counts;
    }
}
