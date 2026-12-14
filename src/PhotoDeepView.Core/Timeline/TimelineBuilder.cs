using System.Globalization;

namespace PhotoDeepView.Core.Timeline;

/// <summary>Niveau de la frise : années, mois d'une année, jours d'un mois.</summary>
public enum TimelineLevel
{
    Years,
    Months,
    Days,
}

/// <summary>Une barre de la frise : une période et le nombre de photos prises pendant celle-ci.</summary>
public sealed record TimelineBucket(TimelineLevel Level, int Year, int Month, int Day, int Count)
{
    public DateTime Start => new(Year, Level == TimelineLevel.Years ? 1 : Month, Level == TimelineLevel.Days ? Day : 1);

    public DateTime End => Level switch
    {
        TimelineLevel.Years => Start.AddYears(1),
        TimelineLevel.Months => Start.AddMonths(1),
        _ => Start.AddDays(1),
    };

    /// <summary>Libellé court sous la barre (année, mois abrégé ou jour), dans la culture donnée.</summary>
    public string ShortLabel(CultureInfo culture) => Level switch
    {
        TimelineLevel.Years => Year.ToString(CultureInfo.InvariantCulture),
        TimelineLevel.Months => culture.DateTimeFormat.GetAbbreviatedMonthName(Month).TrimEnd('.'),
        _ => Day.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>Libellé complet (« mars 2024 », « 14 juillet 2025 »).</summary>
    public string LongLabel(CultureInfo culture) => Level switch
    {
        TimelineLevel.Years => Year.ToString(CultureInfo.InvariantCulture),
        TimelineLevel.Months => Start.ToString("MMMM yyyy", culture),
        _ => Start.ToString("D", culture),
    };
}

/// <summary>
/// Frise chronologique : nombre de photos par année, par mois d'une année ou par jour d'un mois, d'après la date de
/// prise de vue (heure locale de l'appareil). Les périodes vides entre la première et la dernière photo sont gardées,
/// pour que les trous se voient.
/// </summary>
public static class TimelineBuilder
{
    /// <summary>Date « murale » de la prise de vue : l'heure affichée par l'appareil, sans conversion de fuseau.</summary>
    public static DateTime Local(DateTimeOffset taken) => taken.DateTime;

    public static IReadOnlyList<TimelineBucket> Build(IEnumerable<DateTimeOffset?> dates, TimelineLevel level, int year = 0, int month = 0)
    {
        var all = dates.OfType<DateTimeOffset>().Select(Local).ToList();
        switch (level)
        {
            case TimelineLevel.Years:
            {
                if (all.Count == 0) return [];
                var counts = all.GroupBy(d => d.Year).ToDictionary(g => g.Key, g => g.Count());
                return Enumerable.Range(counts.Keys.Min(), counts.Keys.Max() - counts.Keys.Min() + 1)
                    .Select(y => new TimelineBucket(level, y, 1, 1, counts.GetValueOrDefault(y))).ToList();
            }
            case TimelineLevel.Months:
            {
                var counts = all.Where(d => d.Year == year).GroupBy(d => d.Month).ToDictionary(g => g.Key, g => g.Count());
                return Enumerable.Range(1, 12).Select(m => new TimelineBucket(level, year, m, 1, counts.GetValueOrDefault(m))).ToList();
            }
            default:
            {
                var counts = all.Where(d => d.Year == year && d.Month == month).GroupBy(d => d.Day).ToDictionary(g => g.Key, g => g.Count());
                return Enumerable.Range(1, DateTime.DaysInMonth(year, month))
                    .Select(d => new TimelineBucket(level, year, month, d, counts.GetValueOrDefault(d))).ToList();
            }
        }
    }

    /// <summary>Photos prises pendant la période de la barre, de la plus ancienne à la plus récente.</summary>
    public static IReadOnlyList<long> PhotosIn(IEnumerable<(long Id, DateTimeOffset? TakenAt)> photos, TimelineBucket bucket) =>
        photos.Where(p => p.TakenAt is { } t && Local(t) >= bucket.Start && Local(t) < bucket.End)
            .OrderBy(p => Local(p.TakenAt!.Value)).ThenBy(p => p.Id)
            .Select(p => p.Id).ToList();
}
