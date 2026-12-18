using System.Globalization;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search.Filters;

/// <summary>Nature d'un champ : elle fixe les opérateurs et les valeurs acceptés.</summary>
public enum FilterKind
{
    Text,
    Number,
    Date,
    Choice,
    YesNo,
}

/// <summary>
/// Un champ du langage de filtres. La liste est fermée et chaque champ correspond à une expression SQL écrite
/// ici, dans le code : une requête ne peut nommer ni table ni colonne. Les valeurs ne sont jamais collées dans
/// le SQL, elles passent toujours par des paramètres.
/// </summary>
public sealed partial class FilterField
{
    private readonly Func<FilterOp, FilterValue, string, string> _sql;

    private FilterField(string id, FilterKind kind, Func<FilterOp, FilterValue, string, string> sql, string[]? choices = null,
        Func<string, double?>? number = null, string? hint = null)
    {
        Id = id;
        Kind = kind;
        _sql = sql;
        Choices = choices ?? [];
        _number = number;
        _hint = hint;
    }

    public string Id { get; }

    public FilterKind Kind { get; }

    /// <summary>Valeurs possibles (identifiants neutres) d'un champ à choix.</summary>
    public IReadOnlyList<string> Choices { get; }

    private readonly Func<string, double?>? _number;
    private readonly string? _hint;

    /// <summary>Champs sur lesquels on peut trier.</summary>
    public static readonly IReadOnlyList<string> SortKeys = ["date", "name", "rating", "iso", "focal", "aperture", "shutter", "faces", "width"];

    public static FilterField? Get(string id) => All.FirstOrDefault(f => f.Id == id);

    public bool Accepts(FilterOp op) => Kind switch
    {
        FilterKind.Text => op is FilterOp.Matches or FilterOp.Equal or FilterOp.NotEqual or FilterOp.Contains,
        FilterKind.Choice or FilterKind.YesNo => op is FilterOp.Matches or FilterOp.Equal or FilterOp.NotEqual,
        _ => op is not FilterOp.Contains,
    };

    /// <summary>Exemple de valeur attendue, montré avec une erreur.</summary>
    public string Hint() => _hint is not null ? L.T(_hint) : Kind switch
    {
        FilterKind.Choice => L.F("Valeurs possibles : {0}.", string.Join(", ", Choices.Select(FilterVocabulary.ValueWord))),
        FilterKind.YesNo => L.F("Valeurs possibles : {0}.", FilterVocabulary.ValueWord("yes") + ", " + FilterVocabulary.ValueWord("no")),
        FilterKind.Date => L.T("Exemples : 2026, 2026-05, 2026-05-01."),
        FilterKind.Number => L.T("Un nombre est attendu."),
        _ => string.Empty,
    };

    /// <summary>Vérifie et convertit une valeur tapée ; null si elle ne convient pas à ce champ.</summary>
    public FilterValue? ParseValue(string raw, FilterOp op)
    {
        raw = raw.Trim();
        if (raw.Length == 0 || raw.Any(char.IsControl)) return null;
        switch (Kind)
        {
            case FilterKind.Text:
                if (raw == "*") return op is FilterOp.Matches or FilterOp.Equal or FilterOp.NotEqual ? new FilterValue("*", "*", "any") : null;
                return new FilterValue(raw, raw);
            case FilterKind.Choice:
            case FilterKind.YesNo:
                {
                    var choices = Kind == FilterKind.YesNo ? ["yes", "no"] : Choices;
                    if (Id == "ratio" && Ratio(raw) is { } r) return new FilterValue(raw, r);
                    var id = FilterVocabulary.FindValue(raw);
                    return id is not null && choices.Contains(id) ? new FilterValue(id, id, id) : null;
                }
            case FilterKind.Date:
                return DateRange(raw) is { } range ? new FilterValue(raw, range) : null;
            default:
                {
                    var v = (_number ?? StrictNumber)(raw);
                    return v is { } n && double.IsFinite(n) && n >= 0 && n < 1e9 ? new FilterValue(raw, n) : null;
                }
        }
    }

    /// <summary>Condition SQL de ce champ ; <paramref name="parameter"/> est le nom du paramètre qui porte la valeur.</summary>
    internal string Sql(FilterOp op, FilterValue value, string parameter) => _sql(op, value, parameter);

