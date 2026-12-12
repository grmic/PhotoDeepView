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
    private const string Version = "v2-keywords";

    /// <summary>Empreinte du texte : l'embedding est à refaire quand elle change.</summary>
    public static string Hash(string model, string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Version + "\n" + model + "\n" + text)));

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
