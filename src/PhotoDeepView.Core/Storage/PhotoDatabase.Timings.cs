using System.Globalization;

namespace PhotoDeepView.Core.Storage;

/// <summary>Durée d'une réponse du modèle (2.2).</summary>
public sealed record ModelTiming(string Server, string Model, string Task, double Seconds, bool Ok, DateTimeOffset AtUtc);

/// <summary>Statistiques d'un modèle sur un serveur, pour une sorte de tâche.</summary>
/// <param name="Count">Réponses réussies.</param>
/// <param name="Failures">Demandes échouées.</param>
/// <param name="Average">Durée moyenne d'une réponse réussie (secondes).</param>
/// <param name="Median">Durée médiane (secondes).</param>
/// <param name="Fastest">Réponse la plus rapide.</param>
/// <param name="Slowest">Réponse la plus lente.</param>
/// <param name="Last">Dernière mesure.</param>
public sealed record ModelStats(string Server, string Model, string Task, int Count, int Failures, double Average, double Median,
    double Fastest, double Slowest, DateTimeOffset Last)
{
    /// <summary>Images par minute avec un seul serveur traitant une image à la fois.</summary>
    public double PerMinute => Average > 0 ? 60 / Average : 0;
}

public sealed partial class PhotoDatabase
{
    /// <summary>Tâches mesurées.</summary>
    public const string TimingDescription = "description";
    public const string TimingElements = "elements";
    public const string TimingBenchmark = "benchmark";

    public void AddModelTiming(string server, string model, string task, double seconds, bool ok, DateTimeOffset? atUtc = null) =>
        Execute("INSERT INTO model_timings (server, model, task, seconds, ok, at_utc) VALUES ($s, $m, $t, $d, $o, $a);", null,
            ("$s", server), ("$m", string.IsNullOrWhiteSpace(model) ? "?" : model), ("$t", task), ("$d", Math.Max(0, seconds)), ("$o", ok ? 1 : 0),
            ("$a", (atUtc ?? DateTimeOffset.UtcNow).ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));

    /// <summary>Statistiques par serveur, modèle et tâche, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<ModelStats> GetModelStats(DateTimeOffset? sinceUtc = null)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT server, model, task, seconds, ok, at_utc FROM model_timings WHERE $since IS NULL OR at_utc >= $since;";
        cmd.Parameters.AddWithValue("$since", (object?)sinceUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture) ?? DBNull.Value);
        var rows = new List<ModelTiming>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                rows.Add(new ModelTiming(r.GetString(0), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetInt64(4) != 0,
                    DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
            }
        }
        return rows.GroupBy(t => (t.Server, t.Model, t.Task))
            .Select(g =>
            {
                var ok = g.Where(t => t.Ok).Select(t => t.Seconds).Order().ToList();
                var median = ok.Count == 0 ? 0 : ok.Count % 2 == 1 ? ok[ok.Count / 2] : (ok[ok.Count / 2 - 1] + ok[ok.Count / 2]) / 2;
                return new ModelStats(g.Key.Server, g.Key.Model, g.Key.Task, ok.Count, g.Count(t => !t.Ok),
                    ok.Count == 0 ? 0 : ok.Average(), median, ok.Count == 0 ? 0 : ok[0], ok.Count == 0 ? 0 : ok[^1], g.Max(t => t.AtUtc));
            })
            .OrderByDescending(s => s.Last)
            .ToList();
    }

    /// <summary>Chemins de photos tirées au hasard (échantillon du test de vitesse).</summary>
    public IReadOnlyList<string> GetRandomPhotoPaths(int count)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT path FROM photos ORDER BY random() LIMIT $n;";
        cmd.Parameters.AddWithValue("$n", Math.Max(0, count));
        var paths = new List<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) paths.Add(r.GetString(0));
        return paths;
    }

    /// <summary>Efface les mesures (bouton « Effacer les mesures »).</summary>
    public int ClearModelTimings()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "DELETE FROM model_timings;";
        return cmd.ExecuteNonQuery();
    }
}
