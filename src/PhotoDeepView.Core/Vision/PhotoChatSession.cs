using System.Text.RegularExpressions;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Vision;

/// <summary>
/// Conversation libre avec le modèle au sujet d'une photo indexée
/// (ex. « Donne-moi une critique artistique de cette image »).
/// Rien n'est écrit dans la base : c'est l'utilisateur qui décide d'enregistrer une réponse.
/// </summary>
public sealed partial class PhotoChatSession(IVisionClient client, IImagePreparer preparer, PhotoRecord photo, string? chatPrompt = null)
{
    private readonly List<ChatTurn> _turns = [];
    private PreparedImage? _image;

    public PhotoRecord Photo { get; } = photo;
    public IReadOnlyList<ChatTurn> Turns => _turns;

    /// <summary>Dernière question de l'utilisateur et réponse du modèle, à proposer à l'enregistrement.</summary>
    public (string Prompt, string Answer)? LastExchange =>
        _turns.Count >= 2 && _turns[^1].Role == "assistant" ? (_turns[^2].Content, _turns[^1].Content) : null;

    /// <summary>Marqueur que le modèle place en tête de sa réponse quand la question est hors sujet.</summary>
    public const string OffTopicMarker = "[HORS_SUJET]";

    /// <summary>Consigne du chat par défaut (modifiable dans Paramètres › Prompts) : rôle et sujets acceptés.</summary>
    public const string DefaultChatPrompt =
        "Tu es l'assistant photo de PhotoDeepView, un logiciel qui catalogue des photographies. "
        + "L'utilisateur te pose des questions au sujet de la photographie jointe : ce qu'elle montre, le lieu, le pays ou la ville, "
        + "la date ou l'époque, les personnes, les objets, les animaux ou les plantes, la composition, le cadrage, la lumière, les couleurs, "
        + "la technique de prise de vue, le matériel, une critique, un titre, une légende, des mots-clés, une retouche, "
        + "l'histoire ou la culture liées à ce qu'elle montre, ou la photographie en général. Réponds à toutes ces questions, "
        + "dans la langue de l'utilisateur.";

    /// <summary>
    /// Règle technique toujours ajoutée, même à une consigne personnalisée : l'application repère le marqueur
    /// <see cref="OffTopicMarker"/> pour ne jamais proposer d'enregistrer une réponse hors sujet.
    /// </summary>
    public const string OffTopicRule =
        "Seulement si la question n'a aucun rapport ni avec cette photographie ni avec la photographie en général "
        + "(par exemple « quelle est la capitale de la Suisse ? » au sujet d'une photo de plage, une recette de cuisine, "
        + "un calcul, du code informatique), commence ta réponse par " + OffTopicMarker + " suivi d'une seule courte phrase "
        + "qui explique que tu ne réponds qu'aux questions sur la photo ou la photographie. En cas de doute, réponds normalement.";

    /// <summary>Message système complet pour une consigne (vide = consigne par défaut).</summary>
    public static string BuildSystemPrompt(string? customPrompt) =>
        (string.IsNullOrWhiteSpace(customPrompt) ? DefaultChatPrompt : customPrompt.Trim()) + "\n\n" + OffTopicRule;

    /// <summary>Message système par défaut.</summary>
    public static string SystemPrompt => BuildSystemPrompt(null);

    /// <summary>Message système envoyé dans cette conversation.</summary>
    public string EffectiveSystemPrompt { get; } = BuildSystemPrompt(chatPrompt);

    /// <summary>Envoie un message ; renvoie la réponse, marquée hors sujet si le modèle a refusé la question.</summary>
    public async Task<ChatAnswer> SendAsync(string message, CancellationToken cancellationToken = default)
    {
        _image ??= await preparer.PrepareAsync(Photo.Path, cancellationToken).ConfigureAwait(false);
        _turns.Add(ChatTurn.User(message));
        try
        {
            var raw = await client.ChatAsync(_image, [ChatTurn.System(EffectiveSystemPrompt), .. _turns], cancellationToken).ConfigureAwait(false);
            var answer = ChatAnswer.Parse(raw);
            if (answer.OffTopic)
            {
                // Une question hors sujet ne reste pas dans la conversation et ne peut pas être enregistrée.
                _turns.RemoveAt(_turns.Count - 1);
            }
            else
            {
                _turns.Add(ChatTurn.Assistant(raw));
            }
            return answer;
        }
        catch
        {
            if (_turns.Count > 0 && _turns[^1].Role == "user")
            {
                _turns.RemoveAt(_turns.Count - 1);
            }
            throw;
        }
    }

    /// <summary>Noms de fichiers image cités dans un message (ex. « IMG3456.Jpg »).</summary>
    public static IReadOnlyList<string> FindFileNames(string message) =>
        FileNameRegex().Matches(message).Select(m => m.Value.Trim('"', '\'', '«', '»', ' ')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    [GeneratedRegex(@"[\p{L}\p{N}_\-\.]+\.(jpe?g|png|webp|heic|heif|tiff?|dng|cr2|cr3|nef|arw|raf|orf|rw2|pef|srw)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileNameRegex();
}

/// <summary>Réponse du modèle dans le chat.</summary>
/// <param name="Text">Texte à afficher (sans le marqueur).</param>
/// <param name="OffTopic">Le modèle a jugé la question sans rapport avec la photo : rien à enregistrer.</param>
public sealed partial record ChatAnswer(string Text, bool OffTopic)
{
    public const string DefaultOffTopicText =
        "Cette question ne concerne ni la photo ni la photographie : je ne réponds qu'aux questions sur la photo.";

    /// <summary>Repère le marqueur hors sujet en tête de réponse (même entouré de gras ou précédé d'un raisonnement &lt;think&gt;).</summary>
    public static ChatAnswer Parse(string raw)
    {
        var visible = ThinkRegex().Replace(raw, string.Empty).Trim();
        var match = MarkerRegex().Match(visible);
        if (!match.Success)
        {
            return new ChatAnswer(raw.Trim(), false);
        }
        var text = visible[match.Length..].Trim().Trim('*', '_', ':', '-', '—', ' ').Trim();
        return new ChatAnswer(text.Length == 0 ? DefaultOffTopicText : text, true);
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkRegex();

    [GeneratedRegex(@"^[\s*_`>\-]*\[?\s*HORS[ _-]?SUJET\s*\]?[*_`]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkerRegex();
}
