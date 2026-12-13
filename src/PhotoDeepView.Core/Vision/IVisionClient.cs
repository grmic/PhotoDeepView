using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Vision;

/// <summary>Un message d'une conversation avec le modèle.</summary>
/// <param name="Role">« system », « user » ou « assistant ».</param>
public sealed record ChatTurn(string Role, string Content)
{
    public static ChatTurn User(string content) => new("user", content);
    public static ChatTurn Assistant(string content) => new("assistant", content);
    public static ChatTurn System(string content) => new("system", content);
}

/// <summary>Converse avec un modèle vision au sujet d'une image.</summary>
public interface IVisionClient
{
    /// <summary>
    /// Envoie la conversation et renvoie la réponse du modèle.
    /// L'image est jointe au premier message de l'utilisateur (aucune image si null : question sur du texte seul).
    /// </summary>
    Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default);

    /// <summary>
    /// Même chose avec des contraintes sur la réponse (longueur maximale, format JSON imposé…). Les clients qui ne
    /// savent pas les appliquer les ignorent.
    /// </summary>
    Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options,
        CancellationToken cancellationToken = default) =>
        ChatAsync(image, turns, cancellationToken);
}

/// <summary>Contraintes sur la réponse du modèle.</summary>
/// <param name="MaxTokens">Longueur maximale de la réponse (en jetons) : empêche un modèle de répéter sans fin.</param>
/// <param name="Temperature">Température d'échantillonnage (basse = réponse plus stable).</param>
/// <param name="RepeatPenalty">Pénalité de répétition (1 = aucune).</param>
/// <param name="JsonSchema">Schéma JSON imposé à la réponse, si le serveur sait le faire.</param>
/// <param name="SchemaName">Nom du schéma (API compatible OpenAI).</param>
public sealed record ChatOptions(int? MaxTokens = null, double? Temperature = null, double? RepeatPenalty = null,
    System.Text.Json.Nodes.JsonObject? JsonSchema = null, string SchemaName = "reponse");

public static class VisionClientExtensions
{
    /// <summary>Description d'une image en une seule question.</summary>
    public static Task<string> DescribeAsync(this IVisionClient client, PreparedImage image, string prompt,
        CancellationToken cancellationToken = default) =>
        client.ChatAsync(image, [ChatTurn.User(prompt)], cancellationToken);

    /// <summary>Une question sur une image, avec des contraintes sur la réponse.</summary>
    public static Task<string> DescribeAsync(this IVisionClient client, PreparedImage image, string prompt, ChatOptions options,
        CancellationToken cancellationToken = default) =>
        client.ChatAsync(image, [ChatTurn.User(prompt)], options, cancellationToken);

    /// <summary>Question sur du texte seul, sans image (ex. reclasser des résultats de recherche).</summary>
    public static Task<string> AskTextAsync(this IVisionClient client, string prompt, CancellationToken cancellationToken = default) =>
        client.ChatAsync(null, [ChatTurn.User(prompt)], cancellationToken);
}
