using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search;

/// <summary>Sens de la photo, une fois l'orientation EXIF appliquée.</summary>
public enum PhotoOrientation
{
    Any = 0,
    Landscape = 1,
    Portrait = 2,
    Square = 3,
}

/// <summary>Présence de visages détectés (Personnes).</summary>
public enum FacePresence
{
    Any = 0,
    With = 1,
    Without = 2,

    /// <summary>Au moins un visage nommé.</summary>
    Named = 3,
}

/// <summary>
/// Critères techniques de la recherche avancée (2.6) : appareil, objectif, focale, ouverture, ISO, vitesse, date,
/// orientation, format et visages. Ils s'ajoutent à la recherche classique comme à la recherche en langage naturel :
/// une photo doit remplir tous les critères renseignés. Un critère vide est ignoré.
/// </summary>
public sealed partial record TechnicalFilter
{
    public string? Camera { get; init; }
    public string? Lens { get; init; }
    public double? FocalMin { get; init; }
    public double? FocalMax { get; init; }
    public double? ApertureMin { get; init; }
    public double? ApertureMax { get; init; }
    public int? IsoMin { get; init; }
    public int? IsoMax { get; init; }

    /// <summary>Vitesse la plus rapide acceptée, en secondes (1/1000 = 0,001).</summary>
    public double? ShutterMin { get; init; }

    /// <summary>Vitesse la plus lente acceptée, en secondes.</summary>
    public double? ShutterMax { get; init; }

