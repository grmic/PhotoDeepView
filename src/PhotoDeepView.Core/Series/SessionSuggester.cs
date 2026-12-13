using System.Globalization;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Series;

/// <summary>Ce qu'il faut savoir d'une photo pour la ranger dans une séance.</summary>
public sealed record SessionPhoto(long Id, string Path, DateTimeOffset TakenAt, string? Camera, double? Latitude, double? Longitude,
    IReadOnlyList<string> People);

/// <summary>Règles de découpage des séances.</summary>
public sealed record SessionRules
{
    /// <summary>Un écart plus long entre deux photos commence une autre séance.</summary>
    public TimeSpan MaxGap { get; init; } = TimeSpan.FromHours(2);

    /// <summary>Deux photos géolocalisées plus éloignées que cela ne sont pas de la même séance.</summary>
    public double MaxDistanceKm { get; init; } = 3;

    /// <summary>Une séance plus petite n'est pas proposée.</summary>
    public int MinPhotos { get; init; } = 4;

    /// <summary>Nombre maximal de propositions (les plus récentes).</summary>
    public int MaxProposals { get; init; } = 300;
}

/// <summary>Une séance proposée : l'utilisateur choisit d'en faire une série, ou l'ignore.</summary>
public sealed record SessionProposal(string Name, DateTimeOffset Start, DateTimeOffset End, IReadOnlyList<long> PhotoIds,
    string Details, IReadOnlyList<string> People);

/// <summary>
/// Propose des séances (photos d'une même sortie) à partir de la date de prise de vue, du lieu (GPS) et de l'appareil,
/// en local, sans IA. Rien n'est enregistré : ce ne sont que des propositions.
/// </summary>
public static class SessionSuggester
{
    public static IReadOnlyList<SessionProposal> Suggest(IEnumerable<SessionPhoto> photos, IReadOnlySet<long>? alreadyInSeries = null,
        SessionRules? rules = null)
    {
        rules ??= new SessionRules();
        var sorted = photos.Where(p => alreadyInSeries is null || !alreadyInSeries.Contains(p.Id))
            .OrderBy(p => p.TakenAt).ThenBy(p => p.Path, StringComparer.Ordinal).ToList();
        var sessions = new List<List<SessionPhoto>>();
        List<SessionPhoto>? current = null;
        SessionPhoto? lastWithGps = null;
        foreach (var photo in sorted)
        {
            var split = current is null
                || photo.TakenAt - current[^1].TakenAt > rules.MaxGap
                || (photo.Latitude is not null && lastWithGps is not null
                    && DistanceKm(photo, lastWithGps) > rules.MaxDistanceKm);
            if (split)
            {
                current = [];
                sessions.Add(current);
                lastWithGps = null;
            }
            current!.Add(photo);
            if (photo.Latitude is not null && photo.Longitude is not null) lastWithGps = photo;
        }
        return sessions.Where(s => s.Count >= rules.MinPhotos)
            .Select(Describe)
            .OrderByDescending(p => p.Start)
            .Take(rules.MaxProposals)
            .ToList();
    }

    private static SessionProposal Describe(List<SessionPhoto> s)
    {
        var start = s[0].TakenAt;
        var end = s[^1].TakenAt;
        var culture = CultureInfo.GetCultureInfo(L.Language);
        var folder = MostCommon(s.Select(p => Path.GetFileName(Path.GetDirectoryName(p.Path) ?? string.Empty)));
        var people = s.SelectMany(p => p.People).GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).Take(3).ToList();
        var cameras = s.Select(p => p.Camera).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList();

        // Nom proposé : la date, puis le dossier s'il dit quelque chose, ou les personnes.
        var date = start.Date == end.Date
            ? start.ToString("d MMMM yyyy", culture)
            : L.F("{0} au {1}", start.ToString("d MMM", culture), end.ToString("d MMM yyyy", culture));
        var label = IsMeaningfulFolder(folder) ? folder : people.Count > 0 ? string.Join(", ", people) : null;
        var name = label is null ? date : $"{date} · {label}";

        var duration = end - start;
        var span = duration.TotalMinutes < 60
            ? L.F("{0} min", Math.Max(1, (int)Math.Round(duration.TotalMinutes)))
            : L.F("{0} h {1:00}", (int)duration.TotalHours, duration.Minutes);
        var parts = new List<string>
        {
            L.F("{0} photos en {1}", s.Count, span),
            start.ToString("t", culture) + " – " + end.ToString(start.Date == end.Date ? "t" : "g", culture),
        };
        if (s.Count(p => p.Latitude is not null) * 2 >= s.Count) parts.Add(L.T("même lieu (GPS)"));
        if (cameras.Count > 0) parts.Add(string.Join(", ", cameras));
        if (people.Count > 0) parts.Add(L.F("avec {0}", string.Join(", ", people)));
        return new SessionProposal(name, start, end, s.Select(p => p.Id).ToList(), string.Join(" · ", parts), people);
    }

    private static string? MostCommon(IEnumerable<string> values) =>
        values.Where(v => v.Length > 0).GroupBy(v => v).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    /// <summary>Un dossier nommé seulement par une date ou un numéro (« 2025 », « 2025-07-14 », « 100CANON ») n'apporte rien au nom.</summary>
    internal static bool IsMeaningfulFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        var letters = folder.Count(char.IsLetter);
        if (letters < 3) return false;
        var upper = folder.ToUpperInvariant();
        string[] generic = ["DCIM", "CANON", "NIKON", "SONY", "FUJI", "PHOTOS", "PICTURES", "IMAGES", "IMPORT", "EXPORT", "CAMERA", "APPLE", "MISC"];
        return !generic.Any(g => upper.Contains(g, StringComparison.Ordinal) && letters <= g.Length + 1);
    }

    /// <summary>Distance à vol d'oiseau (haversine), en kilomètres.</summary>
    internal static double DistanceKm(SessionPhoto a, SessionPhoto b)
    {
        if (a.Latitude is not { } lat1 || a.Longitude is not { } lon1 || b.Latitude is not { } lat2 || b.Longitude is not { } lon2) return 0;
        const double r = 6371;
        double ToRad(double d) => d * Math.PI / 180;
        var dLat = ToRad(lat2 - lat1);
        var dLon = ToRad(lon2 - lon1);
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(ToRad(lat1)) * Math.Cos(ToRad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }
}
