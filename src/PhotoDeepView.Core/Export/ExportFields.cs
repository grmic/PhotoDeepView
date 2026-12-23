using System.Globalization;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Export;

/// <summary>Un attribut qu'on peut ajouter à un export (planche-contact, CSV, HTML).</summary>
/// <param name="Key">Identifiant stable, mémorisé dans les paramètres.</param>
/// <param name="Group">Groupe affiché dans la fenêtre d'export.</param>
/// <param name="FrenchLabel">Intitulé en français (traduit par <see cref="Label"/>).</param>
/// <param name="Value">Valeur pour une photo ; vide si la photo n'a rien pour cet attribut (il n'est alors pas affiché).</param>
/// <param name="LongText">Texte long (description, chat…) : réduit à son début si on le demande.</param>
public sealed record ExportField(string Key, string Group, string FrenchLabel, Func<ExportItem, string> Value, bool LongText = false)
{
    /// <summary>Intitulé dans la langue de l'interface (en-tête de colonne CSV, libellé HTML et PDF).</summary>
    public string Label => L.T(FrenchLabel);

    /// <summary>Nom du groupe dans la langue de l'interface.</summary>
    public string GroupLabel => L.T(Group);
}

/// <summary>Attributs exportables, communs aux trois formats, et préréglages.</summary>
public static class ExportFields
{
    public const string FileGroup = "Fichier";
    public const string ShotGroup = "Prise de vue";
    public const string LightroomGroup = "Lightroom";
    public const string AiGroup = "IA";
    public const string ChatGroup = "Chat IA";
    public const string PublishGroup = "Publication";
    public const string OtherGroup = "Divers";

    public static IReadOnlyList<string> Groups { get; } = [FileGroup, ShotGroup, LightroomGroup, AiGroup, ChatGroup, PublishGroup, OtherGroup];

    public static IReadOnlyList<ExportField> All { get; } =
    [
        new("name", FileGroup, "Nom du fichier", i => i.FileName),
        new("folder", FileGroup, "Dossier", i => Path.GetDirectoryName(i.Photo.Path) ?? string.Empty),
        new("path", FileGroup, "Chemin complet", i => i.Photo.Path),
        new("date", FileGroup, "Date de prise de vue", i => i.TakenAt),
        new("size", FileGroup, "Taille", i => FormatSize(i.Photo.SizeBytes)),

        new("camera", ShotGroup, "Appareil", i => i.Photo.CameraModel ?? string.Empty),
        new("lens", ShotGroup, "Objectif", i => i.Tag("Lens Model", "Lens", "Lens Specification")),
        new("aperture", ShotGroup, "Ouverture", i => i.Tag("F-Number", "Aperture Value")),
        new("shutter", ShotGroup, "Vitesse", i => i.Tag("Exposure Time", "Shutter Speed Value")),
        new("iso", ShotGroup, "ISO", i => i.Tag("ISO Speed Ratings", "ISO Speed", "Photographic Sensitivity")),
        new("focal", ShotGroup, "Focale", i => i.Tag("Focal Length")),
        new("gps", ShotGroup, "Position GPS", Gps),

        new("lr-catalog", LightroomGroup, "Catalogue Lightroom", i => string.Join("\n", i.Catalogs)),
        new("lr-location", LightroomGroup, "Emplacement dans Lightroom",
            i => string.Join("\n", i.LightroomRefs.Select(r => r.FilePath).Distinct(StringComparer.OrdinalIgnoreCase))),
        new("lr-match", LightroomGroup, "Correspondance Lightroom",
            i => string.Join("\n", i.LightroomRefs.Select(r => r.MatchLabel).Distinct(StringComparer.Ordinal))),

        new("description", AiGroup, "Description", i => Description(i.Photo.Description), LongText: true),
        new("subject", AiGroup, "Sujet principal", i => FirstLine(i.Photo.Description, SubjectPrefixes)),
        new("keywords", AiGroup, "Mots-clés", Keywords),
        new("elements", AiGroup, "Éléments visibles", i => i.Elements, LongText: true),
        new("people", AiGroup, "Personnes", i => string.Join(", ", i.People)),
        new("translations", AiGroup, "Traductions de la description",
            i => string.Join("\n\n", i.Translations.Select(t => $"[{t.Language}] {Description(t.Text)}")), LongText: true),
        new("model", AiGroup, "Modèle d'IA", i => i.Photo.DescriptionModel ?? string.Empty),

        new("chat", ChatGroup, "Réponses du chat IA", Chat, LongText: true),

        new("pub-caption", PublishGroup, "Légende", i => i.PublishText(Publishing.PublishKinds.Caption), LongText: true),
        new("pub-social", PublishGroup, "Légende pour les réseaux", i => i.PublishText(Publishing.PublishKinds.Social), LongText: true),
        new("pub-alt", PublishGroup, "Texte alternatif", i => i.PublishText(Publishing.PublishKinds.AltText)),

        new("color", OtherGroup, "Rendu", i => i.ColorLabel),
        new("nature", OtherGroup, "Nature de l'image", i => i.NatureLabel),
        new("rating", OtherGroup, "Note", Rating),
        new("collection", OtherGroup, "Collection", i => i.Collection),
        // Sans prix ni acheteur : ceux-ci ne sortent que si l'on coche exprès l'attribut suivant.
        new("prints", OtherGroup, "Tirages et ventes",
            i => string.Join("\n", i.Prints.Select(p => p.Summary(CultureInfo.GetCultureInfo(L.Language), includePrivate: false)))),
        new("prints-private", OtherGroup, "Prix et acheteurs des ventes (confidentiel)",
            i => string.Join("\n", i.Prints.Select(p => p.PrivateSummary(CultureInfo.GetCultureInfo(L.Language))).Where(s => s.Length > 0))),
        new("edited", OtherGroup, "Fiche modifiée à la main", i => i.Photo.UserEdited ? L.T("oui") : string.Empty),
    ];

