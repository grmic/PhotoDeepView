using System.Text.RegularExpressions;

namespace PhotoDeepView.Core.Comparison;

public enum DiffKind
{
    Same,
    Removed,
    Added,
}

/// <summary>Morceau de texte d'une comparaison : commun aux deux textes, retiré de l'ancien ou ajouté dans le nouveau.</summary>
public sealed record DiffPart(DiffKind Kind, string Text);

/// <summary>Résultat d'une comparaison mot à mot.</summary>
public sealed record WordDiffResult(IReadOnlyList<DiffPart> Parts, double Similarity)
{
    /// <summary>Morceaux à afficher pour l'ancien texte (communs et retirés).</summary>
    public IEnumerable<DiffPart> OldSide => Parts.Where(p => p.Kind != DiffKind.Added);

    /// <summary>Morceaux à afficher pour le nouveau texte (communs et ajoutés).</summary>
    public IEnumerable<DiffPart> NewSide => Parts.Where(p => p.Kind != DiffKind.Removed);
}

/// <summary>
/// 2.8 : comparaison mot à mot de deux descriptions (plus longue sous-suite commune). Les espaces et la ponctuation
/// suivent le mot qui les précède ; majuscules et accents comptent, pour ne rien cacher à l'utilisateur.
/// </summary>
public static partial class WordDiff
{
    /// <summary>Au-delà, la comparaison détaillée coûterait trop : les textes sont montrés en entier.</summary>
    public const int MaxTokens = 3000;

    [GeneratedRegex(@"\w+[^\w]*|[^\w]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    public static IReadOnlyList<string> Tokenize(string? text) =>
        string.IsNullOrEmpty(text) ? [] : TokenRegex().Matches(text).Select(m => m.Value).ToList();

    public static WordDiffResult Compute(string? oldText, string? newText)
    {
        var a = Tokenize(oldText);
        var b = Tokenize(newText);
        if (a.Count == 0 && b.Count == 0) return new WordDiffResult([], 1);
        if (a.Count > MaxTokens || b.Count > MaxTokens)
        {
            var whole = new List<DiffPart>();
            if (!string.IsNullOrEmpty(oldText)) whole.Add(new DiffPart(DiffKind.Removed, oldText));
            if (!string.IsNullOrEmpty(newText)) whole.Add(new DiffPart(DiffKind.Added, newText));
            return new WordDiffResult(whole, string.Equals(oldText, newText, StringComparison.Ordinal) ? 1 : 0);
        }

        // Comparaison sur le mot sans espaces ni ponctuation finale, affichage avec.
        var ka = a.Select(Key).ToArray();
        var kb = b.Select(Key).ToArray();
        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        {
            for (var j = b.Count - 1; j >= 0; j--)
            {
                lcs[i, j] = ka[i] == kb[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var parts = new List<DiffPart>();
        void Add(DiffKind kind, string text)
        {
            if (parts.Count > 0 && parts[^1].Kind == kind) parts[^1] = parts[^1] with { Text = parts[^1].Text + text };
            else parts.Add(new DiffPart(kind, text));
        }
        int x = 0, y = 0;
        while (x < a.Count && y < b.Count)
        {
            if (ka[x] == kb[y])
            {
                if (a[x] == b[y])
                {
                    Add(DiffKind.Same, a[x]);
                }
                else
                {
                    // Même mot, ponctuation ou espaces différents après lui.
                    Add(DiffKind.Same, ka[x]);
                    if (a[x].Length > ka[x].Length) Add(DiffKind.Removed, a[x][ka[x].Length..]);
                    if (b[y].Length > kb[y].Length) Add(DiffKind.Added, b[y][kb[y].Length..]);
                }
                x++;
                y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                Add(DiffKind.Removed, a[x++]);
            }
            else
            {
                Add(DiffKind.Added, b[y++]);
            }
        }
        while (x < a.Count) Add(DiffKind.Removed, a[x++]);
        while (y < b.Count) Add(DiffKind.Added, b[y++]);

        var similarity = 2.0 * lcs[0, 0] / (a.Count + b.Count);
        return new WordDiffResult(parts, similarity);
    }

    private static string Key(string token)
    {
        var end = token.Length;
        while (end > 0 && !char.IsLetterOrDigit(token[end - 1])) end--;
        return end == 0 ? token : token[..end];
    }
}
