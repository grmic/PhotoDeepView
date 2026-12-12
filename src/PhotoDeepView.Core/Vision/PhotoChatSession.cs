using System.Text.RegularExpressions;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Vision;

/// <summary>
/// Conversation libre avec le modèle au sujet d'une photo indexée
/// (ex. « Donne-moi une critique artistique de cette image »).
/// Rien n'est écrit dans la base : c'est l'utilisateur qui décide d'enregistrer une réponse.
/// </summary>
public sealed partial class PhotoChatSession(IVisionClient client, IImagePreparer preparer, PhotoRecord photo)
{
    private readonly List<ChatTurn> _turns = [];
    private PreparedImage? _image;

    public PhotoRecord Photo { get; } = photo;
    public IReadOnlyList<ChatTurn> Turns => _turns;

    /// <summary>Dernière question de l'utilisateur et réponse du modèle, à proposer à l'enregistrement.</summary>
    public (string Prompt, string Answer)? LastExchange =>
        _turns.Count >= 2 && _turns[^1].Role == "assistant" ? (_turns[^2].Content, _turns[^1].Content) : null;

    public async Task<string> SendAsync(string message, CancellationToken cancellationToken = default)
    {
        _image ??= await preparer.PrepareAsync(Photo.Path, cancellationToken).ConfigureAwait(false);
        _turns.Add(ChatTurn.User(message));
        try
        {
            var answer = await client.ChatAsync(_image, _turns, cancellationToken).ConfigureAwait(false);
            _turns.Add(ChatTurn.Assistant(answer));
            return answer;
        }
        catch
        {
            _turns.RemoveAt(_turns.Count - 1);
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
