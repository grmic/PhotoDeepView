using System.Security.Cryptography;
using System.Text;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Search;

/// <summary>Texte d'une fiche à transformer en embedding, et préfixes propres à certains modèles.</summary>
public static class SemanticText
{
    /// <summary>Description, puis réponses enregistrées depuis le chat (intitulé et contenu).</summary>
    public static string ForPhoto(string? description, IEnumerable<Annotation> annotations)
    {
        var sb = new StringBuilder(description?.Trim() ?? string.Empty);
        foreach (var a in annotations)
        {
            sb.Append("\n\n").Append(a.Title).Append(" : ").Append(a.Content.Trim());
        }
        return sb.ToString().Trim();
    }

    /// <summary>Version du calcul : la changer fait recalculer tous les embeddings.</summary>
    private const string Version = "v5-elements";

    /// <summary>Empreinte du texte : l'embedding est à refaire quand elle change.</summary>
    public static string Hash(string model, string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Version + "\n" + model + "\n" + text)));

    /// <summary>Intitulé de la ligne qui ajoute l'inventaire des éléments visibles au texte cherchable.</summary>
    public const string ElementsLabel = "Éléments visibles";

    /// <summary>
    /// Description suivie d'une ligne « Éléments visibles : a, b, c » (analyse détaillée du contenu), pour que la
    /// recherche et les embeddings tiennent compte de l'inventaire. Sans éléments, la description telle quelle.
    /// </summary>
    public static string? WithElements(string? description, IEnumerable<string> elements)
    {
        var items = elements.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim()).ToList();
        if (items.Count == 0)
        {
            return description;
        }
        var line = ElementsLabel + " : " + string.Join(", ", items);
        return string.IsNullOrWhiteSpace(description) ? line : description.TrimEnd() + "\n\n" + line;
    }

    private static readonly System.Text.RegularExpressions.Regex ElementsLine = new(
        @"^\s*[ée]l[ée]ments visibles\s*:\s*(?<e>.+)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>Ligne « Éléments visibles : … » ajoutée par <see cref="WithElements"/>, ou null.</summary>
    public static string? ElementsOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var m = ElementsLine.Match(text);
        return m.Success ? m.Groups["e"].Value.Trim() : null;
    }

    private static readonly System.Text.RegularExpressions.Regex KeywordsLine = new(
        @"^\s*(mots[- ]cl[ée]s|keywords|schlagw[öo]rter|palabras clave|parole chiave)\s*:\s*(?<k>.+)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>Ligne « Mots-clés : … » de la description et intitulés des réponses du chat, ou null.</summary>
    public static string? KeywordsOf(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }
        var m = KeywordsLine.Match(description);
        return m.Success ? m.Groups["k"].Value.Trim() : null;
    }

    private static readonly System.Text.RegularExpressions.Regex SubjectLine = new(
        @"^\s*(sujet principal|main subject|hauptmotiv|sujeto principal|soggetto principale|assunto principal|hoofdonderwerp)\s*:\s*(?<s>.+)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

    /// <summary>
    /// Sujet principal de la photo : la ligne « Sujet principal : … » de la description, ou à défaut sa première
    /// phrase (les descriptions commencent par le sujet), ou null. Sert à distinguer le sujet du décor.
    /// </summary>
    public static string? SubjectOf(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return null;
        }
        var m = SubjectLine.Match(description);
        if (m.Success)
        {
            return m.Groups["s"].Value.Trim();
        }
        var first = description.Trim();
        if (KeywordsLine.Match(first) is { Success: true, Index: 0 })
        {
            return null;
        }
        var end = first.IndexOfAny(['.', '!', '?', '\n']);
        return MainClause((end > 0 ? first[..end] : first).Trim());
    }

    /// <summary>
    /// Début de la première phrase, jusqu'à la première virgule ou au premier complément de décor
    /// (« sous un ciel bleu », « la tête levée vers le ciel », « devant des montagnes ») : c'est là qu'est le sujet.
    /// </summary>
    private static string MainClause(string sentence)
    {
        var cut = sentence.Length;
        var comma = sentence.IndexOfAny([',', ';', ':', '(']);
        if (comma > 0) cut = comma;
        foreach (var marker in DecorMarkers)
        {
            var i = sentence.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i > 0 && i < cut) cut = i;
        }
        return sentence[..cut].Trim();
    }

    private static readonly string[] DecorMarkers =
    [
        " sous ", " vers ", " devant ", " derrière ", " au-dessus ", " au dessus ", " en arrière-plan", " en arrière plan",
        " sur fond ", " au fond ", " dans un décor", " dans le décor", " avec en fond", " face à ", " contre un ", " contre le ",
        " under ", " in front of ", " behind ", " against ", " towards ", " in the background",
    ];

    /// <summary>Vrai si la description contient une vraie ligne « Sujet principal » (et pas seulement une première phrase).</summary>
    public static bool HasSubjectLine(string? description) => description is not null && SubjectLine.IsMatch(description);

    /// <summary>Certains modèles attendent un préfixe différent pour la question et pour les documents.</summary>
    public static string AsDocument(string model, string text) => Prefixes(model).Document + text;

    public static string AsQuery(string model, string text) => Prefixes(model).Query + text;

    private static (string Query, string Document) Prefixes(string model)
    {
        var m = model.ToLowerInvariant();
        if (m.Contains("nomic", StringComparison.Ordinal))
        {
            return ("search_query: ", "search_document: ");
        }
        if (m.Contains("e5", StringComparison.Ordinal))
        {
            return ("query: ", "passage: ");
        }
        return (string.Empty, string.Empty);
    }
}
