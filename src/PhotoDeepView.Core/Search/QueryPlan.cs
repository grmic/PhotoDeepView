using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Ce que l'utilisateur cherche, en critères : le sujet principal (« ciel »), les critères exigés,
/// les exclusions (« sans personne ») et le cadrage. Construit par le modèle d'IA (<see cref="QueryInterpreter"/>)
/// ou, à défaut, par les règles de l'application.
/// </summary>
/// <param name="SearchText">Texte comparé aux fiches par le sens (la demande sans formule de politesse).</param>
/// <param name="Subject">Sujet principal recherché, ou null s'il n'est pas identifié.</param>
/// <param name="Criteria">Critères que la photo doit remplir, en mots courts (« femme », « nue »).</param>
/// <param name="Exclusions">Ce que la photo ne doit pas montrer.</param>
/// <param name="Framing">Cadrage demandé (« gros plan »), ou null.</param>
/// <param name="FromAi">Vrai si le modèle d'IA a interprété la demande.</param>
public sealed record QueryPlan(
    string SearchText, string? Subject, IReadOnlyList<string> Criteria, IReadOnlyList<string> Exclusions, string? Framing,
    bool FromAi = false)
{
    /// <summary>Critères sous forme de phrase, pour la recherche par mots-clés (cadrage compris).</summary>
    public string CriteriaText => string.Join(' ', Framing is null ? Criteria : [.. Criteria, Framing]);

    /// <summary>Interprétation par les règles de l'application (sans IA).</summary>
    public static QueryPlan FromRules(string query)
    {
        var text = FrenchStopWords.StripRequest(query).Trim();
        return new QueryPlan(text, null, [text], [], null);
    }
}

/// <summary>
/// Le modèle d'IA (texte seul) lit la demande et la transforme en critères structurés, en JSON.
/// En cas d'échec (serveur absent, réponse illisible), la recherche garde les règles de l'application.
/// </summary>
public static partial class QueryInterpreter
{
    public static string BuildPrompt(string query) =>
        "Un utilisateur cherche des photos dans sa photothèque. Analyse sa demande et réponds uniquement par un objet JSON, "
        + "sans texte autour, avec ces champs :\n"
        + "- \"sujet\" : le sujet principal recherché, en 1 à 4 mots (ce sur quoi la photo doit porter), ou null ;\n"
        + "- \"criteres\" : la liste des critères que la photo doit remplir, chacun en 1 à 3 mots, sans les mots de la demande "
        + "elle-même (« photo », « je cherche », « montre-moi ») ;\n"
        + "- \"exclusions\" : ce que la photo ne doit pas montrer, si la demande le dit (« sans personne » → [\"personne\"]), sinon [] ;\n"
        + "- \"cadrage\" : le cadrage demandé (« gros plan », « plan large »…), ou null ;\n"
        + "- \"reformulation\" : la demande réécrite comme une courte description de la photo cherchée, en français.\n"
        + "Exemple : « photographies du ciel » → {\"sujet\":\"ciel\",\"criteres\":[\"ciel\"],\"exclusions\":[],\"cadrage\":null,"
        + "\"reformulation\":\"le ciel, sujet principal de la photo\"}.\n"
        + "Exemple : « une femme nue de dos, sans visage visible » → {\"sujet\":\"femme nue\",\"criteres\":[\"femme\",\"nue\",\"de dos\"],"
        + "\"exclusions\":[\"visage\"],\"cadrage\":null,\"reformulation\":\"une femme nue vue de dos\"}.\n"
        + "Demande : « " + query.Trim() + " »";

    /// <summary>Lit la réponse du modèle ; null si elle est inutilisable.</summary>
    public static QueryPlan? ParseAnswer(string answer, string query)
    {
        var text = ThinkBlock().Replace(answer, string.Empty);
        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }
        try
        {
            if (JsonNode.Parse(text[start..(end + 1)]) is not JsonObject json)
            {
                return null;
            }
            var criteria = Strings(json["criteres"] ?? json["criteria"]);
            var subject = Clean(json["sujet"] ?? json["subject"]);
            if (criteria.Count == 0 && subject is null)
            {
                return null;
            }
            if (criteria.Count == 0 && subject is not null)
            {
                criteria = [subject];
            }
            var rewrite = Clean(json["reformulation"] ?? json["rewrite"]) ?? FrenchStopWords.StripRequest(query).Trim();
            return new QueryPlan(rewrite, subject, criteria, Strings(json["exclusions"]), Clean(json["cadrage"] ?? json["framing"]),
                FromAi: true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Interprète la demande avec le modèle ; null en cas d'échec (la recherche garde alors les règles).</summary>
    public static async Task<QueryPlan?> InterpretAsync(IVisionClient client, string query, CancellationToken cancellationToken = default)
    {
        var answer = await client.AskTextAsync(BuildPrompt(query), cancellationToken).ConfigureAwait(false);
        return ParseAnswer(answer, query);
    }

    private static List<string> Strings(JsonNode? node) =>
        node is JsonArray array
            ? array.Select(Clean).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToList()
            : Clean(node) is { } single ? [single] : [];

    private static string? Clean(JsonNode? node)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var s))
        {
            return null;
        }
        s = s.Trim().Trim('"', '«', '»', ' ', '.');
        return s.Length == 0 || s.Equals("null", StringComparison.OrdinalIgnoreCase) || s.Length > 80 ? null : s;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
