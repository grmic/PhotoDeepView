using System.Text.RegularExpressions;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Vérification visuelle (option) : le modèle vision regarde chacune des meilleures photos et dit si elle
/// correspond vraiment à la demande, par son sujet principal et pas seulement par un élément du décor.
/// Plus fiable que la relecture des descriptions, mais une question au modèle par photo : plus lent.
/// </summary>
public static partial class VisualReranker
{
    public const int MaxCandidates = 12;

    public static string BuildPrompt(string query, QueryPlan? plan)
    {
        var prompt = "Un utilisateur cherche dans sa photothèque : « " + query.Trim() + " ».\n";
        if (plan?.Subject is { } subject)
        {
            prompt += "Le sujet principal recherché est : « " + subject + " ».\n";
        }
        if (plan is { Exclusions.Count: > 0 })
        {
            prompt += "La photo ne doit pas montrer : " + string.Join(", ", plan.Exclusions) + ".\n";
        }
        return prompt
            + "Regarde cette photo. Correspond-elle vraiment à cette recherche ? Le sujet principal de la photo doit correspondre : "
            + "un élément seulement présent dans le décor ou l'arrière-plan ne suffit pas (un randonneur devant un ciel nuageux "
            + "n'est pas une photo du ciel). Tous les critères de la recherche doivent être remplis.\n"
            + "Réponds uniquement par OUI ou par NON.";
    }

    /// <summary>Vrai pour oui, faux pour non, null si la réponse est illisible.</summary>
    public static bool? ParseAnswer(string answer)
    {
        var text = ThinkBlock().Replace(answer, string.Empty).Trim().TrimStart('*', '_', '"', '«', ' ').ToLowerInvariant();
        if (text.StartsWith("oui", StringComparison.Ordinal) || text.StartsWith("yes", StringComparison.Ordinal))
        {
            return true;
        }
        if (text.StartsWith("non", StringComparison.Ordinal) || text.StartsWith("no", StringComparison.Ordinal))
        {
            return false;
        }
        return null;
    }

    /// <summary>
    /// Avis du modèle pour chaque candidat (dans l'ordre reçu, au plus <see cref="MaxCandidates"/>) :
    /// vrai, faux, ou null si l'image n'a pas pu être lue ou la réponse comprise.
    /// </summary>
    public static async Task<IReadOnlyList<(long Id, bool? Match)>> CheckAsync(IVisionClient client, IImagePreparer preparer,
        string query, QueryPlan? plan, IReadOnlyList<(long Id, string Path)> candidates, IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var prompt = BuildPrompt(query, plan);
        var results = new List<(long, bool?)>();
        foreach (var (id, path) in candidates.Take(MaxCandidates))
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool? match = null;
            if (File.Exists(path) && preparer.CanPrepare(path))
            {
                try
                {
                    var image = await preparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
                    match = ParseAnswer(await client.DescribeAsync(image, prompt, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    match = null;
                }
            }
            results.Add((id, match));
            progress?.Report(results.Count);
        }
        return results;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
