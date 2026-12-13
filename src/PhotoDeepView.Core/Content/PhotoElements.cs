using System.Globalization;
using System.Text;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Content;

/// <summary>Éléments visibles d'une catégorie (« Corps : visage, mains »).</summary>
public sealed record ElementGroup(string Category, IReadOnlyList<string> Items);

/// <summary>
/// Inventaire des éléments visibles d'une photo, par catégorie, établi par le modèle vision
/// (« analyse détaillée du contenu ») ou corrigé par l'utilisateur. Stocké en base sous forme de texte lisible,
/// une ligne par catégorie : c'est aussi ce que l'utilisateur modifie dans la fiche.
/// </summary>
/// <param name="Stamp">Repère de la dernière écriture, pour ne pas écraser une modification faite pendant une analyse.</param>
public sealed record PhotoElements(IReadOnlyList<ElementGroup> Groups, string? Model, DateTimeOffset? AnalyzedUtc, bool UserEdited,
    string? Stamp = null)
{
    public static readonly PhotoElements None = new([], null, null, false);

    /// <summary>Catégories demandées au modèle : clé JSON et libellé affiché.</summary>
    public static readonly IReadOnlyList<(string Key, string Label)> Categories =
    [
        ("personnes", "Personnes"),
        ("corps", "Corps"),
        ("vetements", "Vêtements et accessoires"),
        ("animaux", "Animaux"),
        ("objets", "Objets"),
        ("nature", "Nature et ciel"),
        ("lieu", "Lieu et architecture"),
        ("vehicules", "Véhicules"),
        ("autres", "Autres"),
    ];

    /// <summary>Raison du dernier échec de l'analyse détaillée (réponse illisible…), ou null.</summary>
    public string? Error { get; init; }

    public bool IsEmpty => Groups.All(g => g.Items.Count == 0);

    /// <summary>Tous les éléments, sans les catégories.</summary>
    public IEnumerable<string> AllItems => Groups.SelectMany(g => g.Items);

    /// <summary>Texte lisible et modifiable : « Catégorie : a, b, c », une ligne par catégorie non vide.</summary>
    public static string Format(IEnumerable<ElementGroup> groups) => Format(groups, translate: false);

    /// <summary>Comme <see cref="Format(IEnumerable{ElementGroup})"/>, catégories dans la langue de l'interface (fiche, exports).</summary>
    public static string FormatForDisplay(IEnumerable<ElementGroup> groups) => Format(groups, translate: true);

    private static string Format(IEnumerable<ElementGroup> groups, bool translate)
    {
        var sb = new StringBuilder();
        foreach (var g in groups.Where(g => g.Items.Count > 0))
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(translate ? L.T(g.Category) : g.Category).Append(translate ? L.T(" : ") : " : ").Append(string.Join(", ", g.Items));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Lit le texte modifié par l'utilisateur. Une ligne sans « : » va dans « Autres » ; les doublons sont retirés.
    /// </summary>
    public static IReadOnlyList<ElementGroup> Parse(string? text)
    {
        var groups = new List<(string Category, List<string> Items)>();
        foreach (var raw in (text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = raw.IndexOf(':', StringComparison.Ordinal);
            var category = Canonical(colon > 0 ? raw[..colon].Trim() : "Autres");
            var items = (colon > 0 ? raw[(colon + 1)..] : raw)
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(i => i.Length > 0);
            var existing = groups.FirstOrDefault(g => string.Equals(g.Category, category, StringComparison.OrdinalIgnoreCase));
            if (existing.Items is null)
            {
                existing = (category, []);
                groups.Add(existing);
            }
            foreach (var item in items)
            {
                if (!existing.Items.Contains(item, StringComparer.OrdinalIgnoreCase)) existing.Items.Add(item);
            }
        }
        return groups.Where(g => g.Items.Count > 0).Select(g => new ElementGroup(g.Category, g.Items)).ToList();
    }

    /// <summary>Ramène une catégorie connue, en français ou dans la langue de l'interface, à son libellé enregistré.</summary>
    private static string Canonical(string category)
    {
        var known = Categories.FirstOrDefault(c => string.Equals(c.Label, category, StringComparison.OrdinalIgnoreCase)
            || string.Equals(L.T(c.Label), category, StringComparison.OrdinalIgnoreCase)
            || string.Equals(English.Texts.GetValueOrDefault(c.Label), category, StringComparison.OrdinalIgnoreCase));
        return known.Label ?? category;
    }

    /// <summary>Libellé affiché d'une clé de catégorie (« corps » → « Corps »), ou la clé avec une majuscule.</summary>
    public static string LabelOf(string key)
    {
        var known = Categories.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
        if (known.Label is not null) return known.Label;
        return key.Length == 0 ? key : char.ToUpper(key[0], CultureInfo.CurrentCulture) + key[1..];
    }
}
