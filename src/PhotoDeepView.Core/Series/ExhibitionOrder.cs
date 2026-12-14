using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Similarity;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Series;

/// <summary>Ce qu'il faut savoir d'une photo d'une série pour proposer un ordre.</summary>
public sealed record OrderPhoto(long Id, string FileName, string? Description, IReadOnlyList<string> Keywords, float[]? Signature,
    DateTimeOffset? TakenAt);

/// <summary>Un ordre proposé, avec son explication (vide pour l'ordre calculé sur l'ordinateur).</summary>
public sealed record OrderProposal(IReadOnlyList<long> PhotoIds, string Explanation, bool FromAi);

/// <summary>
/// Propose un ordre d'accrochage pour une série : par le modèle (récit, rythme, à partir des descriptions), ou sur
/// l'ordinateur, par transitions visuelles douces. Rien n'est appliqué ici : l'utilisateur regarde, puis valide.
/// </summary>
public static partial class ExhibitionOrder
{
    /// <summary>Au-delà, le modèle reçoit des descriptions trop longues pour un ordre fiable.</summary>
    public const int MaxPhotosForAi = 60;

    /// <summary>
    /// Transitions visuelles : chaque photo est suivie de celle qui lui ressemble le plus (couleurs, lumière, composition)
    /// parmi les restantes, en partant de la première photo de l'ordre actuel.
    /// </summary>
    public static OrderProposal VisualFlow(IReadOnlyList<OrderPhoto> photos)
    {
        if (photos.Count <= 2) return new OrderProposal(photos.Select(p => p.Id).ToList(), string.Empty, false);
        var withSignature = photos.Where(p => p.Signature is { Length: ImageSignature.Length }).ToList();
        var order = new List<OrderPhoto>();
        var remaining = withSignature.ToList();
        var current = remaining.FirstOrDefault();
        while (current is not null)
        {
            order.Add(current);
            remaining.Remove(current);
            var from = current;
            current = remaining.MaxBy(p => ImageSignature.Score(ImageSignature.Compare(from.Signature, p.Signature), null, SimilarityMode.Overall));
        }
        // Les photos sans signature visuelle gardent leur place relative, à la fin.
        order.AddRange(photos.Where(p => !withSignature.Contains(p)));
        return new OrderProposal(order.Select(p => p.Id).ToList(), string.Empty, false);
    }

    public static JsonObject Schema { get; } = new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["ordre"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" } },
            ["explication"] = new JsonObject { ["type"] = "string" },
        },
        ["required"] = new JsonArray("ordre", "explication"),
    };

    public static string BuildPrompt(IReadOnlyList<OrderPhoto> photos, string languageCode, string? seriesNote, string? instructions)
    {
        var french = languageCode.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        var language = french ? "français" : PromptBuilder.LanguageName(languageCode);
        var lines = photos.Select((p, i) =>
        {
            var text = Summary(p.Description);
            var keywords = p.Keywords.Count > 0 ? " Mots-clés : " + string.Join(", ", p.Keywords.Take(10)) + "." : string.Empty;
            var date = p.TakenAt is { } t ? $" ({t:yyyy-MM-dd})" : string.Empty;
            return $"{i + 1}. {p.FileName}{date} : {text}{keywords}";
        });
        var prompt = $"""
            Tu es commissaire d'exposition. Voici {photos.Count} photographies d'une même série, numérotées. Propose l'ordre dans lequel les accrocher (ou les mettre en page dans un livre) pour qu'elles racontent quelque chose : une ouverture forte, un fil (lieu, moment, sujet, lumière), des transitions qui se répondent, du rythme (alterner plans larges et serrés, éviter deux images trop semblables côte à côte) et une fin qui conclut.
            Utilise chaque numéro une seule fois, et tous les numéros.
            Réponds uniquement en JSON : {"{"}"ordre": [numéros dans l'ordre], "explication": "trois à six phrases en {language} qui expliquent le fil choisi"{"}"}.

            Les photos :
            {string.Join("\n", lines)}
            """;
        if (!string.IsNullOrWhiteSpace(seriesNote)) prompt += "\n\nNote de la série : " + seriesNote.Trim();
        if (!string.IsNullOrWhiteSpace(instructions)) prompt += "\n\nConsignes du photographe (à respecter) : " + instructions.Trim();
        return prompt;
    }

    /// <summary>
    /// Lit la réponse du modèle. Les numéros inconnus ou répétés sont ignorés ; les photos oubliées sont ajoutées à la
    /// fin dans leur ordre actuel. Null si la réponse ne contient aucun ordre.
    /// </summary>
    public static OrderProposal? Parse(string answer, IReadOnlyList<OrderPhoto> photos)
    {
        var text = ThinkBlock().Replace(answer ?? string.Empty, string.Empty);
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            if (JsonNode.Parse(text[start..(end + 1)]) is not JsonObject json) return null;
            if ((json["ordre"] ?? json["order"]) is not JsonArray array) return null;
            var seen = new HashSet<int>();
            var order = new List<long>();
            foreach (var node in array)
            {
                int? n = node is JsonValue v && v.TryGetValue<int>(out var i) ? i
                    : node is JsonValue s && s.TryGetValue<string>(out var str) && int.TryParse(str.Trim(), out var j) ? j : null;
                if (n is not { } number || number < 1 || number > photos.Count || !seen.Add(number)) continue;
                order.Add(photos[number - 1].Id);
            }
            if (order.Count == 0) return null;
            order.AddRange(photos.Select(p => p.Id).Where(id => !order.Contains(id)));
            var explanation = (json["explication"] ?? json["explanation"]) is JsonValue e && e.TryGetValue<string>(out var x) ? x.Trim() : string.Empty;
            return new OrderProposal(order, explanation, true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Demande un ordre au modèle (texte seul : les descriptions suffisent et la demande reste rapide).</summary>
    public static async Task<OrderProposal> AskAsync(IVisionClient client, IReadOnlyList<OrderPhoto> photos, string languageCode,
        string? seriesNote, string? instructions, CancellationToken cancellationToken = default)
    {
        if (photos.Count > MaxPhotosForAi)
            throw new InvalidOperationException(Localization.L.F("Le modèle peut ordonner {0} photos au plus : divisez la série, ou utilisez les transitions visuelles.", MaxPhotosForAi));
        var options = new ChatOptions(MaxTokens: 1500, Temperature: 0.4, JsonSchema: Schema, SchemaName: "ordre_exposition");
        var answer = await client.ChatAsync(null, [ChatTurn.User(BuildPrompt(photos, languageCode, seriesNote, instructions))], options, cancellationToken)
            .ConfigureAwait(false);
        return Parse(answer, photos)
            ?? throw new InvalidDataException(Localization.L.T("Le modèle n'a pas renvoyé d'ordre exploitable. Réessayez, ou essayez un autre modèle."));
    }

    /// <summary>Début de la description, sans la ligne de mots-clés, limité à 300 caractères.</summary>
    private static string Summary(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return "(pas de description)";
        var lines = description.Split('\n').Select(l => l.Trim())
            .Where(l => l.Length > 0 && Search.SemanticText.KeywordsOf(l) is null);
        var text = string.Join(" ", lines);
        return text.Length <= 300 ? text : text[..300].TrimEnd() + "…";
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
