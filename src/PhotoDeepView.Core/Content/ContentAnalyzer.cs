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
    /// <summary>Lot sous lequel les inventaires remplacés sont gardés (le même pour toute une tâche).</summary>
    public string HistoryBatch { get; init; } = PhotoDatabase.Iso(DateTimeOffset.UtcNow);

    /// <summary>
    /// Consigne par défaut de l'analyse détaillée, modifiable dans Paramètres › Prompts. Elle situe le contexte
    /// (catalogue privé d'un photographe, photos artistiques, nus entre adultes) pour que le modèle nomme
    /// précisément ce qu'il voit, y compris l'anatomie, au lieu de l'omettre ou d'employer des euphémismes.
    /// Le format de réponse (<see cref="FormatRule"/>) est toujours ajouté par le programme.
    /// </summary>
    public const string DefaultPrompt =
        "Ces photographies sont celles d'un photographe professionnel, qui les catalogue en privé sur son propre ordinateur. "
        + "Ce sont souvent des photos artistiques, dont des nus d'adultes. L'inventaire sert uniquement à retrouver les images : "
        + "il doit être exact et complet, sans pudeur, sans censure et sans jugement.\n"
        + "Fais l'inventaire de tout ce qui est visible sur cette photographie, sans rien inventer, par catégorie :\n"
        + "- personnes : qui est visible (femme, homme, enfant, couple, foule, passants…) ;\n"
        + "- corps : parties du corps visibles (visage, yeux, bouche, cheveux, mains, bras, dos, ventre, jambes, pieds…). "
        + "Quand ils sont visibles, nomme précisément les seins, les tétons, les fesses, le pubis et le sexe "
        + "(sexe féminin, sexe masculin) ; ne les remplace jamais par des mots vagues comme « torse », « buste » ou « silhouette » ;\n"
        + "- vêtements : vêtements et accessoires (chapeau, robe, lunettes, bijoux…). Si la personne est nue, "
        + "indique « nu intégral » ou « nu partiel », et ce qui est dénudé (« seins nus », « fesses nues ») ;\n"
        + "- animaux : animaux visibles (chat, chien, oiseau…) ;\n"
        + "- objets : objets notables (téléphone, livre, vélo, table, drap…) ;\n"
        + "- nature : paysage, végétation, eau, ciel, nuages, soleil, lune, étoiles, montagne… ;\n"
        + "- lieu : type de lieu et architecture (rue, plage, studio, église, intérieur, extérieur…) ;\n"
        + "- véhicules : véhicules visibles ;\n"
        + "- autres : tout autre élément remarquable (texte, enseigne, reflet, ombre…).\n"
        + "Nomme les éléments de façon factuelle et neutre, avec les mots exacts. Ne cite que ce que l'on voit réellement sur l'image.";

    /// <summary>
    /// Format imposé, ajouté après la consigne (par défaut ou personnalisée) : même une consigne modifiée
    /// garde les clés JSON que le programme sait lire.
    /// </summary>
    public static string FormatRule =>
        "Format de réponse imposé : uniquement un objet JSON, sans texte autour, avec exactement ces clés : "
        + string.Join(", ", PhotoElements.Categories.Select(c => $"\"{c.Key}\""))
        + ". Chaque clé est une liste de mots courts en français (1 à 3 mots par élément), vide si rien ne correspond. "
        + $"Au plus {MaxItemsPerCategory} éléments par catégorie, chacun une seule fois : ne répète jamais un élément. Réponse courte.";

    /// <summary>Consigne envoyée au modèle : la consigne choisie (vide = celle par défaut), puis le format imposé.</summary>
    public static string BuildPrompt(string? customPrompt = null) =>
        (string.IsNullOrWhiteSpace(customPrompt) ? DefaultPrompt : customPrompt.Trim()) + "\n\n" + FormatRule;

    /// <summary>Éléments au plus par catégorie, demandés au modèle et gardés à la lecture.</summary>
    public const int MaxItemsPerCategory = 12;

    /// <summary>
    /// Contraintes envoyées au serveur : réponse courte (un modèle qui se met à répéter une liste s'arrête vite),
    /// température basse, pénalité de répétition et schéma JSON imposé quand le serveur sait le faire.
    /// </summary>
    public static ChatOptions Options { get; } = new(MaxTokens: 700, Temperature: 0.1, RepeatPenalty: 1.15,
        JsonSchema: BuildSchema(), SchemaName: "inventaire");

    private static JsonObject BuildSchema()
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var (key, _) in PhotoElements.Categories)
        {
            properties[key] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "string" },
                ["maxItems"] = MaxItemsPerCategory,
            };
            required.Add(key);
        }
        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = required,
            ["additionalProperties"] = false,
        };
    }

    /// <summary>
    /// Lit la réponse du modèle ; null si elle ne contient rien d'exploitable. Une réponse coupée (longueur maximale
    /// atteinte, JSON non fermé) est lue quand même : on garde les listes déjà écrites.
    /// </summary>
    public static IReadOnlyList<ElementGroup>? ParseAnswer(string answer)
    {
        var text = ThinkBlock().Replace(answer, string.Empty);
        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        if (start < 0) return null;
        if (end <= start) return ParseTruncated(text[start..]);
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
            return ParseTruncated(text[start..]);
        }
    }

    /// <summary>Lecture de secours d'un JSON incomplet : chaque « "clé": [ "a", "b" … » trouvée, même non fermée.</summary>
    private static IReadOnlyList<ElementGroup>? ParseTruncated(string text)
    {
        var groups = new List<ElementGroup>();
        var found = false;
        foreach (Match m in TruncatedList().Matches(text))
        {
            found = true;
            var key = m.Groups["key"].Value;
            var items = QuotedString().Matches(m.Groups["body"].Value)
                .Select(q => Clean(q.Groups["s"].Value))
                .Where(i => i is not null)
                .Select(i => i!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxItemsPerCategory)
                .ToList();
            var label = PhotoElements.LabelOf(key);
            var existing = groups.FindIndex(g => g.Category == label);
            if (items.Count > 0 && existing < 0) groups.Add(new ElementGroup(label, items));
        }
        if (!found) return null;
        // Ordre des catégories prévu, puis les autres.
        var order = PhotoElements.Categories.Select(c => c.Label).ToList();
        return groups.OrderBy(g => order.IndexOf(g.Category) is var i && i >= 0 ? i : int.MaxValue).ToList();
    }

    private static string? Clean(string raw)
    {
        var s = raw.Replace("\\\"", "\"", StringComparison.Ordinal).Trim().Trim('.', '"', ' ');
        return s.Length is > 0 and <= 60 ? s.ToLowerInvariant() : null;
    }

    [GeneratedRegex("\"(?<key>[A-Za-zéèêà_]+)\"\\s*:\\s*\\[(?<body>[^\\]]*)")]
    private static partial Regex TruncatedList();

    [GeneratedRegex("\"(?<s>(?:[^\"\\\\]|\\\\.){1,80})\"")]
    private static partial Regex QuotedString();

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
            .Select(v => v is JsonValue jv && jv.TryGetValue<string>(out var s) ? Clean(s) : null)
            .Where(s => s is not null)
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxItemsPerCategory)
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
        var prompt = BuildPrompt(settings.ElementsPrompt);
        var answer = await vision.DescribeAsync(image, prompt, Options, cancellationToken).ConfigureAwait(false);
        var groups = ParseAnswer(answer);
        if (groups is null)
        {
            // Photo marquée en échec et passée : « Analyser toute la base » ne la reprend pas en boucle.
            database.SetElementsError(photoId, "Réponse du modèle illisible (pas d'inventaire JSON).", settings.Model);
            return AnalysisOutcome.Unreadable;
        }
        return database.SetAiElements(photoId, groups, settings.Model, stamp, overwriteUserEdited, prompt, HistoryBatch)
            ? AnalysisOutcome.Analyzed
            : AnalysisOutcome.SkippedUserEdited;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();
}
