namespace PhotoDeepView.Core.Background;

/// <summary>Ce que fait un pipeline d'indexation : la photo qu'il commence ou qu'il vient de finir, sur quel serveur.</summary>
/// <param name="Server">Serveur d'IA (hôte:port), ou « local » sans IA.</param>
/// <param name="Path">Photo concernée.</param>
/// <param name="Finished">Faux au début du traitement de la photo, vrai à la fin (réussie ou en erreur).</param>
/// <param name="Counted">
/// La photo compte dans la vitesse : décrite ou analysée par le modèle (avec IA), ou indexée (sans IA). Faux pour une
/// photo déjà décrite et inchangée, simplement sautée.
/// </param>
public sealed record WorkerActivity(string Server, string Path, bool Finished, bool Counted = false);

/// <summary>Vitesse d'un serveur, ou de l'ensemble.</summary>
/// <param name="Done">Photos comptées.</param>
/// <param name="Recent">Images par minute sur la fenêtre glissante (null : pas encore assez de mesures).</param>
/// <param name="Overall">Images par minute depuis la première photo comptée, pauses exclues (null : aucune photo).</param>
public sealed record Throughput(int Done, double? Recent, double? Overall);

/// <summary>
/// Vitesse de l'indexation en images par minute (2.2) : moyenne glissante sur les dernières minutes, au total et par
/// serveur, et moyenne depuis le début. Le temps passé en pause ne compte pas. Seules les photos réellement traitées
/// sont passées à <see cref="Finished"/>, et le temps part du début de la première d'entre elles : les photos déjà
/// décrites, sautées en une fraction de seconde, ne comptent ni en nombre ni en temps.
/// </summary>
public sealed class ThroughputMeter
{
    /// <summary>Durée de la moyenne glissante.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _now;
    private readonly DateTimeOffset _start;
    private readonly List<(DateTimeOffset At, string Server)> _done = [];
    private readonly Dictionary<string, DateTimeOffset> _firstStart = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _totals = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(DateTimeOffset From, DateTimeOffset To)> _pauses = [];
    private DateTimeOffset? _pausedSince;

    public ThroughputMeter(Func<DateTimeOffset>? now = null)
    {
        _now = now ?? (() => DateTimeOffset.Now);
        _start = _now();
    }

    /// <summary>Un serveur a fini une photo commencée à <paramref name="startedAt"/> (début de la mesure si inconnu).</summary>
    public void Finished(string server, DateTimeOffset? startedAt = null)
    {
        lock (_lock)
        {
            var now = _now();
            var start = startedAt ?? _start;
            if (!_firstStart.TryGetValue(server, out var first) || start < first) _firstStart[server] = start;
            _done.Add((now, server));
            _totals[server] = _totals.GetValueOrDefault(server) + 1;
            // On garde seulement la fenêtre glissante (avec une marge).
            var limit = now - Window - TimeSpan.FromHours(1);
            if (_done.Count > 10_000 && _done[0].At < limit) _done.RemoveAll(d => d.At < limit);
        }
    }

    public void Pause()
    {
        lock (_lock) _pausedSince ??= _now();
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (_pausedSince is { } since) _pauses.Add((since, _now()));
            _pausedSince = null;
        }
    }

    public IReadOnlyList<string> Servers
    {
        get
        {
            lock (_lock) return _firstStart.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>Vitesse d'un serveur (<paramref name="server"/>), ou de l'ensemble (null).</summary>
    public Throughput Measure(string? server = null)
    {
        lock (_lock)
        {
            var now = _pausedSince ?? _now();
            var done = server is null ? _totals.Values.Sum() : _totals.GetValueOrDefault(server);
            if (done == 0) return new Throughput(0, null, null);
            var origin = server is null ? _firstStart.Values.Min() : _firstStart[server];
            var active = now - origin - PausedBetween(origin, now);
            double? overall = active > TimeSpan.FromSeconds(1) ? done / active.TotalMinutes : null;

            // Moyenne glissante : images finies dans la fenêtre, sur la durée active réellement couverte (au plus la fenêtre).
            var windowStart = now - Window;
            var from = origin > windowStart ? origin : windowStart;
            var span = now - from - PausedBetween(from, now);
            var inWindow = _done.Count(d => d.At > windowStart && d.At <= now
                && (server is null || string.Equals(d.Server, server, StringComparison.OrdinalIgnoreCase)));
            double? recent = inWindow >= 2 && span > TimeSpan.FromSeconds(5) ? inWindow / span.TotalMinutes : overall;
            return new Throughput(done, recent, overall);
        }
    }

    /// <summary>Temps passé en pause entre deux instants.</summary>
    private TimeSpan PausedBetween(DateTimeOffset from, DateTimeOffset to)
    {
        var total = TimeSpan.Zero;
        foreach (var (a, b) in _pauses)
        {
            var start = a > from ? a : from;
            var end = b < to ? b : to;
            if (end > start) total += end - start;
        }
        return total;
    }

    /// <summary>« 12,5 images/min », ou « — » si la vitesse n'est pas encore connue.</summary>
    public static string Format(double? perMinute, IFormatProvider culture) =>
        perMinute is { } v ? (v >= 10 ? v.ToString("0", culture) : v.ToString("0.0", culture)) : "—";
}
