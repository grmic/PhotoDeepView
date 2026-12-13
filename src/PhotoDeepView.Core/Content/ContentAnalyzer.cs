using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Content;

/// <summary>Résultat de l'analyse détaillée d'une photo.</summary>
public enum AnalysisOutcome
{
    Analyzed,

    /// <summary>Inventaire corrigé à la main (ou modifié pendant l'analyse) : laissé tel quel.</summary>
    SkippedUserEdited,
    FileMissing,
    NotConvertible,
    NotFound,

    /// <summary>Le modèle n'a pas répondu par un inventaire lisible.</summary>
    Unreadable,
}

/// <summary>
/// Analyse détaillée du contenu : le modèle vision regarde l'image (taille réglable, 1536 px de côté long par défaut ;
/// pour un RAW, l'aperçu JPEG embarqué en pleine taille, jamais la vignette) et dresse l'inventaire des éléments
/// visibles par catégorie. Le résultat est enregistré dans la fiche, modifiable, et utilisé par la recherche.
/// </summary>
public sealed partial class ContentAnalyzer(PhotoDatabase database, IVisionClient vision, IImagePreparer preparer, VisionSettings settings)
{
    public static string BuildPrompt() =>
        "Fais l'inventaire de tout ce qui est visible sur cette photographie, sans rien inventer. "
        + "Réponds uniquement par un objet JSON, sans texte autour, avec ces clés ; chacune est une liste de mots courts en français "
        + "(1 à 3 mots par élément), vide si rien ne correspond :\n"
        + "- \"personnes\" : qui est visible (femme, homme, enfant, couple, foule, passants…) ;\n"
        + "- \"corps\" : parties du corps visibles (visage, yeux, bouche, cheveux, mains, bras, dos, jambes, pieds, seins, fesses…) ;\n"
        + "- \"vetements\" : vêtements et accessoires (chapeau, robe, lunettes, bijoux…), ou « nu » si la personne est nue ;\n"
        + "- \"animaux\" : animaux visibles (chat, chien, oiseau…) ;\n"
        + "- \"objets\" : objets notables (téléphone, livre, vélo, table…) ;\n"
        + "- \"nature\" : paysage, végétation, eau, ciel, nuages, soleil, lune, étoiles, montagne… ;\n"
        + "- \"lieu\" : type de lieu et architecture (rue, plage, studio, église, intérieur, extérieur…) ;\n"
        + "- \"vehicules\" : véhicules visibles ;\n"
        + "- \"autres\" : tout autre élément remarquable (texte, enseigne, reflet, ombre…).\n"
        + "Nomme les éléments de façon factuelle et neutre, y compris la nudité dans un contexte artistique. "
        + "Ne cite que ce que l'on voit réellement sur l'image.";

    /// <summary>Lit la réponse du modèle ; null si elle ne contient pas d'objet JSON exploitable.</summary>
    public static IReadOnlyList<ElementGroup>? ParseAnswer(string answer)
    {
        var text = ThinkBlock().Replace(answer, string.Empty);
        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) return null;
        try
        {
            if (JsonNode.Parse(text[start..(end + 1)]) is not JsonObject json) return null;
            var groups = new List<ElementGroup>();
            // Catégories connues d'abord, dans l'ordre prévu ; puis celles que le modèle aurait ajoutées.
            var keys = PhotoElements.Categories.Select(c => c.Key)
                .Concat(json.Select(p => p.Key).Where(k => !PhotoElements.Categories.Any(c => c.Key.Equals(k, StringComparison.OrdinalIgnoreCase))));
            foreach (var key in keys)
            {
                var node = json.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
                var items = Items(node);
                if (items.Count > 0) groups.Add(new ElementGroup(PhotoElements.LabelOf(key), items));
            }
            return groups;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<string> Items(JsonNode? node)
    {
        // Liste attendue ; une chaîne seule est acceptée (« "nature": "ciel" »). Pas d'expression de collection ici :
        // elle créerait un JsonArray et rattacherait le nœud à un second parent.
        var values = node switch
        {
            JsonArray array => array.ToList(),
            JsonValue value => new List<JsonNode?> { value },
            _ => new List<JsonNode?>(),
        };
        return values
            .Select(v => v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s.Trim().Trim('.', '"', ' ') : null)
            .Where(s => !string.IsNullOrEmpty(s) && s.Length <= 60)
            .Select(s => s!.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToList();
    }

    /// <summary>
    /// Analyse une photo. Un inventaire corrigé à la main n'est remplacé que si <paramref name="overwriteUserEdited"/> est vrai,
    /// et jamais s'il a été modifié pendant que le modèle répondait.
    /// </summary>
    public async Task<AnalysisOutcome> AnalyzeAsync(long photoId, bool overwriteUserEdited = false, CancellationToken cancellationToken = default)
    {
        var photo = database.GetById(photoId);
        if (photo is null) return AnalysisOutcome.NotFound;
        var before = database.GetElements(photoId);
        if (before.UserEdited && !overwriteUserEdited) return AnalysisOutcome.SkippedUserEdited;
        if (!File.Exists(photo.Path)) return AnalysisOutcome.FileMissing;
        if (!preparer.CanPrepare(photo.Path)) return AnalysisOutcome.NotConvertible;

        var image = await preparer.PrepareAsync(photo.Path, cancellationToken).ConfigureAwait(false);
        return await AnalyzeImageAsync(photoId, image, before.Stamp, overwriteUserEdited, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Analyse une image déjà préparée (pendant l'indexation, celle qui vient d'être décrite).</summary>
    internal async Task<AnalysisOutcome> AnalyzeImageAsync(long photoId, PreparedImage image, string? stamp, bool overwriteUserEdited,
        CancellationToken cancellationToken)
    {
        var answer = await vision.DescribeAsync(image, BuildPrompt(), cancellationToken).ConfigureAwait(false);
        var groups = ParseAnswer(answer);
        if (groups is null) return AnalysisOutcome.Unreadable;
        return database.SetAiElements(photoId, groups, settings.Model, stamp, overwriteUserEdited)
            ? AnalysisOutcome.Analyzed
            : AnalysisOutcome.SkippedUserEdited;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
