using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search.Filters;

/// <summary>
/// Mots du langage de filtres, par langue de l'interface. Le moteur ne connaît que des identifiants neutres
/// (« lens », « and », « landscape ») ; chaque langue donne ses mots, le premier étant celui qu'on affiche,
/// les suivants des synonymes acceptés à la saisie. Les mots anglais (et les identifiants) sont toujours acceptés.
/// Pour ajouter une langue (par exemple l'allemand), il suffit d'ajouter une entrée à <see cref="Languages"/>.
/// </summary>
public static class FilterVocabulary
{
    /// <summary>Mots d'une langue : champs, mots logiques (et, ou, pas, tri) et valeurs (paysage, oui…).</summary>
    public sealed record Words(
        IReadOnlyDictionary<string, string[]> Fields,
        IReadOnlyDictionary<string, string[]> Logic,
        IReadOnlyDictionary<string, string[]> Values);

    public static readonly IReadOnlyDictionary<string, Words> Languages = new Dictionary<string, Words>
    {
        ["en"] = new(
            new Dictionary<string, string[]>
            {
                ["camera"] = ["camera", "body"],
                ["lens"] = ["lens"],
                ["focal"] = ["focal", "focallength"],
                ["focal35"] = ["focal35", "equivalent"],
                ["aperture"] = ["aperture", "fnumber"],
                ["iso"] = ["iso"],
                ["shutter"] = ["shutter", "speed", "exposure"],
                ["rating"] = ["rating", "stars"],
                ["label"] = ["label", "colorlabel"],
                ["width"] = ["width"],
                ["height"] = ["height"],
                ["orientation"] = ["orientation"],
                ["ratio"] = ["ratio", "aspect"],
                ["date"] = ["date", "taken"],
                ["year"] = ["year"],
                ["month"] = ["month"],
                ["person"] = ["person", "who"],
                ["faces"] = ["faces"],
                ["keyword"] = ["keyword", "tag"],
                ["series"] = ["series"],
                ["catalog"] = ["catalog", "lightroom"],
                ["folder"] = ["folder", "location"],
                ["name"] = ["name", "file", "filename"],
                ["type"] = ["type"],
                ["state"] = ["state", "status"],
                ["description"] = ["description"],
                ["elements"] = ["elements", "content"],
                ["described"] = ["described"],
                ["edited"] = ["edited"],
                ["gps"] = ["gps", "geotagged"],
                ["model"] = ["model", "aimodel"],
                ["proposal"] = ["proposal"],
                ["nature"] = ["nature", "kind"],
            },
            new Dictionary<string, string[]>
            {
                ["and"] = ["and"],
                ["or"] = ["or"],
                ["not"] = ["not"],
                ["sort"] = ["sort", "order"],
            },
            new Dictionary<string, string[]>
            {
                ["landscape"] = ["landscape", "horizontal"],
                ["portrait"] = ["portrait", "vertical"],
                ["square"] = ["square"],
                ["panorama"] = ["panorama", "pano"],
                ["raw"] = ["raw"],
                ["jpeg"] = ["jpeg", "jpg"],
                ["heic"] = ["heic", "heif"],
                ["other"] = ["other"],
                ["online"] = ["available", "online"],
                ["offline"] = ["offline"],
                ["moved"] = ["moved"],
                ["missing"] = ["missing"],
                ["yes"] = ["yes", "true"],
                ["no"] = ["no", "false"],
                ["any"] = ["*"],
                ["photo"] = ["photo", "photograph"],
                ["illustration"] = ["illustration", "graphic"],
                ["drawing"] = ["drawing", "painting"],
                ["screenshot"] = ["screenshot", "capture"],
                ["document"] = ["document", "scan"],
                ["ai"] = ["ai", "generated"],
                ["unknown"] = ["unknown"],
            }),
        ["fr"] = new(
            new Dictionary<string, string[]>
            {
                ["camera"] = ["appareil", "boîtier"],
                ["lens"] = ["objectif", "optique"],
                ["focal"] = ["focale"],
                ["focal35"] = ["focale35", "équivalent"],
                ["aperture"] = ["ouverture", "diaphragme"],
                ["iso"] = ["iso"],
                ["shutter"] = ["vitesse", "pose"],
                ["rating"] = ["note", "étoiles"],
                ["label"] = ["étiquette", "couleur"],
                ["width"] = ["largeur"],
                ["height"] = ["hauteur"],
                ["orientation"] = ["orientation", "format"],
                ["ratio"] = ["ratio", "proportions"],
                ["date"] = ["date", "prise"],
                ["year"] = ["année", "an"],
                ["month"] = ["mois"],
                ["person"] = ["personne", "qui"],
                ["faces"] = ["visages"],
                ["keyword"] = ["motclé", "mot-clé", "mc"],
                ["series"] = ["série"],
                ["catalog"] = ["catalogue", "lightroom"],
                ["folder"] = ["emplacement", "dossier"],
                ["name"] = ["nom", "fichier"],
                ["type"] = ["type"],
                ["state"] = ["état"],
                ["description"] = ["description"],
                ["elements"] = ["éléments", "contenu"],
                ["described"] = ["décrite"],
                ["edited"] = ["corrigée", "modifiée"],
                ["gps"] = ["gps", "localisée"],
                ["model"] = ["modèle"],
                ["proposal"] = ["proposition"],
                ["nature"] = ["nature", "genre"],
            },
            new Dictionary<string, string[]>
            {
                ["and"] = ["et"],
                ["or"] = ["ou"],
                ["not"] = ["pas", "sauf", "non"],
                ["sort"] = ["tri", "trier"],
            },
            new Dictionary<string, string[]>
            {
                ["landscape"] = ["paysage", "horizontale"],
                ["portrait"] = ["portrait", "verticale"],
                ["square"] = ["carré", "carrée"],
                ["panorama"] = ["panoramique", "pano"],
                ["raw"] = ["raw"],
                ["jpeg"] = ["jpeg", "jpg"],
                ["heic"] = ["heic", "heif"],
                ["other"] = ["autre"],
                ["online"] = ["disponible"],
                ["offline"] = ["horsligne", "hors-ligne"],
                ["moved"] = ["déplacée"],
                ["missing"] = ["introuvable"],
                ["yes"] = ["oui", "vrai"],
                ["no"] = ["non", "faux"],
                ["any"] = ["*"],
                ["photo"] = ["photo", "photographie"],
                ["illustration"] = ["illustration", "graphisme"],
                ["drawing"] = ["dessin", "peinture"],
                ["screenshot"] = ["capture", "capture-écran"],
                ["document"] = ["document", "scan"],
                ["ai"] = ["ia", "générée"],
                ["unknown"] = ["inconnue", "inconnu"],
            }),
    };

