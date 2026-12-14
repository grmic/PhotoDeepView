using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Publishing;

/// <summary>Les textes de publication d'une photo.</summary>
public static class PublishKinds
{
    /// <summary>Légende courte (site, livre, cartel d'exposition).</summary>
    public const string Caption = "caption";

    /// <summary>Légende pour un réseau social (Instagram…), avec mots-dièse.</summary>
    public const string Social = "social";

    /// <summary>Texte alternatif pour l'accessibilité (attribut alt d'une page web).</summary>
    public const string AltText = "alt";

    public static IReadOnlyList<string> All { get; } = [Caption, Social, AltText];
}

/// <summary>Un texte de publication enregistré (validé par l'utilisateur).</summary>
public sealed record PublishText(string Kind, string Language, string Text, string? Model, DateTimeOffset UpdatedUtc);

/// <summary>Les trois textes proposés par le modèle pour une photo.</summary>
public sealed record PublishDraft(string Caption, string Social, string AltText)
{
    public string Get(string kind) => kind switch
    {
        PublishKinds.Caption => Caption,
        PublishKinds.Social => Social,
        PublishKinds.AltText => AltText,
        _ => string.Empty,
    };
}

/// <summary>Ce que le modèle sait de la photo en plus de l'image.</summary>
public sealed record PublishContext(PhotoRecord Photo, IReadOnlyList<string> Keywords, IReadOnlyList<string> People, string? Place = null);

/// <summary>
/// Fait rédiger par le modèle vision une légende, une légende pour les réseaux et un texte alternatif.
/// Rien n'est enregistré ici : l'utilisateur relit, corrige et valide.
/// </summary>
public static partial class PublishingTextWriter
{
    /// <summary>Longueur maximale d'un texte alternatif (les lecteurs d'écran lisent mal les textes plus longs).</summary>
    public const int AltTextMaxLength = 250;

    /// <summary>Limite d'Instagram pour une légende.</summary>
    public const int SocialMaxLength = 2200;

    public static JsonObject Schema { get; } = new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["legende"] = new JsonObject { ["type"] = "string" },
            ["reseaux"] = new JsonObject { ["type"] = "string" },
            ["alt"] = new JsonObject { ["type"] = "string" },
        },
        ["required"] = new JsonArray("legende", "reseaux", "alt"),
    };

    public static string BuildPrompt(PublishContext context, string languageCode, string? instructions)
    {
        var french = languageCode.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        var language = french ? "français" : PromptBuilder.LanguageName(languageCode);
        var facts = new List<string>();
        if (!string.IsNullOrWhiteSpace(context.Photo.Description)) facts.Add("Description : " + context.Photo.Description!.Trim());
        if (context.Keywords.Count > 0) facts.Add("Mots-clés : " + string.Join(", ", context.Keywords));
        if (context.People.Count > 0) facts.Add("Personnes reconnues : " + string.Join(", ", context.People));
        if (context.Photo.TakenAt is { } taken) facts.Add("Date de prise de vue : " + taken.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("fr")));
        if (!string.IsNullOrWhiteSpace(context.Place)) facts.Add("Lieu : " + context.Place);

        var prompt = $"""
            Tu aides un photographe à publier cette photographie. Rédige en {language} trois textes :
            1. « legende » : une légende courte pour un site, un livre ou un cartel d'exposition (une à deux phrases, sans mot-dièse).
            2. « reseaux » : une légende pour Instagram (deux à quatre phrases au ton naturel, puis une ligne de 5 à 10 mots-dièse pertinents).
            3. « alt » : un texte alternatif pour les personnes malvoyantes : ce que montre l'image, concrètement, en une phrase de {AltTextMaxLength} caractères au plus, sans « image de » ni « photo de », sans mot-dièse ni interprétation.
            N'invente ni lieu, ni nom, ni date qui ne soit pas donné ci-dessous ou visible sur l'image.
            Réponds uniquement en JSON : {"{"}"legende": "…", "reseaux": "…", "alt": "…"{"}"}.
            """;
        if (facts.Count > 0) prompt += "\n\nCe que l'on sait de la photo :\n" + string.Join("\n", facts);
        if (!string.IsNullOrWhiteSpace(instructions)) prompt += "\n\nConsignes du photographe (à respecter) : " + instructions.Trim();
        return prompt;
    }

    /// <summary>Lit la réponse du modèle ; null si elle n'a aucun des trois textes.</summary>
    public static PublishDraft? Parse(string answer)
    {
        var text = ThinkBlock().Replace(answer ?? string.Empty, string.Empty);
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            if (JsonNode.Parse(text[start..(end + 1)]) is not JsonObject json) return null;
            var caption = Clean(json["legende"] ?? json["caption"]);
            var social = Clean(json["reseaux"] ?? json["social"] ?? json["instagram"]);
            var alt = Clean(json["alt"] ?? json["alt_text"]);
            if (caption.Length == 0 && social.Length == 0 && alt.Length == 0) return null;
            return new PublishDraft(caption, Limit(social, SocialMaxLength), CleanAlt(alt));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Demande les trois textes au modèle, avec l'image (réduite comme pour les descriptions).</summary>
    public static async Task<PublishDraft> WriteAsync(IVisionClient client, IImagePreparer preparer, PublishContext context,
        string languageCode, string? instructions, CancellationToken cancellationToken = default)
    {
        var image = await preparer.PrepareAsync(context.Photo.Path, cancellationToken).ConfigureAwait(false);
        var options = new ChatOptions(MaxTokens: 1200, Temperature: 0.6, JsonSchema: Schema, SchemaName: "textes_publication");
        var answer = await client.DescribeAsync(image, BuildPrompt(context, languageCode, instructions), options, cancellationToken).ConfigureAwait(false);
        return Parse(answer) ?? throw new InvalidDataException(Localization.L.T("Le modèle n'a pas renvoyé de textes exploitables. Réessayez, ou essayez un autre modèle."));
    }

    private static string Clean(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var s) ? s.Trim() : string.Empty;

    private static string Limit(string text, int max) => text.Length <= max ? text : text[..max].TrimEnd();

    /// <summary>Texte alternatif écrit à la main : raccourci seulement s'il dépasse la longueur maximale.</summary>
    public static string CleanAltIfTooLong(string alt) => alt.Length <= AltTextMaxLength ? alt : CleanAlt(alt);

    /// <summary>Texte alternatif : sans mots-dièse ni « photo de », limité en longueur.</summary>
    public static string CleanAlt(string alt)
    {
        alt = Hashtag().Replace(alt, string.Empty);
        alt = AltPrefix().Replace(alt, string.Empty).Trim();
        alt = Regex.Replace(alt, @"\s{2,}", " ");
        if (alt.Length > 0) alt = char.ToUpper(alt[0], CultureInfo.InvariantCulture) + alt[1..];
        if (alt.Length <= AltTextMaxLength) return alt;
        var cut = alt[..AltTextMaxLength];
        var lastSpace = cut.LastIndexOf(' ');
        return (lastSpace > AltTextMaxLength / 2 ? cut[..lastSpace] : cut).TrimEnd(',', ';', ' ') + "…";
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"(?<!\w)#[\p{L}\p{N}_]+")]
    private static partial Regex Hashtag();

    [GeneratedRegex(@"^\s*(une |an? )?(image|photo|photographie|picture|photograph)\s+(de |d'|of |showing |montrant )", RegexOptions.IgnoreCase)]
    private static partial Regex AltPrefix();
}
