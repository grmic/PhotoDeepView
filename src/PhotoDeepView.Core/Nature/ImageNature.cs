using System.Globalization;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Nature;

/// <summary>Nature d'une image : vraie photo, ou image d'une autre origine (2.10). Valeurs enregistrées dans la base.</summary>
public enum ImageNature
{
    Unknown = 0,
    Photo = 1,
    Illustration = 2,
    Drawing = 3,
    Screenshot = 4,
    Document = 5,
    AiGenerated = 6,
}

/// <summary>D'où vient le classement retenu.</summary>
public enum NatureSource
{
    None = 0,
    Metadata = 1,
    Ai = 2,
    Analysis = 3,
    User = 4,
}

/// <summary>
/// Un indice sur la nature d'une image, avec sa confiance (0 à 1) et sa raison sous forme neutre
/// (« camera:Canon EOS R5 », « software:Procreate »…), traduite à l'affichage par <see cref="Natures.Reason"/>.
/// </summary>
public sealed record NatureClue(ImageNature Nature, double Confidence, NatureSource Source, string Reason);

/// <summary>Ce que la base sait de la nature d'une photo : le classement retenu et chaque indice.</summary>
public sealed record NatureInfo(
    ImageNature Nature,
    double Confidence,
    NatureSource Source,
    string? Reason,
    NatureClue? Metadata,
    NatureClue? Analysis,
    ImageNature? AiNature,
    string? AiModel,
    bool UserEdited)
{
    public static readonly NatureInfo None = new(ImageNature.Unknown, 0, NatureSource.None, null, null, null, null, null, false);
}

/// <summary>Noms, identifiants neutres et combinaison des indices.</summary>
public static class Natures
{
    /// <summary>Confiance donnée à la réponse du modèle de vision.</summary>
    public const double AiConfidence = 0.8;

    /// <summary>Toutes les natures, dans l'ordre des listes.</summary>
    public static readonly IReadOnlyList<ImageNature> All =
    [
        ImageNature.Photo, ImageNature.Illustration, ImageNature.Drawing, ImageNature.Screenshot,
        ImageNature.Document, ImageNature.AiGenerated, ImageNature.Unknown,
    ];

    public static string Label(this ImageNature nature) => nature switch
    {
        ImageNature.Photo => L.T("Photo"),
        ImageNature.Illustration => L.T("Illustration"),
        ImageNature.Drawing => L.T("Dessin ou peinture"),
        ImageNature.Screenshot => L.T("Capture d'écran"),
        ImageNature.Document => L.T("Document scanné"),
        ImageNature.AiGenerated => L.T("Image générée par IA"),
        _ => L.T("Inconnue"),
    };

    /// <summary>Identifiant neutre, utilisé par le langage de filtres et dans la sauvegarde du travail humain.</summary>
    public static string Id(this ImageNature nature) => nature switch
    {
        ImageNature.Photo => "photo",
        ImageNature.Illustration => "illustration",
        ImageNature.Drawing => "drawing",
        ImageNature.Screenshot => "screenshot",
        ImageNature.Document => "document",
        ImageNature.AiGenerated => "ai",
        _ => "unknown",
    };

    public static ImageNature? FromId(string? id) => All.Cast<ImageNature?>().FirstOrDefault(n => n!.Value.Id() == id);

    public static string SourceLabel(this NatureSource source) => source switch
    {
        NatureSource.Metadata => L.T("métadonnées"),
        NatureSource.Ai => L.T("modèle d'IA"),
        NatureSource.Analysis => L.T("analyse de l'image"),
        NatureSource.User => L.T("choisie à la main"),
        _ => string.Empty,
    };

    /// <summary>Raison lisible d'un indice, dans la langue de l'interface.</summary>
    public static string Reason(string? code)
    {
        if (string.IsNullOrEmpty(code)) return string.Empty;
        var colon = code.IndexOf(':', StringComparison.Ordinal);
        var kind = colon < 0 ? code : code[..colon];
        var arg = colon < 0 ? string.Empty : code[(colon + 1)..];
        return kind switch
        {
            "camera" => L.F("appareil photo dans l'EXIF ({0})", arg),
            "raw" => L.F("fichier RAW ({0})", arg),
            "source" => L.F("type de source IPTC « {0} »", arg),
            "c2pa" => L.T("signature C2PA : contenu généré par IA"),
            "generator" => L.F("générateur d'images IA ({0})", arg),
            "software" => L.F("logiciel de création ({0})", arg),
            "scanner" => L.F("scanner ({0})", arg),
            "screenname" => L.T("nom de fichier de capture d'écran"),
            "screen" => L.F("taille d'écran ({0}) sans données d'appareil", arg),
            "vector" => L.F("format de dessin ({0})", arg),
            "flat" => L.T("aplats de couleur, peu de nuances"),
            "page" => L.T("page claire avec des traits sombres"),
            "tones" => L.T("nuances nombreuses, comme une photo"),
            "ai" => L.F("réponse de {0}", arg),
            "agree" => L.T("plusieurs indices concordants"),
            _ => code,
        };
    }

    /// <summary>
    /// Combine les indices : le plus sûr l'emporte, et la confiance monte quand un autre indice dit la même chose.
    /// Un choix fait à la main n'est jamais remplacé (il est géré par l'appelant).
    /// </summary>
    public static NatureClue? Combine(params NatureClue?[] clues)
    {
        var known = clues.OfType<NatureClue>().Where(c => c.Nature != ImageNature.Unknown && c.Confidence > 0).ToList();
        if (known.Count == 0) return null;
        var best = known.OrderByDescending(c => c.Confidence).ThenBy(c => c.Source).First();
        var agreeing = known.Count(c => c.Nature == best.Nature);
        return agreeing > 1 ? best with { Confidence = Math.Min(0.99, best.Confidence + 0.1) } : best;
    }

    /// <summary>Résumé affiché dans la fiche : « Photo · 90 % · métadonnées : appareil photo dans l'EXIF (Canon EOS R5) ».</summary>
    public static string Describe(NatureInfo info)
    {
        if (info.Nature == ImageNature.Unknown && !info.UserEdited) return L.T("Nature non déterminée.");
        if (info.UserEdited) return L.F("{0} · {1}", info.Nature.Label(), NatureSource.User.SourceLabel());
        var reason = Reason(info.Reason);
        var percent = (info.Confidence * 100).ToString("0", CultureInfo.CurrentCulture);
        return reason.Length == 0
            ? L.F("{0} · {1} % · {2}", info.Nature.Label(), percent, info.Source.SourceLabel())
            : L.F("{0} · {1} % · {2} : {3}", info.Nature.Label(), percent, info.Source.SourceLabel(), reason);
    }
}