    [GeneratedRegex(@"^\d{1,7}(?:[.,]\d{1,4})?$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^(\d{4})(?:-(\d{1,2})(?:-(\d{1,2}))?)?$")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^(\d{1,2}):(\d{1,2})$")]
    private static partial Regex RatioPattern();

    private static double? StrictNumber(string raw) =>
        NumberPattern().IsMatch(raw) ? double.Parse(raw.Replace(',', '.'), CultureInfo.InvariantCulture) : null;

    private static double? WithSuffix(string raw, params string[] suffixes)
    {
        var s = raw.ToLowerInvariant();
        foreach (var suffix in suffixes)
        {
            if (s.EndsWith(suffix, StringComparison.Ordinal)) return StrictNumber(s[..^suffix.Length].TrimEnd());
        }
        return StrictNumber(s);
    }

    private static double? Aperture(string raw)
    {
        var s = raw.ToLowerInvariant();
        if (s.StartsWith("f/", StringComparison.Ordinal)) s = s[2..];
        else if (s.StartsWith('f')) s = s[1..];
        return StrictNumber(s);
    }

    private static double? Shutter(string raw)
    {
        var s = raw.ToLowerInvariant();
        if (s.EndsWith("s", StringComparison.Ordinal)) s = s[..^1].TrimEnd();
        var slash = s.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0) return StrictNumber(s);
        return StrictNumber(s[..slash]) is { } a && StrictNumber(s[(slash + 1)..]) is { } b && b > 0 ? a / b : null;
    }

    private static double? Month(string raw)
    {
        if (StrictNumber(raw) is { } n) return n is >= 1 and <= 12 && n == Math.Floor(n) ? n : null;
        var folded = FilterVocabulary.Fold(raw);
        foreach (var culture in new[] { L.IsEnglish ? "en-US" : "fr-FR", "en-US" })
        {
            var names = CultureInfo.GetCultureInfo(culture).DateTimeFormat;
            for (var m = 1; m <= 12; m++)
            {
                if (FilterVocabulary.Fold(names.GetMonthName(m)) == folded || FilterVocabulary.Fold(names.GetAbbreviatedMonthName(m)).TrimEnd('.') == folded.TrimEnd('.'))
                {
                    return m;
                }
            }
        }
        return null;
    }

    private static double? Ratio(string raw)
    {
        var m = RatioPattern().Match(raw);
        if (!m.Success) return null;
        var a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return a > 0 && b > 0 ? Math.Max(a, b) / (double)Math.Min(a, b) : null;
    }

    /// <summary>Première et dernière date (aaaa-mm-jj) d'une année, d'un mois ou d'un jour.</summary>
    private static (string From, string To)? DateRange(string raw)
    {
        var m = DatePattern().Match(raw.Trim());
        if (!m.Success) return null;
        var year = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (year is < 1800 or > 2200) return null;
        if (!m.Groups[2].Success) return ($"{year:0000}-01-01", $"{year:0000}-12-31");
        var month = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        if (month is < 1 or > 12) return null;
        if (!m.Groups[3].Success) return ($"{year:0000}-{month:00}-01", $"{year:0000}-{month:00}-{DateTime.DaysInMonth(year, month):00}");
        var day = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        if (day < 1 || day > DateTime.DaysInMonth(year, month)) return null;
        var d = $"{year:0000}-{month:00}-{day:00}";
        return (d, d);
    }

    // ----- Expressions SQL -----

    private static string Cmp(FilterOp op) => op switch
    {
        FilterOp.Less => "<",
        FilterOp.Greater => ">",
        FilterOp.LessOrEqual => "<=",
        FilterOp.GreaterOrEqual => ">=",
        _ => "=",
    };

    /// <summary>Texte replié (minuscules, sans accents) : contient, égal, ou « * » (renseigné).</summary>
    private static Func<FilterOp, FilterValue, string, string> Text(string expression) => (op, value, p) =>
        value.EnumId == "any" ? $"coalesce({expression}, '') <> ''"
        : op is FilterOp.Equal or FilterOp.NotEqual ? $"pdv_fold(coalesce({expression}, '')) = pdv_fold({p})"
        : $"pdv_fold(coalesce({expression}, '')) LIKE pdv_like({p}) ESCAPE '\\'";

