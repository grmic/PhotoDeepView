using System.Globalization;
using PhotoDeepView.Core.Files;

namespace PhotoDeepView.Core.Storage;

/// <summary>2.6 : état du fichier d'origine de chaque photo (Disponible, Disque hors ligne, Déplacée, Introuvable).</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>
    /// Enregistre le résultat d'une vérification. Une photo retrouvée ailleurs passe à « Déplacée », avec son nouveau
    /// chemin en attente de confirmation ; le chemin enregistré ne change pas.
    /// </summary>
    public void SaveFileStates(FileCheckReport report, IReadOnlyList<MovedFile>? moved = null)
    {
        var now = Iso(DateTimeOffset.UtcNow);
        var movedById = (moved ?? []).GroupBy(m => m.PhotoId).ToDictionary(g => g.Key, g => g.First().NewPath);
        using var tx = _connection.BeginTransaction();
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE photos SET file_state = $s, file_checked_utc = $now, moved_to = $m WHERE id = $id;";
        var pS = cmd.Parameters.Add("$s", Microsoft.Data.Sqlite.SqliteType.Integer);
        var pM = cmd.Parameters.Add("$m", Microsoft.Data.Sqlite.SqliteType.Text);
        var pId = cmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
        cmd.Parameters.AddWithValue("$now", now);
        foreach (var (id, state) in report.States)
        {
            var newPath = state == FileState.Missing && movedById.TryGetValue(id, out var p) ? p : null;
            pS.Value = (int)(newPath is not null ? FileState.Moved : state);
            pM.Value = (object?)newPath ?? DBNull.Value;
            pId.Value = id;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Marque des photos « Déplacée » (fichier retrouvé), sans changer leur chemin.</summary>
    public void MarkMoved(IReadOnlyList<MovedFile> moved)
    {
        using var tx = _connection.BeginTransaction();
        foreach (var m in moved)
        {
            Execute("UPDATE photos SET file_state = $s, moved_to = $m, file_checked_utc = $now WHERE id = $id;", tx,
                ("$s", (int)FileState.Moved), ("$m", m.NewPath), ("$now", Iso(DateTimeOffset.UtcNow)), ("$id", m.PhotoId));
        }
        tx.Commit();
    }

    /// <summary>Nombre de photos dans chaque état, tel qu'enregistré à la dernière vérification.</summary>
    public IReadOnlyDictionary<FileState, int> CountFileStates()
    {
        var counts = FileStates.All.ToDictionary(s => s, _ => 0);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT file_state, count(*) FROM photos GROUP BY file_state;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var state = Enum.IsDefined(typeof(FileState), r.GetInt32(0)) ? (FileState)r.GetInt32(0) : FileState.Online;
            counts[state] += r.GetInt32(1);
        }
        return counts;
    }

    /// <summary>Photos « Déplacée » : ancien chemin et chemin où le fichier a été retrouvé.</summary>
    public IReadOnlyList<MovedFile> GetMovedProposals()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, path, moved_to FROM photos WHERE file_state = $s AND moved_to IS NOT NULL ORDER BY path;";
        cmd.Parameters.AddWithValue("$s", (int)FileState.Moved);
        using var r = cmd.ExecuteReader();
        var list = new List<MovedFile>();
        while (r.Read()) list.Add(new MovedFile(r.GetInt64(0), r.GetString(1), r.GetString(2)));
        return list;
    }

    /// <summary>Date de la dernière vérification des fichiers (null si jamais faite).</summary>
    public DateTimeOffset? LastFileCheck() =>
        Scalar("SELECT max(file_checked_utc) FROM photos;") is string s ? DateTimeOffset.Parse(s, CultureInfo.InvariantCulture) : null;
}