    public DateOnly? DateFrom { get; init; }
    public DateOnly? DateTo { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PhotoOrientation Orientation { get; init; }

    /// <summary>Format (« 3:2 », « 4:3 », « 1:1 », « 16:9 », « 5:4 », « pano »), quel que soit le sens.</summary>
    public string? Ratio { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public FacePresence Faces { get; init; }

    /// <summary>État du fichier d'origine (null : tous).</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public FileState? FileState { get; init; }

    public static readonly TechnicalFilter None = new();

    /// <summary>Formats proposés : nom affiché et rapport côté long / côté court.</summary>
    public static readonly IReadOnlyList<(string Key, double Value)> Ratios =
        [("1:1", 1.0), ("5:4", 1.25), ("4:3", 4.0 / 3), ("3:2", 1.5), ("16:9", 16.0 / 9), ("pano", 2.0)];

    [JsonIgnore]
    public bool IsEmpty => this == None || this with { Camera = Blank(Camera), Lens = Blank(Lens), Ratio = Blank(Ratio) } == None;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>Les critères de <paramref name="other"/> complètent ceux-ci (ceux-ci l'emportent).</summary>
    public TechnicalFilter Merge(TechnicalFilter? other) => other is null ? this : new TechnicalFilter
    {
        Camera = Blank(Camera) ?? other.Camera,
        Lens = Blank(Lens) ?? other.Lens,
        FocalMin = FocalMin ?? other.FocalMin,
        FocalMax = FocalMax ?? other.FocalMax,
        ApertureMin = ApertureMin ?? other.ApertureMin,
        ApertureMax = ApertureMax ?? other.ApertureMax,
        IsoMin = IsoMin ?? other.IsoMin,
        IsoMax = IsoMax ?? other.IsoMax,
        ShutterMin = ShutterMin ?? other.ShutterMin,
        ShutterMax = ShutterMax ?? other.ShutterMax,
        DateFrom = DateFrom ?? other.DateFrom,
        DateTo = DateTo ?? other.DateTo,
        Orientation = Orientation != PhotoOrientation.Any ? Orientation : other.Orientation,
        Ratio = Blank(Ratio) ?? other.Ratio,
        Faces = Faces != FacePresence.Any ? Faces : other.Faces,
        FileState = FileState ?? other.FileState,
    };

    /// <summary>
    /// Condition SQL sur la table photos (null si aucun critère), paramètres ajoutés à <paramref name="parameters"/>.
    /// </summary>
    public string? ToSql(List<(string Name, object Value)> parameters)
    {
        var photo = new List<string>();
        var tech = new List<string>();
        void Range(string column, double? min, double? max, string name)
        {
            if (min is not null)
            {
                tech.Add($"{column} >= $tf_{name}min");
                parameters.Add(($"$tf_{name}min", min.Value));
            }
            if (max is not null)
            {
                tech.Add($"{column} <= $tf_{name}max");
                parameters.Add(($"$tf_{name}max", max.Value));
            }
        }

        if (Blank(Camera) is { } camera)
        {
            var words = Words(camera);
            for (var i = 0; i < words.Count; i++)
            {
                photo.Add($"pdv_fold(coalesce((SELECT t.make FROM photo_tech t WHERE t.photo_id = photos.id), '') || ' ' || coalesce(camera_model, '')) LIKE $tf_cam{i} ESCAPE '\\'");
                parameters.Add(($"$tf_cam{i}", Like(words[i])));
            }
        }
        if (Blank(Lens) is { } lens)
        {
            var words = Words(lens);
            for (var i = 0; i < words.Count; i++)
            {
                tech.Add($"pdv_fold(coalesce(lens, '')) LIKE $tf_lens{i} ESCAPE '\\'");
                parameters.Add(($"$tf_lens{i}", Like(words[i])));
            }
        }
        Range("coalesce(focal_mm, focal35_mm)", FocalMin, FocalMax, "focal");
        Range("aperture", ApertureMin, ApertureMax, "ap");
        Range("iso", IsoMin, IsoMax, "iso");
        // Petites marges : les vitesses EXIF sont arrondies (1/250 peut valoir 0,004 ou 0,0039…).
        Range("exposure_s", ShutterMin * 0.97, ShutterMax * 1.03, "exp");
        switch (Orientation)
        {
            case PhotoOrientation.Landscape:
                tech.Add("width > height * 1.02");
                break;
            case PhotoOrientation.Portrait:
                tech.Add("height > width * 1.02");
                break;
            case PhotoOrientation.Square:
                tech.Add("width > 0 AND height > 0 AND max(width, height) <= min(width, height) * 1.02");
                break;
        }
        if (Blank(Ratio) is { } ratio && Ratios.FirstOrDefault(r => r.Key == ratio) is { Key: not null } preset)
        {
            if (preset.Key == "pano")
            {
                tech.Add("width > 0 AND height > 0 AND max(width, height) >= min(width, height) * 2.0");
            }
            else
            {
                tech.Add("width > 0 AND height > 0 AND abs(max(width, height) * 1.0 / min(width, height) - $tf_ratio) < 0.03");
                parameters.Add(("$tf_ratio", preset.Value));
            }
        }
        if (DateFrom is { } from)
        {
            photo.Add("substr(taken_at, 1, 10) >= $tf_from");
            parameters.Add(("$tf_from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }
        if (DateTo is { } to)
        {
            photo.Add("taken_at IS NOT NULL AND substr(taken_at, 1, 10) <= $tf_to");
            parameters.Add(("$tf_to", to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        }
        switch (Faces)
        {
            case FacePresence.With:
                photo.Add("id IN (SELECT photo_id FROM faces WHERE ignored = 0)");
                break;
            case FacePresence.Named:
                photo.Add("id IN (SELECT photo_id FROM faces WHERE ignored = 0 AND person_id IS NOT NULL)");
                break;
            case FacePresence.Without:
                // Seulement les photos où les visages ont été cherchés.
                photo.Add("faces_utc IS NOT NULL AND id NOT IN (SELECT photo_id FROM faces WHERE ignored = 0)");
                break;
        }
        if (FileState is { } state)
        {
            photo.Add("file_state = $tf_state");
            parameters.Add(("$tf_state", (int)state));
        }
        if (tech.Count > 0) photo.Add("id IN (SELECT photo_id FROM photo_tech WHERE " + string.Join(" AND ", tech) + ")");
        return photo.Count == 0 ? null : "(" + string.Join(" AND ", photo) + ")";
    }

    private static List<string> Words(string text) =>
        PhotoDatabase.FoldText(text).Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string Like(string folded) =>
        "%" + folded.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";

    /// <summary>Résumé lisible des critères (« 50 mm · f/1.8 · ISO 3200 · portrait »), vide s'il n'y en a pas.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        string RangeText(double? min, double? max, Func<double, string> format) =>
            min is not null && max is not null
                ? (Math.Abs(min.Value - max.Value) < 1e-9 ? format(min.Value) : format(min.Value) + " – " + format(max.Value))
                : min is not null ? "≥ " + format(min.Value)
                : max is not null ? "≤ " + format(max.Value)
                : string.Empty;
        if (Blank(Camera) is { } c) parts.Add(c.Trim());
        if (Blank(Lens) is { } l) parts.Add(l.Trim());
        parts.Add(RangeText(FocalMin, FocalMax, v => N(v) + " mm"));
        parts.Add(RangeText(ApertureMin, ApertureMax, v => "f/" + N(v)));
        parts.Add(RangeText(IsoMin, IsoMax, v => "ISO " + N(v)));
        parts.Add(RangeText(ShutterMin, ShutterMax, TechnicalInfo.FormatSeconds));
        if (DateFrom is not null || DateTo is not null)
        {
            parts.Add(DateFrom is { } f && DateTo is { } t ? L.F("du {0} au {1}", f.ToString("d", CultureInfo.CurrentCulture), t.ToString("d", CultureInfo.CurrentCulture))
                : DateFrom is { } f2 ? L.F("depuis le {0}", f2.ToString("d", CultureInfo.CurrentCulture))
                : L.F("jusqu'au {0}", DateTo!.Value.ToString("d", CultureInfo.CurrentCulture)));
        }
        parts.Add(Orientation switch
        {
            PhotoOrientation.Landscape => L.T("horizontale"),
            PhotoOrientation.Portrait => L.T("verticale"),
            PhotoOrientation.Square => L.T("carrée"),
            _ => string.Empty,
        });
        if (Blank(Ratio) is { } r) parts.Add(r == "pano" ? L.T("panoramique") : r);
        parts.Add(Faces switch
        {
            FacePresence.With => L.T("avec visages"),
            FacePresence.Without => L.T("sans visage"),
            FacePresence.Named => L.T("avec une personne nommée"),
            _ => string.Empty,
        });
        if (FileState is { } s) parts.Add(FileStates.Label(s).ToLower(CultureInfo.CurrentCulture));
        return string.Join(" · ", parts.Where(p => p.Length > 0));
    }

    // ---------- Critères écrits dans le champ de recherche ----------

    [GeneratedRegex(@"(?<![\w/.,])(\d{1,4}(?:[.,]\d)?)(?:\s?(?:-|–|à)\s?(\d{1,4}(?:[.,]\d)?))?\s?mm\b", RegexOptions.IgnoreCase)]
    private static partial Regex FocalText();

    [GeneratedRegex(@"(?<![\w/])f\s?/?\s?(\d{1,2}(?:[.,]\d{1,2})?)(?:\s?(?:-|–|à)\s?(?:f\s?/?\s?)?(\d{1,2}(?:[.,]\d{1,2})?))?(?![\w/])", RegexOptions.IgnoreCase)]
    private static partial Regex ApertureText();

    [GeneratedRegex(@"(?<!\w)iso\s?(>=?|<=?|≥|≤)?\s?(\d{2,6})(\+)?(?:\s?(?:-|–|à)\s?(\d{2,6}))?(?!\w)", RegexOptions.IgnoreCase)]
    private static partial Regex IsoText();

    [GeneratedRegex(@"(?<![\w/.,])1\s?/\s?(\d{1,5})(?:\s?(?:s|sec|seconde|secondes))?(?![\w/])", RegexOptions.IgnoreCase)]
    private static partial Regex ShutterFractionText();

    [GeneratedRegex(@"(?<![\w/.,])(\d{1,3}(?:[.,]\d)?)\s?(?:s|sec|secondes?)(?!\w)", RegexOptions.IgnoreCase)]
    private static partial Regex ShutterSecondsText();

    [GeneratedRegex(@"(?<!\w)(?:format|cadrage|photos?|images?)\s+(paysage|portrait|horizontale?s?|verticale?s?|carrée?s?|panoramiques?)(?!\w)", RegexOptions.IgnoreCase)]
    private static partial Regex OrientationText();

    [GeneratedRegex(@"(?<![\w:])(1:1|5:4|4:3|3:2|16:9)(?![\w:])")]
    private static partial Regex RatioText();

    private static double Parse(string text) => double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);

    /// <summary>
    /// Sort de la saisie les critères techniques écrits sans ambiguïté (« 85 mm », « 24-70mm », « f/1.8 », « ISO 3200+ »,
    /// « 1/1000 s », « 30 s », « format portrait », « 3:2 ») et renvoie le reste du texte, à chercher comme d'habitude.
    /// </summary>
    public static (TechnicalFilter Filter, string Remainder) Extract(string? query)
    {
        var filter = None;
        var text = query ?? string.Empty;
        if (text.Length == 0) return (filter, text);

        text = FocalText().Replace(text, m =>
        {
            var a = Parse(m.Groups[1].Value);
            var b = m.Groups[2].Success ? Parse(m.Groups[2].Value) : a;
            if (a <= 0 || b < a) return m.Value;
            filter = filter with { FocalMin = a - 0.5, FocalMax = b + 0.5 };
            return " ";
        });
        text = ApertureText().Replace(text, m =>
        {
            var a = Parse(m.Groups[1].Value);
            var b = m.Groups[2].Success ? Parse(m.Groups[2].Value) : a;
            if (a is < 0.7 or > 64 || b < a) return m.Value;
            filter = filter with { ApertureMin = Math.Round(a - 0.05, 2), ApertureMax = Math.Round(b + 0.05, 2) };
            return " ";
        });
        text = IsoText().Replace(text, m =>
        {
            var v = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var op = m.Groups[1].Value;
            if (m.Groups[4].Success)
            {
                filter = filter with { IsoMin = v, IsoMax = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) };
            }
            else if (m.Groups[3].Success || op is ">" or ">=" or "≥")
            {
                filter = filter with { IsoMin = v };
            }
            else if (op is "<" or "<=" or "≤")
            {
                filter = filter with { IsoMax = v };
            }
            else
            {
                filter = filter with { IsoMin = v, IsoMax = v };
            }
            return " ";
        });
        text = ShutterFractionText().Replace(text, m =>
        {
            var d = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (d <= 1) return m.Value;
            filter = filter with { ShutterMin = 1.0 / d, ShutterMax = 1.0 / d };
            return " ";
        });
        text = ShutterSecondsText().Replace(text, m =>
        {
            var s = Parse(m.Groups[1].Value);
            if (s <= 0) return m.Value;
            filter = filter with { ShutterMin = s, ShutterMax = s };
            return " ";
        });
        text = OrientationText().Replace(text, m =>
        {
            var word = PhotoDatabase.FoldText(m.Groups[1].Value);
            if (word.StartsWith("pano", StringComparison.Ordinal)) filter = filter with { Ratio = "pano" };
            else filter = filter with
            {
                Orientation = word.StartsWith("paysage", StringComparison.Ordinal) || word.StartsWith("horizontal", StringComparison.Ordinal)
                    ? PhotoOrientation.Landscape
                    : word.StartsWith("carre", StringComparison.Ordinal) ? PhotoOrientation.Square : PhotoOrientation.Portrait,
            };
            return " ";
        });
        text = RatioText().Replace(text, m =>
        {
            filter = filter with { Ratio = m.Groups[1].Value };
            return " ";
        });
        var rest = string.Join(' ', text.Split((char[])[' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));
        return (filter, rest);
    }

    // ---------- Enregistrement avec les collections ----------

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
    };

    public string? Serialize() => IsEmpty ? null : JsonSerializer.Serialize(this, Json);

    public static TechnicalFilter? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<TechnicalFilter>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