    private static Func<FilterOp, FilterValue, string, string> Tech(string column, double tolerance = 0, bool relative = false) => (op, value, p) =>
    {
        string condition;
        if (op is FilterOp.Matches or FilterOp.Equal or FilterOp.NotEqual)
        {
            condition = tolerance == 0 ? $"{column} = {p}"
                : relative ? $"{column} BETWEEN {p} * {Inv(1 - tolerance)} AND {p} * {Inv(1 + tolerance)}"
                : $"abs({column} - {p}) <= {Inv(tolerance)}";
        }
        else
        {
            condition = $"{column} {Cmp(op)} {p}";
        }
        return $"id IN (SELECT photo_id FROM photo_tech WHERE {column} IS NOT NULL AND {condition})";
    };

    private static string Inv(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static Func<FilterOp, FilterValue, string, string> Integer(string expression, string guard) => (op, _, p) =>
        $"({guard} AND {expression} {Cmp(op)} {p})";

    /// <summary>Relation (personne, mot-clé, série, catalogue) : « * » = au moins une, sinon nom égal ou contenant.</summary>
    private static Func<FilterOp, FilterValue, string, string> Relation(string any, string equal, string contains) => (op, value, p) =>
        value.EnumId == "any" ? any
        : op is FilterOp.Contains ? contains.Replace("{p}", p, StringComparison.Ordinal)
        : equal.Replace("{p}", p, StringComparison.Ordinal);

    private const string TechDims = "id IN (SELECT photo_id FROM photo_tech WHERE width > 0 AND height > 0 AND ";

    public static readonly IReadOnlyList<FilterField> All =
    [
        new("camera", FilterKind.Text, Text("coalesce((SELECT t.make FROM photo_tech t WHERE t.photo_id = photos.id), '') || ' ' || coalesce(camera_model, '')")),
        new("lens", FilterKind.Text, Text("(SELECT t.lens FROM photo_tech t WHERE t.photo_id = photos.id)")),
        new("focal", FilterKind.Number, Tech("coalesce(focal_mm, focal35_mm)", 0.5), number: r => WithSuffix(r, "mm"), hint: "Exemples : 85, 85mm."),
        new("focal35", FilterKind.Number, Tech("focal35_mm", 0.5), number: r => WithSuffix(r, "mm"), hint: "Exemples : 85, 85mm."),
        new("aperture", FilterKind.Number, Tech("aperture", 0.05), number: Aperture, hint: "Exemples : 1.8, f/1.8, f2."),
        new("iso", FilterKind.Number, Tech("iso"), hint: "Exemples : 100, 3200."),
        new("shutter", FilterKind.Number, Tech("exposure_s", 0.03, relative: true), number: Shutter, hint: "Exemples : 1/1000, 1/30s, 2s."),
        new("rating", FilterKind.Number, Tech("rating"), number: r => StrictNumber(r) is { } n && n <= 5 ? n : null, hint: "Une note de 0 à 5."),
        new("label", FilterKind.Text, Text("(SELECT t.label FROM photo_tech t WHERE t.photo_id = photos.id)")),
        new("width", FilterKind.Number, Tech("width"), number: r => WithSuffix(r, "px"), hint: "Un nombre de pixels, par exemple 6000."),
        new("height", FilterKind.Number, Tech("height"), number: r => WithSuffix(r, "px"), hint: "Un nombre de pixels, par exemple 4000."),
        new("orientation", FilterKind.Choice, (op, value, _) => value.EnumId switch
            {
                "landscape" => TechDims + "width > height * 1.02)",
                "portrait" => TechDims + "height > width * 1.02)",
                "square" => TechDims + "max(width, height) <= min(width, height) * 1.02)",
                _ => TechDims + "max(width, height) >= min(width, height) * 2.0)",
            }, choices: ["landscape", "portrait", "square", "panorama"]),
        new("ratio", FilterKind.Choice, (op, value, p) => value.EnumId == "panorama"
                ? TechDims + "max(width, height) >= min(width, height) * 2.0)"
                : TechDims + $"abs(max(width, height) * 1.0 / min(width, height) - {p}) < 0.03)",
            choices: ["panorama"], hint: "Exemples : 3:2, 4:3, 16:9, 1:1, panoramique."),
        new("date", FilterKind.Date, (op, value, p) =>
            {
                var t = "substr(taken_at, 1, 10)";
                return op switch
                {
                    FilterOp.Less => $"(taken_at IS NOT NULL AND {t} < {p}_from)",
                    FilterOp.LessOrEqual => $"(taken_at IS NOT NULL AND {t} <= {p}_to)",
                    FilterOp.Greater => $"(taken_at IS NOT NULL AND {t} > {p}_to)",
                    FilterOp.GreaterOrEqual => $"(taken_at IS NOT NULL AND {t} >= {p}_from)",
                    _ => $"(taken_at IS NOT NULL AND {t} BETWEEN {p}_from AND {p}_to)",
                };
            }),
        new("year", FilterKind.Number, Integer("CAST(substr(taken_at, 1, 4) AS INTEGER)", "taken_at IS NOT NULL"),
            number: r => StrictNumber(r) is { } n && n is >= 1800 and <= 2200 && n == Math.Floor(n) ? n : null, hint: "Une année, par exemple 2026."),
        new("month", FilterKind.Number, Integer("CAST(substr(taken_at, 6, 2) AS INTEGER)", "length(taken_at) >= 7"),
            number: Month, hint: "Un mois : 1 à 12, ou son nom (juillet)."),
        new("person", FilterKind.Text, Relation(
            "id IN (SELECT photo_id FROM faces WHERE ignored = 0 AND person_id IS NOT NULL)",
            "id IN (SELECT f.photo_id FROM faces f JOIN persons pe ON pe.id = f.person_id WHERE f.ignored = 0 AND pdv_fold(pe.name) = pdv_fold({p}))",
            "id IN (SELECT f.photo_id FROM faces f JOIN persons pe ON pe.id = f.person_id WHERE f.ignored = 0 AND pdv_fold(pe.name) LIKE pdv_like({p}) ESCAPE '\\')")),
        new("faces", FilterKind.Number, (op, _, p) => $"(SELECT count(*) FROM faces fc WHERE fc.photo_id = photos.id AND fc.ignored = 0) {Cmp(op)} {p}",
            hint: "Un nombre de visages, par exemple 0 ou 2."),
        new("keyword", FilterKind.Text, Relation(
            "id IN (SELECT photo_id FROM photo_keywords)",
            """
            id IN (WITH RECURSIVE kw(id) AS (
                       SELECT id FROM keywords WHERE pdv_fold(name) = pdv_fold({p})
                       UNION SELECT k.id FROM keywords k JOIN kw ON k.parent_id = kw.id)
                   SELECT pk.photo_id FROM photo_keywords pk WHERE pk.keyword_id IN kw)
            """,
            """
            id IN (WITH RECURSIVE kw(id) AS (
                       SELECT id FROM keywords WHERE pdv_fold(name) LIKE pdv_like({p}) ESCAPE '\'
                       UNION SELECT k.id FROM keywords k JOIN kw ON k.parent_id = kw.id)
                   SELECT pk.photo_id FROM photo_keywords pk WHERE pk.keyword_id IN kw)
            """)),
        new("series", FilterKind.Text, Relation(
            "id IN (SELECT photo_id FROM series_photos)",
            "id IN (SELECT sp.photo_id FROM series_photos sp JOIN series s ON s.id = sp.series_id WHERE pdv_fold(s.name) = pdv_fold({p}))",
            "id IN (SELECT sp.photo_id FROM series_photos sp JOIN series s ON s.id = sp.series_id WHERE pdv_fold(s.name) LIKE pdv_like({p}) ESCAPE '\\')")),
        new("catalog", FilterKind.Text, (op, value, p) => value.EnumId == "any"
            ? "id IN (SELECT photo_id FROM lightroom_refs)"
            : op is FilterOp.Equal or FilterOp.NotEqual
                ? $"id IN (SELECT photo_id FROM lightroom_refs WHERE pdv_fold(catalog_path) = pdv_fold({p}) OR pdv_fold(pdv_stem(catalog_path)) = pdv_fold({p}))"
                : $"id IN (SELECT photo_id FROM lightroom_refs WHERE pdv_fold(catalog_path) LIKE pdv_like({p}) ESCAPE '\\')"),
        new("folder", FilterKind.Text, (op, value, p) => value.EnumId == "any" ? "1 = 1"
            : op is FilterOp.Contains ? $"pdv_fold(path) LIKE pdv_like({p}) ESCAPE '\\'"
            : $"pdv_under(path, {p})"),
        new("name", FilterKind.Text, (op, value, p) => value.EnumId == "any" ? "1 = 1"
            : op is FilterOp.Equal or FilterOp.NotEqual ? $"pdv_fold(pdv_filename(path)) = pdv_fold({p})"
            : $"pdv_fold(pdv_filename(path)) LIKE pdv_like({p}) ESCAPE '\\'"),
        new("type", FilterKind.Choice, (_, _, p) => $"pdv_type(path) = {p}", choices: ["raw", "jpeg", "heic", "other"]),
        new("state", FilterKind.Choice, (_, _, p) => $"file_state = {p}", choices: ["online", "offline", "moved", "missing"]),
        new("description", FilterKind.Text, Text("description")),
        new("elements", FilterKind.Text, Text("elements")),
        new("described", FilterKind.YesNo, (_, value, _) => value.EnumId == "yes" ? $"status = {(int)PhotoStatus.Described}" : $"status <> {(int)PhotoStatus.Described}"),
        new("edited", FilterKind.YesNo, (_, value, _) => value.EnumId == "yes" ? "(user_edited = 1 OR elements_edited = 1)" : "(user_edited = 0 AND elements_edited = 0)"),
        new("model", FilterKind.Text, Text("description_model")),
        new("proposal", FilterKind.YesNo, (_, value, _) => value.EnumId == "yes"
            ? "id IN (SELECT photo_id FROM description_proposals)" : "id NOT IN (SELECT photo_id FROM description_proposals)"),
        new("nature", FilterKind.Choice, (_, _, p) => $"coalesce((SELECT n.nature FROM photo_nature n WHERE n.photo_id = photos.id), 0) = {p}",
            choices: ["photo", "illustration", "drawing", "screenshot", "document", "ai", "unknown"]),
        new("gps", FilterKind.YesNo, (_, value, _) => value.EnumId == "yes" ? "latitude IS NOT NULL" : "latitude IS NULL"),
    ];

    /// <summary>Valeur passée en paramètre SQLite pour cette condition (les dates en donnent deux).</summary>
    internal IEnumerable<(string Name, object Value)> Parameters(FilterValue value, string parameter)
    {
        switch (value.Typed)
        {
            case ValueTuple<string, string> range:
                yield return (parameter + "_from", range.Item1);
                yield return (parameter + "_to", range.Item2);
                break;
            case double d when Id == "shutter" || Id == "aperture" || Id == "focal" || Id == "focal35" || Id == "ratio":
                yield return (parameter, d);
                break;
            case double d:
                yield return (parameter, (long)Math.Round(d));
                break;
            case string s when Id == "nature":
                yield return (parameter, (long)(Nature.Natures.FromId(s) ?? Nature.ImageNature.Unknown));
                break;
            case string s when Id == "state":
                yield return (parameter, s switch { "offline" => (long)Files.FileState.Offline, "moved" => (long)Files.FileState.Moved, "missing" => (long)Files.FileState.Missing, _ => (long)Files.FileState.Online });
                break;
            case string s:
                yield return (parameter, s);
                break;
        }
    }

    /// <summary>Expression SQL du tri.</summary>
    internal static string SortSql(string id) => id switch
    {
        "date" => "taken_at",
        "name" => "pdv_fold(pdv_filename(path))",
        "rating" => "(SELECT rating FROM photo_tech WHERE photo_id = photos.id)",
        "iso" => "(SELECT iso FROM photo_tech WHERE photo_id = photos.id)",
        "focal" => "(SELECT coalesce(focal_mm, focal35_mm) FROM photo_tech WHERE photo_id = photos.id)",
        "aperture" => "(SELECT aperture FROM photo_tech WHERE photo_id = photos.id)",
        "shutter" => "(SELECT exposure_s FROM photo_tech WHERE photo_id = photos.id)",
        "faces" => "(SELECT count(*) FROM faces WHERE photo_id = photos.id AND ignored = 0)",
        "width" => "(SELECT width FROM photo_tech WHERE photo_id = photos.id)",
        _ => "id",
    };
}
