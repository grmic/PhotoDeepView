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
        "toute", "toutes", "photo", "photos", "photographie", "photographies", "cliché", "clichés", "image", "images", "voit", "vois", "on", "il", "y", "the", "a", "an", "of", "with",
        // Mots de la demande elle-même, pas de la photo cherchée.
        "cherche", "cherches", "chercher", "recherche", "rechercher", "trouve", "trouver", "retrouve", "retrouver",
        "montre", "montrer", "affiche", "afficher", "veux", "voudrais", "aimerais", "moi", "quelque", "chose", "genre",
        "celle", "celles", "celui", "ceux", "là", "ici", "comme", "représente", "représentant", "montrant", "où", "voir",
    };

    private static readonly System.Text.RegularExpressions.Regex RequestPrefix = new(
        @"^\s*(?:(?:je|j')\s*)?(?:cherche|recherche|veux|voudrais|aimerais(?:\s+voir)?|trouve(?:-moi)?|retrouve(?:-moi)?|montre(?:-moi)?|affiche(?:-moi)?)\b\s*"
        + @"(?:(?:une?|des|la|le|les|l')\s*)?(?:(?:photos?|photographies?|images?|clichés?)\s*)?(?:(?:de|d'|du|des|avec|où|qui|montrant|représentant)\s*)?",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Retire la formule de demande en tête (« je cherche une photo de… », « montre-moi… ») :
    /// elle ne décrit pas la photo et brouille la comparaison de sens.
    /// </summary>
    public static string StripRequest(string query)
    {
        var stripped = RequestPrefix.Replace(query, string.Empty).Trim();
        return stripped.Length == 0 ? query.Trim() : stripped;
    }

    /// <summary>
    /// Racine simplifiée : retire la marque du féminin et du pluriel (« nue », « nus », « nues » → « nu » ;
    /// « rousses » → « rouss »). Les mots courts ne sont pas touchés.
    /// </summary>
    public static string Stem(string word)
    {
        var w = word.ToLowerInvariant();
        foreach (var suffix in (string[])["es", "s", "x", "e"])
        {
            if (w.Length - suffix.Length >= 2 && w.EndsWith(suffix, StringComparison.Ordinal))
            {
                return w[..^suffix.Length];
            }
        }
        return w;
    }

    /// <summary>Formes accordées d'un mot (masculin, féminin, pluriels) pour la recherche par mots-clés.</summary>
    public static IReadOnlyList<string> Forms(string word)
    {
        var stem = Stem(word);
        return new[] { word.ToLowerInvariant(), stem, stem + "e", stem + "s", stem + "es", stem + "x" }
            .Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Mots significatifs de la phrase (sans ponctuation ni mots vides).</summary>
    public static IReadOnlyList<string> Significant(string text) =>
        text.Split((char[])[' ', '\t', '\n', '\r', ',', ';', '.', ':', '!', '?', '\'', '’', '"', '«', '»', '(', ')', '-'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => w.Length > 1 && !Words.Contains(w))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
