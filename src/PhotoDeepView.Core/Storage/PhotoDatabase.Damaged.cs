using System.Globalization;

namespace PhotoDeepView.Core.Storage;

/// <summary>Un fichier vide ou abîmé, noté pour ne plus le relire tant qu'il ne change pas (2.10.8).</summary>
public sealed record DamagedFile(string Path, long SizeBytes, DateTimeOffset ModifiedUtc, string Reason);

/// <summary>2.10.8 : fichiers vides ou abîmés.</summary>
public sealed partial class PhotoDatabase
{
    public void MarkDamaged(string path, long sizeBytes, DateTimeOffset modifiedUtc, string reason) =>
        Execute("""
            INSERT INTO damaged_files(path, size_bytes, modified_utc, reason, checked_utc) VALUES ($p, $s, $m, $r, $now)
            ON CONFLICT(path) DO UPDATE SET size_bytes = excluded.size_bytes, modified_utc = excluded.modified_utc,
                reason = excluded.reason, checked_utc = excluded.checked_utc;
            """, null, ("$p", path), ("$s", sizeBytes), ("$m", modifiedUtc.ToString("O", CultureInfo.InvariantCulture)),
            ("$r", reason), ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));

    /// <summary>Le fichier redevenu lisible (ou remplacé) n'est plus noté comme abîmé.</summary>
    public void ClearDamaged(string path) => Execute("DELETE FROM damaged_files WHERE path = $p;", null, ("$p", path));

    public IReadOnlyList<DamagedFile> GetDamagedFiles()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT path, size_bytes, modified_utc, reason FROM damaged_files ORDER BY path;";
        using var r = cmd.ExecuteReader();
        var list = new List<DamagedFile>();
        while (r.Read())
        {
            list.Add(new DamagedFile(r.GetString(0), r.GetInt64(1),
                DateTimeOffset.Parse(r.GetString(2), CultureInfo.InvariantCulture), r.GetString(3)));
        }
        return list;
    }
}
