namespace PhotoDeepView.Core.Background;

/// <summary>Ce que fait un pipeline d'indexation : la photo qu'il commence ou qu'il vient de finir, sur quel serveur.</summary>
/// <param name="Server">Serveur d'IA (hôte:port), ou « local » sans IA.</param>
/// <param name="Path">Photo concernée.</param>
/// <param name="Finished">Faux au début du traitement de la photo, vrai à la fin (réussie ou en erreur).</param>
public sealed record WorkerActivity(string Server, string Path, bool Finished);

/// <summary>Vitesse d'un serveur, ou de l'ensemble.</summary>
/// <param name="Recent">Images par minute sur la fenêtre glissante (null : pas encore assez de mesures).</param>
/// <param name="Overall">Images par minute depuis le début, pauses exclues (null : moins d'une image).</param>
public sealed record Throughput(int Done, double? Recent, double? Overall);

/// <summary>
/// Vitesse de l'indexation en images par minute (2.2) : moyenne glissante sur les dernières minutes, au total et par
/// serveur, et moyenne depuis le début. Le temps passé en pause ne compte pas.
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
    private TimeSpan _paused;
    private DateTimeOffset? _pausedSince;

    public ThroughputMeter(Func<DateTimeOffset>? now = null)
    {
        _now = now ?? (() => DateTimeOffset.Now);
        _start = _now();
    }

    /// <summary>Un serveur commence une photo (sert de point de départ à sa propre vitesse).</summary>
    public void Started(string server)
    {
        lock (_lock) _firstStart.TryAdd(server, _now());
    }

    /// <summary>Un serveur a fini une photo.</summary>
    public void Finished(string server)
    {
        lock (_lock)
        {
            var now = _now();
            _firstStart.TryAdd(server, _start);
            _done.Add((now, server));
            _totals[server] = _totals.GetValueOrDefault(server) + 1;
            // On garde seulement la fenêtre glissante (plus une marge pour la pause).
            var limit = now - Window - _paused - TimeSpan.FromHours(1);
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
            if (_pausedSince is { } since) _paused += _now() - since;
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
            var origin = server is null ? _start : _firstStart.GetValueOrDefault(server, _start);
            var done = server is null ? _totals.Values.Sum() : _totals.GetValueOrDefault(server);
            var active = now - origin - PausedSince(origin);
            double? overall = done > 0 && active > TimeSpan.FromSeconds(1) ? done / active.TotalMinutes : null;

            // Moyenne glissante : images finies dans la fenêtre, sur la durée réellement couverte (au plus la fenêtre).
            var windowStart = now - Window;
            var span = now - (origin > windowStart ? origin : windowStart);
            var inWindow = _done.Count(d => d.At > windowStart && d.At <= now && (server is null || string.Equals(d.Server, server, StringComparison.OrdinalIgnoreCase)));
            double? recent = inWindow >= 2 && span > TimeSpan.FromSeconds(5) ? inWindow / span.TotalMinutes : overall;
            return new Throughput(done, recent, overall);
        }
    }

    /// <summary>Temps de pause depuis <paramref name="origin"/> (approché : toutes les pauses comptent si le serveur a commencé tôt).</summary>
    private TimeSpan PausedSince(DateTimeOffset origin) => origin <= _start ? _paused : TimeSpan.Zero;

    /// <summary>« 12,5 images/min », ou « — » si la vitesse n'est pas encore connue.</summary>
    public static string Format(double? perMinute, IFormatProvider culture) =>
        perMinute is { } v ? (v >= 10 ? v.ToString("0", culture) : v.ToString("0.0", culture)) : "—";
}
