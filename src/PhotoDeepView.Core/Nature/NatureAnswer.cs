using System.Text.RegularExpressions;

namespace PhotoDeepView.Core.Nature;

/// <summary>
/// Ligne « NATURE: … » que le modèle de vision ajoute à la fin de sa description (2.10). Elle est retirée du texte
/// enregistré ; sa valeur devient un indice sur la nature de l'image.
/// </summary>
public static partial class NatureAnswer
{
    /// <summary>Mots attendus (en anglais, quelle que soit la langue de la description), et leur nature.</summary>
    private static readonly Dictionary<string, ImageNature> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["photo"] = ImageNature.Photo,
        ["photograph"] = ImageNature.Photo,
        ["photographie"] = ImageNature.Photo,
        ["illustration"] = ImageNature.Illustration,
        ["graphic"] = ImageNature.Illustration,
        ["drawing"] = ImageNature.Drawing,
        ["painting"] = ImageNature.Drawing,
        ["dessin"] = ImageNature.Drawing,
        ["peinture"] = ImageNature.Drawing,
        ["screenshot"] = ImageNature.Screenshot,
        ["capture"] = ImageNature.Screenshot,
        ["document"] = ImageNature.Document,
        ["ai"] = ImageNature.AiGenerated,
        ["ia"] = ImageNature.AiGenerated,
    };

    [GeneratedRegex(@"^\s*[*_#>\-\s]*nature\s*[*_]*\s*[:：]\s*[*_]*\s*([\p{L}\-]+)[\s*_.!]*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Line();

    /// <summary>Retire la ligne « NATURE: » (la dernière trouvée) et renvoie la nature qu'elle donne.</summary>
    public static (string Text, ImageNature? Nature) Split(string description)
    {
        if (string.IsNullOrEmpty(description)) return (description, null);
        var matches = Line().Matches(description);
        if (matches.Count == 0) return (description, null);
        var last = matches[^1];
        var text = (description[..last.Index] + description[(last.Index + last.Length)..]).TrimEnd();
        return (text, Words.TryGetValue(last.Groups[1].Value, out var nature) ? nature : null);
    }
}
