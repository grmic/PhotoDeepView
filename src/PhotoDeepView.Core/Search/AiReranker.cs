using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Affine le classement des meilleurs résultats : le modèle d'IA lit la question et les descriptions
/// candidates, et dit lesquelles correspondent vraiment, dans l'ordre.
/// </summary>
public static partial class AiReranker
{
    public const int MaxCandidates = 25;
    private const int MaxTextLength = 500;

    public static string BuildPrompt(string query, IReadOnlyList<string> texts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Un utilisateur cherche une photo dans sa photothèque avec cette description :");
        sb.Append("« ").Append(query.Trim()).AppendLine(" »");
        sb.AppendLine();
        sb.AppendLine("Voici les descriptions des photos candidates, numérotées :");
        for (var i = 0; i < texts.Count; i++)
        {
            var t = texts[i].ReplaceLineEndings(" ").Trim();
            if (t.Length > MaxTextLength) t = t[..MaxTextLength] + "…";
            sb.Append('[').Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append("] ").AppendLine(t);
        }
        sb.AppendLine();
        sb.AppendLine("Une photo ne correspond que si elle remplit TOUS les critères de la recherche : sujet, cadrage (gros plan, "
                    + "plan large…), position, couleur, lieu, moment… Par exemple, pour « visage en gros plan », une personne "
                    + "entière en plan large ne correspond pas, même si son visage est mentionné. Le sujet principal de la photo "
                    + "doit correspondre : pour « photographies du ciel », un randonneur devant un ciel nuageux ne correspond pas.");
        sb.AppendLine("Réponds uniquement par un tableau JSON des numéros des photos qui correspondent vraiment à la recherche, "
                    + "de la plus pertinente à la moins pertinente, par exemple [3, 1]. Écarte celles qui ne correspondent pas. "
                    + "Si aucune ne correspond, réponds [].");
        return sb.ToString();
    }

    /// <summary>Numéros (à partir de 1) lus dans la réponse du modèle, valides et sans doublon.</summary>
    public static IReadOnlyList<int> ParseAnswer(string answer, int count)
    {
        var text = ThinkBlock().Replace(answer, string.Empty);
        var arrays = JsonIntArray().Matches(text);
        if (arrays.Count == 0)
        {
            throw new InvalidOperationException("Le modèle n'a pas répondu par une liste de numéros.");
        }
        return NumberPattern().Matches(arrays[^1].Value)
            .Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture))
            .Where(n => n >= 1 && n <= count)
            .Distinct()
            .ToList();
    }

    /// <summary>Identifiants des candidats jugés pertinents, du plus au moins pertinent.</summary>
    public static async Task<IReadOnlyList<long>> RerankAsync(IVisionClient client, string query,
        IReadOnlyList<(long Id, string Text)> candidates, CancellationToken cancellationToken = default)
    {
        if (candidates.Count == 0)
        {
            return [];
        }
        var answer = await client.AskTextAsync(BuildPrompt(query, candidates.Select(c => c.Text).ToList()), cancellationToken)
            .ConfigureAwait(false);
        return ParseAnswer(answer, candidates.Count).Select(n => candidates[n - 1].Id).ToList();
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"\[[\d,\s]*\]")]
    private static partial Regex JsonIntArray();

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumberPattern();
}
