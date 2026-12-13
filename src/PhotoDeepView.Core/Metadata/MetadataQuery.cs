using System.Globalization;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Metadata;

/// <summary>Colonne de tri du tableau des métadonnées.</summary>
public enum MetadataSortColumn
{
    Directory,
    Tag,
    Value,
}

/// <summary>Filtre et trie les métadonnées d'une fiche, sans toucher à la base.</summary>
public static class MetadataQuery
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    private const CompareOptions SortOptions =
        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.NumericOrdering;

    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    /// <summary>Liste des groupes présents, triés, pour le filtre par groupe.</summary>
    public static IReadOnlyList<string> Groups(IEnumerable<MetadataEntry> entries) =>
        entries.Select(e => e.Directory)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(Comparer<string>.Create((a, b) => Compare.Compare(a, b, SortOptions)))
            .ToList();

    /// <summary>
    /// Garde les balises dont le groupe vaut <paramref name="group"/> (si fourni) et qui contiennent
    /// chaque mot de <paramref name="text"/> dans le groupe, la balise ou la valeur
    /// (casse et accents ignorés), puis trie selon la colonne demandée.
    /// </summary>
    public static IReadOnlyList<MetadataEntry> Apply(
        IEnumerable<MetadataEntry> entries,
        string? text,
        string? group,
        MetadataSortColumn sortColumn,
        bool descending)
    {
        var words = (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        var filtered = entries.Where(e =>
            (string.IsNullOrEmpty(group) || string.Equals(e.Directory, group, StringComparison.OrdinalIgnoreCase))
            && words.All(w => Contains(e.Directory, w) || Contains(e.Tag, w) || Contains(e.Value, w)));

        Func<MetadataEntry, string> key = sortColumn switch
        {
            MetadataSortColumn.Tag => e => e.Tag,
            MetadataSortColumn.Value => e => e.Value ?? string.Empty,
            _ => e => e.Directory,
        };
        var comparer = Comparer<string>.Create((a, b) => Compare.Compare(a, b, SortOptions));

        var ordered = descending ? filtered.OrderByDescending(key, comparer) : filtered.OrderBy(key, comparer);
        // Ordre secondaire stable : groupe puis balise.
        return ordered.ThenBy(e => e.Directory, comparer).ThenBy(e => e.Tag, comparer).ToList();
    }

    private static bool Contains(string? source, string word) =>
        source is not null && Compare.IndexOf(source, word, SearchOptions) >= 0;
}
