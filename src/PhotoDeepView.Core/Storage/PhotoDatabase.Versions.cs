using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Background;

namespace PhotoDeepView.Core.Storage;

/// <summary>Bilan du retour à la version précédente.</summary>
public sealed record RestoreResult(int Descriptions, int Elements, int Unchanged);

/// <summary>2.13 : état des analyses de l'IA, anciennes versions gardées et retour en arrière.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Description et contenu détaillé de chaque photo : présents ou non, modèle, correction à la main. Garde l'ordre demandé.</summary>
    public IReadOnlyList<AnalysisState> GetAnalysisStates(IReadOnlyList<long> ids)
    {
        var wanted = ids.ToHashSet();
        var found = new Dictionary<long, AnalysisState>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, coalesce(description, '') <> '', description_model, user_edited,
                   (elements_utc IS NOT NULL OR elements_edited = 1), elements_model, elements_edited
            FROM photos;
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetInt64(0);
            if (!wanted.Contains(id)) continue;
            found[id] = new AnalysisState(id, r.GetInt64(1) != 0, r.IsDBNull(2) ? null : r.GetString(2), r.GetInt64(3) != 0,
                r.GetInt64(4) != 0, r.IsDBNull(5) ? null : r.GetString(5), r.GetInt64(6) != 0);
        }
        return ids.Distinct().Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    /// <summary>
    /// Remet la version d'avant la dernière analyse de chaque photo : la description, le contenu détaillé, ou les deux
    /// s'ils ont été refaits ensemble. La version en place prend sa place dans l'historique : rien n'est perdu, et
    /// recommencer la remet.
    /// </summary>
    public RestoreResult RestorePreviousVersions(IEnumerable<long> photoIds)
    {
        var now = Iso(DateTimeOffset.UtcNow);
        int descriptions = 0, elements = 0, unchanged = 0;
        using var tx = _connection.BeginTransaction();
        foreach (var id in photoIds.Distinct())
        {
            var description = LastVersion("description_history", id, tx);
            var inventory = LastVersion("elements_history", id, tx);
            if (description is null && inventory is null)
            {
                unchanged++;
                continue;
            }
            // Seulement la dernière analyse : une description refaite hier ne revient pas avec l'inventaire refait aujourd'hui.
            var order = string.CompareOrdinal(description?.Batch ?? string.Empty, inventory?.Batch ?? string.Empty);
            if (description is { } d && order >= 0)
            {
                KeepDescription(id, now, now, tx);
                Execute("""
                    UPDATE photos SET description = h.description, description_language = h.language, description_model = h.model,
                        description_prompt = h.prompt, described_utc = h.described_utc, updated_utc = $now
                    FROM description_history h WHERE h.id = $entry AND photos.id = h.photo_id;
                    """, tx, ("$entry", d.Entry), ("$now", now));
                Execute("DELETE FROM description_history WHERE id = $entry;", tx, ("$entry", d.Entry));
                TrimVersions("description_history", id, tx);
                descriptions++;
            }
            if (inventory is { } e && order <= 0)
            {
                KeepElements(id, now, now, tx);
                Execute("""
                    UPDATE photos SET elements = h.elements, elements_model = h.model, elements_prompt = h.prompt,
                        elements_utc = h.elements_utc, elements_edited = h.edited, elements_updated = $now, elements_error = NULL
                    FROM elements_history h WHERE h.id = $entry AND photos.id = h.photo_id;
                    """, tx, ("$entry", e.Entry), ("$now", now));
                Execute("DELETE FROM elements_history WHERE id = $entry;", tx, ("$entry", e.Entry));
                TrimVersions("elements_history", id, tx);
                elements++;
            }
        }
        tx.Commit();
        return new RestoreResult(descriptions, elements, unchanged);
    }

    private (long Entry, string Batch)? LastVersion(string table, long photoId, SqliteTransaction tx)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"SELECT id, batch FROM {table} WHERE photo_id = $id ORDER BY id DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetString(1)) : null;
    }

    /// <summary>Copie la description en place dans l'historique.</summary>
    private void KeepDescription(long photoId, string now, string batch, SqliteTransaction tx) =>
        Execute("""
            INSERT INTO description_history(photo_id, description, language, model, prompt, described_utc, replaced_utc, batch)
            SELECT id, description, description_language, description_model, description_prompt, described_utc, $now, $batch
            FROM photos WHERE id = $id AND coalesce(description, '') <> '';
            """, tx, ("$id", photoId), ("$now", now), ("$batch", batch));

    /// <summary>Copie l'inventaire en place dans l'historique.</summary>
    private void KeepElements(long photoId, string now, string batch, SqliteTransaction tx) =>
        Execute("""
            INSERT INTO elements_history(photo_id, elements, model, prompt, elements_utc, edited, replaced_utc, batch)
            SELECT id, elements, elements_model, elements_prompt, elements_utc, elements_edited, $now, $batch
            FROM photos WHERE id = $id AND (elements_utc IS NOT NULL OR elements_edited = 1);
            """, tx, ("$id", photoId), ("$now", now), ("$batch", batch));

    private void TrimVersions(string table, long photoId, SqliteTransaction tx) =>
        Execute($"""
            DELETE FROM {table} WHERE photo_id = $id AND id NOT IN (
                SELECT id FROM {table} WHERE photo_id = $id ORDER BY id DESC LIMIT $keep);
            """, tx, ("$id", photoId), ("$keep", DescriptionHistoryPerPhoto));
}