    /// <summary>Mots de la langue de l'interface (l'anglais si elle n'a pas encore de mots).</summary>
    public static Words Current => Languages.TryGetValue(L.Language, out var words) ? words : Languages["en"];

    /// <summary>Forme comparée : minuscules, sans accents.</summary>
    public static string Fold(string word) => PhotoDatabase.FoldText(word);

    /// <summary>Identifiant neutre d'un mot tapé dans cette table, d'abord dans la langue courante, puis en anglais.</summary>
    public static string? Find(string word, Func<Words, IReadOnlyDictionary<string, string[]>> table)
    {
        var folded = Fold(word);
        foreach (var words in new[] { Current, Languages["en"] })
        {
            foreach (var (id, list) in table(words))
            {
                if (Fold(id) == folded || list.Any(w => Fold(w) == folded)) return id;
            }
        }
        return null;
    }

    /// <summary>Mot affiché dans la langue courante pour cet identifiant.</summary>
    public static string Display(string id, Func<Words, IReadOnlyDictionary<string, string[]>> table) =>
        table(Current).TryGetValue(id, out var list) && list.Length > 0 ? list[0]
        : table(Languages["en"]).TryGetValue(id, out var en) && en.Length > 0 ? en[0]
        : id;

    public static string? FindField(string word) => Find(word, w => w.Fields);

    public static string? FindLogic(string word) => Find(word, w => w.Logic);

    public static string? FindValue(string word) => Find(word, w => w.Values);

    public static string FieldWord(string id) => Display(id, w => w.Fields);

    public static string LogicWord(string id) => Display(id, w => w.Logic);

    public static string ValueWord(string id) => Display(id, w => w.Values);
}
