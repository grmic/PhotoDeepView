namespace PhotoDeepView.Core.Search;

/// <summary>
/// Expressions figées et synonymes courants en photographie, pour la partie « mots-clés » de la recherche.
/// « gros plan » est cherché comme une expression (et pas « plan » seul, présent dans « premier plan ») ;
/// « visage » trouve aussi « portrait ».
/// </summary>
public static class FrenchLexicon
{
    /// <summary>Expressions à chercher telles quelles (mots séparés par des espaces, sans accents obligatoires).</summary>
    public static readonly IReadOnlyList<string> Expressions =
    [
        "gros plan", "très gros plan", "plan serré", "plan large", "premier plan", "second plan", "arrière plan", "arrière-plan",
        "noir et blanc", "coucher de soleil", "coucher du soleil", "lever de soleil", "lever du soleil", "bord de mer",
        "de dos", "de face", "de profil", "en pied", "contre-jour", "pose longue", "ciel étoilé", "voie lactée",
    ];

    private static readonly Dictionary<string, string[]> Synonyms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["visage"] = ["portrait", "figure", "traits"],
        ["portrait"] = ["visage"],
        // Cadrage : « visage » n'en est pas un synonyme (un visage peut être petit dans un plan large).
        ["gros plan"] = ["plan serré", "très gros plan", "portrait serré", "close-up", "plan rapproché"],
        ["plan serré"] = ["gros plan", "portrait serré", "plan rapproché"],
        ["plan large"] = ["vue d'ensemble", "plan d'ensemble", "plan général"],
        ["noir et blanc"] = ["monochrome", "n&b"],
        ["monochrome"] = ["noir et blanc"],
        ["paysage"] = ["panorama", "vue"],
        ["panorama"] = ["paysage"],
        ["enfant"] = ["fille", "garçon", "bébé", "fillette"],
        ["bébé"] = ["nourrisson", "enfant"],
        ["chien"] = ["chiot"],
        ["chat"] = ["chaton"],
        ["mer"] = ["océan", "plage", "vagues"],
        ["océan"] = ["mer"],
        ["montagne"] = ["sommet", "alpes", "falaise"],
        ["ville"] = ["urbain", "rue", "immeubles"],
        ["nuit"] = ["nocturne"],
        ["nocturne"] = ["nuit"],
        ["voiture"] = ["automobile", "auto"],
        ["fleur"] = ["fleurs", "bouquet"],
        ["coucher de soleil"] = ["crépuscule", "soleil couchant"],
        ["lever de soleil"] = ["aube", "aurore", "soleil levant"],
        // Corps et personnes (analyse détaillée du contenu) : mots du quotidien et mots du modèle.
        ["sein"] = ["poitrine", "buste"],
        ["poitrine"] = ["sein", "buste"],
        ["buste"] = ["poitrine", "sein"],
        ["yeux"] = ["regard", "œil", "oeil"],
        ["œil"] = ["yeux", "regard"],
        ["passant"] = ["piéton", "promeneur"],
        ["piéton"] = ["passant"],
        ["nu"] = ["nudité", "dénudé"],
        ["nudité"] = ["nu", "nue"],
    };

    /// <summary>
    /// Critères de la question : chaque expression ou mot significatif, avec ses formes et synonymes.
    /// Une photo est d'autant mieux classée qu'elle remplit de critères (« visage » ET « gros plan »).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<string>> Concepts(string query)
    {
        var (expressions, words, _) = Terms(query);
        var concepts = new List<IReadOnlyList<string>>();
        static IEnumerable<string> Expand(IEnumerable<string> terms) =>
            terms.SelectMany(t => t.Contains(' ', StringComparison.Ordinal) ? [t] : FrenchStopWords.Forms(t));
        foreach (var e in expressions)
        {
            concepts.Add([e, .. Expand(Synonyms.TryGetValue(e, out var s) ? s : [])]);
        }
        foreach (var w in words)
        {
            var syn = Synonyms.TryGetValue(w, out var s1) ? s1 : Synonyms.TryGetValue(FrenchStopWords.Stem(w), out var s2) ? s2 : [];
            concepts.Add([.. FrenchStopWords.Forms(w), .. Expand(syn)]);
        }
        return concepts;
    }

    /// <summary>
    /// Termes de recherche d'une question : expressions reconnues (gardées entières), mots restants,
    /// et leurs synonymes. Les mots d'une expression ne sont pas cherchés seuls.
    /// </summary>
    public static (IReadOnlyList<string> Expressions, IReadOnlyList<string> Words, IReadOnlyList<string> Synonyms) Terms(string query)
    {
        var text = " " + string.Join(' ', query.ToLowerInvariant()
            .Split((char[])[' ', '\t', '\n', ',', ';', '.', ':', '!', '?', '"', '«', '»', '(', ')'], StringSplitOptions.RemoveEmptyEntries)) + " ";
        var found = new List<string>();
        foreach (var e in Expressions.OrderByDescending(e => e.Length))
        {
            var needle = " " + e + " ";
            if (text.Contains(needle, StringComparison.Ordinal))
            {
                found.Add(e);
                text = text.Replace(needle, " ", StringComparison.Ordinal);
            }
        }

        var words = FrenchStopWords.Significant(text);
        var synonyms = found.Concat(words)
            .SelectMany(t => Synonyms.TryGetValue(t, out var s) ? s : [])
            .Concat(words.SelectMany(w => Synonyms.TryGetValue(FrenchStopWords.Stem(w), out var s) ? s : []))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(s => !found.Contains(s) && !words.Contains(s, StringComparer.OrdinalIgnoreCase))
            .ToList();
        return (found, words, synonyms);
    }
}
