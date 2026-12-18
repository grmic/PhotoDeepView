using System.Globalization;
using Microsoft.Data.Sqlite;

namespace PhotoDeepView.Core.Storage;

/// <summary>
/// Nouvelle description proposée par un autre modèle (2.8), à comparer avec la description en place. Rien n'est
/// changé dans la fiche tant que l'utilisateur ne l'accepte pas.
/// </summary>
public sealed record DescriptionProposal(
    long PhotoId,
    string Path,
    string Description,
    string Language,
    string Model,
    DateTimeOffset CreatedUtc,
    string? OldDescription,
    string? OldModel,
    DateTimeOffset? OldDescribedUtc,
    bool UserEdited,
    bool Outdated)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Ancienne description gardée quand une proposition est acceptée, pour pouvoir revenir en arrière.</summary>
public sealed record DescriptionHistoryEntry(long Id, long PhotoId, string? Description, string? Model, DateTimeOffset ReplacedUtc, string Batch);

/// <summary>Bilan de l'acceptation de propositions.</summary>
public sealed record ProposalAcceptResult(int Accepted, int SkippedUserEdited, int Outdated, string Batch);

/// <summary>2.8 : propositions de description d'un autre modèle, comparaison et historique.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Anciennes descriptions gardées au plus par photo.</summary>
    public const int DescriptionHistoryPerPhoto = 5;

    /// <summary>
    /// Enregistre la proposition d'un modèle pour une photo, avec l'état de la description en place à ce moment
    /// (pour savoir, à l'acceptation, si elle a changé entre-temps). Une proposition précédente est remplacée.
    /// </summary>
    public bool SaveProposal(long photoId, string description, string language, string model, string prompt)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO description_proposals(photo_id, description, language, model, prompt, created_utc,
                                              old_description, old_model, old_described_utc)
            SELECT id, $desc, $lang, $model, $prompt, $now, description, description_model, described_utc
            FROM photos WHERE id = $id
            ON CONFLICT(photo_id) DO UPDATE SET
                description = excluded.description, language = excluded.language, model = excluded.model,
                prompt = excluded.prompt, created_utc = excluded.created_utc, old_description = excluded.old_description,
                old_model = excluded.old_model, old_described_utc = excluded.old_described_utc;
            """;
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$lang", language);
        cmd.Parameters.AddWithValue("$model", model);
        cmd.Parameters.AddWithValue("$prompt", prompt);
        cmd.Parameters.AddWithValue("$now", Iso(DateTimeOffset.UtcNow));
        return cmd.ExecuteNonQuery() == 1;
    }

    public IReadOnlyList<DescriptionProposal> GetProposals()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT p.photo_id, ph.path, p.description, coalesce(p.language, ''), p.model, p.created_utc,
                   p.old_description, p.old_model, p.old_described_utc, ph.user_edited,
                   (coalesce(ph.description, '') <> coalesce(p.old_description, '')) AS outdated
            FROM description_proposals p JOIN photos ph ON ph.id = p.photo_id
            ORDER BY ph.path;
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<DescriptionProposal>();
        while (r.Read())
        {
            list.Add(new DescriptionProposal(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4),
                ParseUtc(r.GetString(5)), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7),
                r.IsDBNull(8) ? null : ParseUtc(r.GetString(8)), r.GetInt64(9) != 0, r.GetInt64(10) != 0));
        }
        return list;
    }

    public int CountProposals() => Convert.ToInt32(Scalar("SELECT count(*) FROM description_proposals;"), CultureInfo.InvariantCulture);

    /// <summary>Garde les descriptions en place : les propositions sont oubliées.</summary>
    public int RejectProposals(IEnumerable<long> photoIds)
    {
        var n = 0;
        using var tx = _connection.BeginTransaction();
        foreach (var id in photoIds.Distinct())
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM description_proposals WHERE photo_id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            n += cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return n;
    }

    /// <summary>
    /// Remplace les descriptions par les propositions. Une fiche corrigée à la main n'est remplacée que si
    /// <paramref name="allowUserEdited"/> est vrai (choix explicite de l'utilisateur) ; une description qui a changé
    /// depuis la proposition n'est jamais remplacée. L'ancienne description est gardée dans l'historique.
    /// </summary>
    public ProposalAcceptResult AcceptProposals(IEnumerable<long> photoIds, bool allowUserEdited)
    {
        var batch = Iso(DateTimeOffset.UtcNow);
        int accepted = 0, edited = 0, outdated = 0;
        using var tx = _connection.BeginTransaction();
        foreach (var id in photoIds.Distinct())
        {
            using (var check = _connection.CreateCommand())
            {
                check.Transaction = tx;
                check.CommandText = """
                    SELECT ph.user_edited, (coalesce(ph.description, '') <> coalesce(p.old_description, ''))
                    FROM description_proposals p JOIN photos ph ON ph.id = p.photo_id WHERE p.photo_id = $id;
                    """;
                check.Parameters.AddWithValue("$id", id);
                using var r = check.ExecuteReader();
                if (!r.Read()) continue;
                if (r.GetInt64(1) != 0)
                {
                    outdated++;
                    continue;
                }
                if (r.GetInt64(0) != 0 && !allowUserEdited)
                {
                    edited++;
                    continue;
                }
            }
            Execute("""
                INSERT INTO description_history(photo_id, description, language, model, prompt, described_utc, replaced_utc, batch)
                SELECT id, description, description_language, description_model, description_prompt, described_utc, $now, $batch
                FROM photos WHERE id = $id;
                """, tx, ("$id", id), ("$now", batch), ("$batch", batch));
            Execute("""
                DELETE FROM description_history WHERE photo_id = $id AND id NOT IN (
                    SELECT id FROM description_history WHERE photo_id = $id ORDER BY id DESC LIMIT $keep);
                """, tx, ("$id", id), ("$keep", DescriptionHistoryPerPhoto));
            Execute("""
                UPDATE photos SET description = p.description, description_language = p.language, description_model = p.model,
                    description_prompt = p.prompt, described_utc = $now, status = $status, updated_utc = $now
                FROM description_proposals p WHERE p.photo_id = photos.id AND photos.id = $id;
                """, tx, ("$id", id), ("$now", batch), ("$status", (int)Models.PhotoStatus.Described));
            Execute("DELETE FROM description_proposals WHERE photo_id = $id;", tx, ("$id", id));
            accepted++;
        }
        tx.Commit();
        return new ProposalAcceptResult(accepted, edited, outdated, batch);
    }

    /// <summary>Dernier lot de propositions acceptées (pour « Revenir en arrière ») et son nombre de photos.</summary>
    public (string Batch, int Count)? GetLastAcceptedBatch()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT batch, count(*) FROM description_history GROUP BY batch ORDER BY batch DESC LIMIT 1;";
        using var r = cmd.ExecuteReader();
        return r.Read() ? (r.GetString(0), r.GetInt32(1)) : null;
    }

    /// <summary>
    /// Remet les descriptions d'avant ce lot, pour les photos dont la description n'a pas changé depuis.
    /// Les entrées du lot quittent l'historique. Renvoie le nombre de photos remises.
    /// </summary>
    public int RevertBatch(string batch)
    {
        var restored = 0;
        using var tx = _connection.BeginTransaction();
        var entries = new List<long>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id FROM description_history WHERE batch = $b;";
            cmd.Parameters.AddWithValue("$b", batch);
            using var r = cmd.ExecuteReader();
            while (r.Read()) entries.Add(r.GetInt64(0));
        }
        foreach (var entry in entries)
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            // Seulement si la fiche n'a pas été modifiée depuis l'acceptation (même horodatage).
            cmd.CommandText = """
                UPDATE photos SET description = h.description, description_language = h.language, description_model = h.model,
                    description_prompt = h.prompt, described_utc = h.described_utc, updated_utc = $now
                FROM description_history h WHERE h.id = $e AND photos.id = h.photo_id AND photos.updated_utc = h.replaced_utc;
                """;
            cmd.Parameters.AddWithValue("$e", entry);
            cmd.Parameters.AddWithValue("$now", Iso(DateTimeOffset.UtcNow));
            restored += cmd.ExecuteNonQuery();
            Execute("DELETE FROM description_history WHERE id = $e;", tx, ("$e", entry));
        }
        tx.Commit();
        return restored;
    }

    /// <summary>Anciennes descriptions d'une photo, la plus récente d'abord.</summary>
    public IReadOnlyList<DescriptionHistoryEntry> GetDescriptionHistory(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, photo_id, description, model, replaced_utc, batch FROM description_history WHERE photo_id = $id ORDER BY id DESC;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<DescriptionHistoryEntry>();
        while (r.Read())
        {
            list.Add(new DescriptionHistoryEntry(r.GetInt64(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), ParseUtc(r.GetString(4)), r.GetString(5)));
        }
        return list;
    }

    /// <summary>Modèles qui ont rédigé les descriptions en place, avec leur nombre de photos.</summary>
    public IReadOnlyList<(string Model, int Count)> GetDescriptionModels()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT description_model, count(*) FROM photos
            WHERE status = $s AND description_model IS NOT NULL AND description_model <> ''
            GROUP BY description_model ORDER BY count(*) DESC, description_model;
            """;
        cmd.Parameters.AddWithValue("$s", (int)Models.PhotoStatus.Described);
        using var r = cmd.ExecuteReader();
        var list = new List<(string, int)>();
        while (r.Read()) list.Add((r.GetString(0), r.GetInt32(1)));
        return list;
    }

    /// <summary>
    /// Photos décrites par un modèle donné, ou par tout autre modèle que <paramref name="exceptModel"/>.
    /// Les fiches corrigées à la main ne sont incluses que sur demande.
    /// </summary>
    public IReadOnlyList<long> GetDescribedPhotoIds(string? model, string? exceptModel, bool includeUserEdited)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id FROM photos
            WHERE status = $s AND coalesce(description, '') <> ''
              AND ($model IS NULL OR description_model = $model)
              AND ($except IS NULL OR coalesce(description_model, '') <> $except)
              AND ($edited = 1 OR user_edited = 0)
            ORDER BY path;
            """;
        cmd.Parameters.AddWithValue("$s", (int)Models.PhotoStatus.Described);
        cmd.Parameters.AddWithValue("$model", (object?)model ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$except", (object?)exceptModel ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$edited", includeUserEdited ? 1 : 0);
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    private static DateTimeOffset ParseUtc(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
