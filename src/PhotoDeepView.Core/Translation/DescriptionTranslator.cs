using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Translation;

/// <summary>Une traduction de la description d'une photo.</summary>
/// <param name="SourceHash">Empreinte de la description traduite : si elle change, la traduction est à refaire.</param>
public sealed record DescriptionTranslation(string Language, string Text, string SourceHash, string? Model, bool UserEdited, DateTimeOffset UpdatedUtc);

/// <summary>
/// Traduit les descriptions avec le modèle (texte seul, sans l'image) : la ligne « Mots-clés » est traduite aussi,
/// la mise en forme est gardée. Les traductions sont rangées à côté de la description d'origine, qui ne change pas.
/// </summary>
public static partial class DescriptionTranslator
{
    /// <summary>Empreinte courte d'une description (pour savoir si une traduction est à jour).</summary>
    public static string Hash(string? description) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((description ?? string.Empty).Trim())))[..16];

    public static string BuildPrompt(string description, string targetLanguage)
    {
        var language = targetLanguage.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "French" : PromptBuilder.LanguageName(targetLanguage);
        return $"""
            Translate the following photo description into {language}. Keep the same line breaks and structure; translate the
            label of each line too (for example "Mots-clés :" becomes the {language} word for "Keywords:", and "Sujet principal :"
            the {language} for "Main subject:"). Keep proper names, place names and brands unchanged. Do not add, remove or
            explain anything. Answer with the translation only.

            {description.Trim()}
            """;
    }

    /// <summary>Nettoie la réponse : réflexion du modèle, guillemets ou préambule « Translation: » éventuels.</summary>
    public static string Clean(string answer)
    {
        var text = ThinkBlock().Replace(answer ?? string.Empty, string.Empty).Trim();
        text = Preamble().Replace(text, string.Empty).Trim();
        if (text.Length > 1 && text[0] == '"' && text[^1] == '"') text = text[1..^1].Trim();
        if (text.StartsWith("```", StringComparison.Ordinal)) text = text.Trim('`').Trim();
        return text;
    }

    public static async Task<string> TranslateAsync(IVisionClient client, string description, string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(description)) throw new InvalidOperationException(Localization.L.T("Cette photo n'a pas de description à traduire."));
        var options = new ChatOptions(MaxTokens: Math.Clamp(description.Length, 400, 3000), Temperature: 0.2);
        var answer = await client.ChatAsync(null, [ChatTurn.User(BuildPrompt(description, targetLanguage))], options, cancellationToken).ConfigureAwait(false);
        var text = Clean(answer);
        return text.Length == 0 ? throw new InvalidDataException(Localization.L.T("Le modèle n'a pas renvoyé de traduction.")) : text;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"^(translation|traduction|übersetzung|traducción|traduzione|tradução|vertaling)\s*(\([^)]*\))?\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Preamble();
}
