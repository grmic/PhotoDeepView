using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.Core.Keywords;

/// <summary>Origine d'un mot-clé sur une photo.</summary>
public enum KeywordSource
{
    /// <summary>Ligne « Mots-clés : » de la description de l'IA (ou corrigée à la main).</summary>
    Description = 0,

    /// <summary>Mots-clés IPTC/XMP du fichier (Lightroom les y écrit à l'export).</summary>
    Metadata = 1,

    /// <summary>Mots-clés du catalogue Lightroom, avec leur hiérarchie.</summary>
    Lightroom = 2,

    /// <summary>Ajouté par l'utilisateur dans PhotoDeepView.</summary>
    User = 3,
}

/// <summary>Lit les mots-clés d'une photo dans sa description et ses métadonnées. Un mot-clé est un chemin : « Lieux|Suisse|Lavaux ».</summary>
public static class KeywordParser
{
    public const char Separator = '|';
    private const int MaxLength = 80;

    /// <summary>Mots-clés de la ligne « Mots-clés : » de la description (sans hiérarchie).</summary>
    public static IReadOnlyList<string[]> FromDescription(string? description) =>
        Split(SemanticText.KeywordsOf(description), [',', ';']).Select(k => new[] { k }).ToList();

    /// <summary>
    /// Mots-clés des métadonnées : chemins hiérarchiques XMP (lr:hierarchicalSubject) d'abord, puis les mots-clés à plat
    /// (IPTC Keywords, XMP dc:subject) qui ne sont pas déjà l'un des niveaux de ces chemins.
    /// </summary>
    public static IReadOnlyList<string[]> FromMetadata(IEnumerable<MetadataEntry> entries)
    {
        var list = entries.ToList();
        var paths = list.Where(e => string.Equals(e.Tag, "lr:hierarchicalSubject", StringComparison.OrdinalIgnoreCase))
            .SelectMany(e => Split(e.Value, [';']))
            .Select(p => p.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(p => p.Length > 0 && p.All(s => s.Length <= MaxLength))
            .ToList();
        var inPaths = paths.SelectMany(p => p).Select(Fold).ToHashSet();
        var flat = list.Where(e => e.Tag is "Keywords" or "dc:subject")
            .SelectMany(e => Split(e.Value, [';']))
            .Where(k => !inPaths.Contains(Fold(k)))
            .Select(k => new[] { k });
        return Distinct(paths.Concat(flat));
    }

    /// <summary>Forme de comparaison : minuscules, sans accents, espaces réduits.</summary>
    public static string Fold(string text) =>
        string.Join(' ', Storage.PhotoDatabase.FoldText(text).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Clé d'un chemin (« lieux|suisse|lavaux »).</summary>
    public static string Key(IEnumerable<string> path) => string.Join(Separator, path.Select(Fold));

    private static IEnumerable<string> Split(string? text, char[] separators) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split(separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(k => k.Trim().TrimEnd('.').Trim('"', '«', '»', '“', '”').Trim())
                .Where(k => k.Length > 0 && k.Length <= MaxLength);

    private static IReadOnlyList<string[]> Distinct(IEnumerable<string[]> paths)
    {
        var seen = new HashSet<string>();
        return paths.Where(p => seen.Add(Key(p))).ToList();
    }
}
