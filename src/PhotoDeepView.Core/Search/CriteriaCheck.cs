using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Vérifie, dans le texte d'une fiche, les critères d'une question : chaque critère est-il présent,
/// et la fiche dit-elle le contraire ? Les tournures trompeuses sont ignorées : « pieds nus » ne veut pas
/// dire « nue », et une femme « vêtue d'une jupe » ne répond pas à « femme nue ».
/// </summary>
public static class CriteriaCheck
{
    /// <summary>Tournures où un mot de la question n'a pas son sens habituel (sans accents, en minuscules).</summary>
    private static readonly string[] MisleadingIdioms =
    [
        "pieds nus", "pieds-nus", "pied nu", "pieds nu", "nu pieds", "nu-pieds", "nus pieds", "tete nue", "tete nu", "nu tete", "nu-tete",
        "mains nues", "main nue", "a mains nues", "oeil nu", "a l'oeil nu", "bras nus", "jambes nues", "epaules nues",
        "mur nu", "murs nus", "arbres nus", "arbre nu", "branches nues", "sol nu", "roche nue", "ampoule nue",
    ];

    /// <summary>Critère de la question (par sa racine) → mots qui disent le contraire.</summary>
    private static readonly Dictionary<string, string[]> Opposites = new(StringComparer.Ordinal)
    {
        ["nu"] = ["vetu", "vetue", "vetus", "vetues", "habille", "habillee", "habilles", "habillees", "rhabille", "rhabillee"],
        ["denude"] = ["vetu", "vetue", "habille", "habillee"],
        ["seul"] = ["groupe", "foule"],
    };

    /// <summary>Résultat pour une fiche : critères remplis, et vrai si la fiche contredit un critère absent.</summary>
    public readonly record struct Verdict(int Covered, int Concepts, bool Contradicted)
    {
        public bool All => Concepts > 0 && Covered == Concepts;
    }

    public static Verdict Evaluate(string query, string text)
    {
        var concepts = FrenchLexicon.Concepts(query);
        var clean = " " + WithoutIdioms(Normalize(text)) + " ";
        var covered = 0;
        var contradicted = false;
        foreach (var concept in concepts)
        {
            if (concept.Any(t => ContainsWord(clean, Normalize(t))))
            {
                covered++;
                continue;
            }
            var root = FrenchStopWords.Stem(Normalize(concept[0]));
            if (Opposites.TryGetValue(root, out var opposites) && opposites.Any(o => ContainsWord(clean, o)))
            {
                contradicted = true;
            }
        }
        return new Verdict(covered, concepts.Count, contradicted);
    }

    /// <summary>Minuscules, sans accents, apostrophes typographiques remplacées, ponctuation en espaces.</summary>
    public static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Replace('’', '\'').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            sb.Append(char.IsLetterOrDigit(c) || c is '\'' or '-' ? c : ' ');
        }
        return Spaces.Replace(sb.ToString().Replace("œ", "oe", StringComparison.Ordinal), " ").Trim();
    }

    private static string WithoutIdioms(string text)
    {
        var t = " " + text + " ";
        foreach (var idiom in MisleadingIdioms.OrderByDescending(i => i.Length))
        {
            t = t.Replace(" " + idiom + " ", " ¤ ", StringComparison.Ordinal);
        }
        return t.Trim();
    }

    private static bool ContainsWord(string paddedText, string word) =>
        word.Length > 0 && (paddedText.Contains(" " + word + " ", StringComparison.Ordinal)
                            || paddedText.Contains("'" + word + " ", StringComparison.Ordinal));

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
}
