using System.Globalization;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Storage;

/// <summary>Une ligne de répartition : libellé et nombre de photos.</summary>
public sealed record StatisticsRow(string Label, long Count);

/// <summary>Chiffres de la base ouverte, calculés en lecture seule.</summary>
public sealed record LibraryStatistics
{
    public long Photos { get; init; }
    public long TotalBytes { get; init; }
    public long Described { get; init; }
    public long DescriptionFailed { get; init; }
    public long EditedByUser { get; init; }
    public long ElementsAnalysed { get; init; }
    public long WithGps { get; init; }
    public long InLightroom { get; init; }
    public long Catalogs { get; init; }
    public long ChatAnswers { get; init; }
    public long Faces { get; init; }
    public long NamedFaces { get; init; }
    public long People { get; init; }
    public long Excluded { get; init; }
    public DateTimeOffset? Oldest { get; init; }
    public DateTimeOffset? Newest { get; init; }
    public IReadOnlyList<StatisticsRow> ByYear { get; init; } = [];
    public IReadOnlyList<StatisticsRow> ByCamera { get; init; } = [];
    public IReadOnlyList<StatisticsRow> ByFolder { get; init; } = [];
    public IReadOnlyList<StatisticsRow> ByFormat { get; init; } = [];
    public IReadOnlyList<StatisticsRow> ByRendering { get; init; } = [];
    public IReadOnlyList<StatisticsRow> ByModel { get; init; } = [];
}

public sealed partial class PhotoDatabase
{
    /// <summary>Nombre maximal de lignes dans les listes « appareils », « dossiers » et « modèles ».</summary>
    public const int StatisticsTopRows = 12;

    /// <summary>Statistiques de la base : rien n'est écrit.</summary>
    public LibraryStatistics GetStatistics()
    {
        long Count(string sql) => Convert.ToInt64(Scalar(sql) ?? 0L, CultureInfo.InvariantCulture);

        var paths = new List<string>();
        var dates = new List<DateTimeOffset>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT path, taken_at FROM photos;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                paths.Add(r.GetString(0));
                if (!r.IsDBNull(1) && DateTimeOffset.TryParse(r.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d))
                {
                    dates.Add(d);
                }
            }
        }

        var unknown = L.T("(inconnu)");
        var byYear = dates.GroupBy(d => d.Year.ToString(CultureInfo.InvariantCulture))
            .Select(g => new StatisticsRow(g.Key, g.LongCount()))
            .OrderBy(r => r.Label, StringComparer.Ordinal)
            .ToList();
        if (paths.Count > dates.Count) byYear.Add(new StatisticsRow(L.T("Date inconnue"), paths.Count - dates.Count));

        var byFolder = Top(paths.GroupBy(p => Path.GetDirectoryName(p) ?? string.Empty, FolderComparer)
            .Select(g => new StatisticsRow(g.Key.Length == 0 ? unknown : g.Key, g.LongCount())));
        var byFormat = paths.GroupBy(p => Path.GetExtension(p).TrimStart('.').ToUpperInvariant())
            .Select(g => new StatisticsRow(g.Key.Length == 0 ? unknown : g.Key, g.LongCount()))
            .OrderByDescending(r => r.Count).ThenBy(r => r.Label, StringComparer.Ordinal)
            .ToList();

        var byRendering = Rows("SELECT color_mode, count(*) FROM photos GROUP BY color_mode;")
            .Select(r => new StatisticsRow(
                Enum.TryParse<ColorMode>(r.Label, out var mode) && Enum.IsDefined(mode) && mode != ColorMode.Unknown
                    ? mode.ToFrench() : L.T("Non déterminé"),
                r.Count))
            .GroupBy(r => r.Label).Select(g => new StatisticsRow(g.Key, g.Sum(r => r.Count)))
            .OrderByDescending(r => r.Count).ToList();

        return new LibraryStatistics
        {
            Photos = paths.Count,
            TotalBytes = Count("SELECT coalesce(sum(size_bytes), 0) FROM photos;"),
            Described = Count($"SELECT count(*) FROM photos WHERE description IS NOT NULL AND trim(description) <> '';"),
            DescriptionFailed = Count($"SELECT count(*) FROM photos WHERE status = {(int)PhotoStatus.Failed};"),
            EditedByUser = Count("SELECT count(*) FROM photos WHERE user_edited <> 0;"),
            ElementsAnalysed = Count("SELECT count(*) FROM photos WHERE elements IS NOT NULL AND elements <> '';"),
            WithGps = Count("SELECT count(*) FROM photos WHERE latitude IS NOT NULL AND longitude IS NOT NULL;"),
            InLightroom = Count("SELECT count(DISTINCT photo_id) FROM lightroom_refs;"),
            Catalogs = Count("SELECT count(DISTINCT catalog_path) FROM lightroom_refs;"),
            ChatAnswers = Count("SELECT count(*) FROM annotations;"),
            Faces = Count("SELECT count(*) FROM faces WHERE ignored = 0;"),
            NamedFaces = Count("SELECT count(*) FROM faces WHERE ignored = 0 AND person_id IS NOT NULL;"),
            People = Count("SELECT count(*) FROM persons WHERE id IN (SELECT person_id FROM faces WHERE person_id IS NOT NULL);"),
            Excluded = Count("SELECT count(*) FROM exclusions;"),
            Oldest = dates.Count == 0 ? null : dates.Min(),
            Newest = dates.Count == 0 ? null : dates.Max(),
            ByYear = byYear,
            ByCamera = Top(Rows("SELECT coalesce(nullif(trim(camera_model), ''), '') AS c, count(*) FROM photos GROUP BY c;")
                .Select(r => r.Label.Length == 0 ? r with { Label = unknown } : r)),
            ByFolder = byFolder,
            ByFormat = byFormat,
            ByRendering = byRendering,
            ByModel = Top(Rows("""
                SELECT description_model, count(*) FROM photos
                WHERE description_model IS NOT NULL AND description_model <> '' GROUP BY description_model;
                """)),
        };
    }

    private static readonly StringComparer FolderComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Les lignes les plus nombreuses ; le reste est regroupé dans « Autres ».</summary>
    private static List<StatisticsRow> Top(IEnumerable<StatisticsRow> rows)
    {
        var sorted = rows.OrderByDescending(r => r.Count).ThenBy(r => r.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (sorted.Count <= StatisticsTopRows) return sorted;
        var top = sorted.Take(StatisticsTopRows - 1).ToList();
        top.Add(new StatisticsRow(L.F("Autres ({0})", sorted.Count - top.Count), sorted.Skip(top.Count).Sum(r => r.Count)));
        return top;
    }

    private List<StatisticsRow> Rows(string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<StatisticsRow>();
        while (r.Read())
        {
            rows.Add(new StatisticsRow(r.IsDBNull(0) ? string.Empty : Convert.ToString(r.GetValue(0), CultureInfo.InvariantCulture) ?? string.Empty, r.GetInt64(1)));
        }
        return rows;
    }
}
