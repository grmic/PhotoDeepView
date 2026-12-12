namespace PhotoDeepView.Core.Search;

/// <summary>Mots vides ignorés dans la partie « mots-clés » d'une recherche en langage naturel.</summary>
public static class FrenchStopWords
{
    private static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        "le", "la", "les", "un", "une", "des", "du", "de", "d", "l", "au", "aux", "et", "ou", "mais", "donc", "or", "ni", "car",
        "ce", "cet", "cette", "ces", "c", "ça", "cela", "est", "sont", "était", "être", "a", "ai", "as", "ont", "avait", "avoir",
        "il", "elle", "ils", "elles", "on", "je", "j", "tu", "nous", "vous", "me", "te", "se", "s", "y", "en", "ne", "pas", "plus",
        "qui", "que", "qu", "quoi", "dont", "où", "avec", "sans", "sur", "sous", "dans", "par", "pour", "vers", "chez", "entre",
        "son", "sa", "ses", "mon", "ma", "mes", "ton", "ta", "tes", "leur", "leurs", "très", "trop", "peu", "tout", "tous",
        "toute", "toutes", "photo", "photos", "image", "images", "voit", "vois", "on", "il", "y", "the", "a", "an", "of", "with",
    };

    /// <summary>Mots significatifs de la phrase (sans ponctuation ni mots vides).</summary>
    public static IReadOnlyList<string> Significant(string text) =>
        text.Split((char[])[' ', '\t', '\n', '\r', ',', ';', '.', ':', '!', '?', '\'', '’', '"', '«', '»', '(', ')', '-'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length > 1 && !Words.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