    /// <summary>Attributs que le préréglage « Complet » laisse de côté.</summary>
    public static IReadOnlyList<string> NotInComplete { get; } = ["path", "prints", "prints-private"];

    /// <summary>Préréglages proposés dans la fenêtre d'export, dans l'ordre d'affichage.</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<string> Keys)> Presets { get; } =
    [
        ("Standard", ["name", "date", "people", "description", "keywords"]),
        ("Minimal", ["name", "date"]),
        // Tout sauf le chemin complet et le suivi des tirages et ventes, qui ne s'exporte que coché exprès.
        ("Complet", All.Select(f => f.Key).Where(k => !NotInComplete.Contains(k)).ToList()),
        ("Lightroom", ["name", "date", "lr-catalog", "lr-location", "lr-match"]),
    ];

    /// <summary>Choix par défaut : ce qu'imprimait la planche-contact avant le choix des attributs.</summary>
    public static IReadOnlyList<string> Default => Presets[0].Keys;

    public static ExportField? Find(string key) => All.FirstOrDefault(f => f.Key == key);

    /// <summary>Attributs choisis, dans l'ordre donné ; les clés inconnues et les doublons sont ignorés. Rien de valable : le choix par défaut.</summary>
    public static IReadOnlyList<ExportField> Resolve(IEnumerable<string>? keys)
    {
        var fields = (keys ?? []).Distinct(StringComparer.Ordinal).Select(Find).OfType<ExportField>().ToList();
        return fields.Count > 0 ? fields : Default.Select(k => Find(k)!).ToList();
    }

    /// <summary>Attributs non vides d'une photo, dans l'ordre choisi.</summary>
    public static IEnumerable<(ExportField Field, string Value)> Values(ExportItem item, IReadOnlyList<ExportField> fields) =>
        fields.Select(f => (f, f.Value(item).Trim())).Where(p => p.Item2.Length > 0);

    private static string[] SubjectPrefixes => ["Sujet principal", "Main subject"];
    private static string[] KeywordPrefixes => ["Mots-clés", "Mots clés", "Keywords"];

    /// <summary>Description à imprimer, sans les lignes « Sujet principal : » et « Mots-clés : » (attributs à part).</summary>
    public static string Description(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;
        var lines = description.ReplaceLineEndings("\n").Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !SubjectPrefixes.Concat(KeywordPrefixes).Any(p => IsLine(l, p)));
        return string.Join("\n", lines);
    }

    private static bool IsLine(string line, string prefix) => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && line[prefix.Length..].TrimStart().StartsWith(':');

    /// <summary>Texte après « Préfixe : » dans la description, ou vide.</summary>
    internal static string Line(string? description, string prefix)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;
        var line = description.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => IsLine(l, prefix));
        return line is null ? string.Empty : line[(line.IndexOf(':') + 1)..].Trim().TrimEnd('.');
    }

    private static string FirstLine(string? description, string[] prefixes) =>
        prefixes.Select(p => Line(description, p)).FirstOrDefault(v => v.Length > 0) ?? string.Empty;

    private static string Keywords(ExportItem item)
    {
        // Thésaurus d'abord : il tient compte des renommages et des fusions, et des mots-clés de Lightroom.
        if (item.Keywords.Count > 0) return string.Join(", ", item.Keywords);
        var fromAi = FirstLine(item.Photo.Description, KeywordPrefixes);
        // Sans mots-clés de l'IA : ceux de l'IPTC (Lightroom les écrit dans les JPEG exportés).
        return fromAi.Length > 0 ? fromAi : item.Tag("Keywords").Replace(";", ", ", StringComparison.Ordinal);
    }

    private static string Gps(ExportItem item) => item.Photo is { Latitude: { } lat, Longitude: { } lon }
        ? string.Create(CultureInfo.InvariantCulture, $"{lat:0.######}, {lon:0.######}")
        : string.Empty;

    private static string Chat(ExportItem item) => string.Join("\n\n", item.ChatAnswers.Select(a =>
    {
        var source = string.Join(", ", new[] { a.Model ?? string.Empty, a.CreatedUtc.ToLocalTime().ToString(L.IsEnglish ? "yyyy-MM-dd" : "dd/MM/yyyy", CultureInfo.InvariantCulture) }
            .Where(s => s.Length > 0));
        return $"{a.Title} ({source}) : {a.Content.Trim()}";
    }));

    private static string Rating(ExportItem item)
    {
        var text = item.Tag("Rating");
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var stars) && stars is > 0 and <= 5
            ? new string('★', stars) + new string('☆', 5 - stars)
            : string.Empty;
    }

    internal static string FormatSize(long bytes) => bytes switch
    {
        <= 0 => string.Empty,
        < 1024 * 1024 => L.F("{0:0} Ko", bytes / 1024.0),
        < 1024L * 1024 * 1024 => L.F("{0:0.0} Mo", bytes / 1024.0 / 1024),
        _ => L.F("{0:0.00} Go", bytes / 1024.0 / 1024 / 1024),
    };
}
