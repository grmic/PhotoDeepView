namespace PhotoDeepView.Core.Lightroom;

/// <summary>
/// Rend comparables des chemins venant de Windows et de macOS :
/// séparateurs unifiés en « / », casse ignorée, correspondances de préfixes
/// (ex. « D:/Photos » ↔ « /Volumes/Photos ») définies par l'utilisateur.
/// </summary>
public sealed class PathNormalizer(IReadOnlyDictionary<string, string>? prefixMappings = null)
{
    private readonly IReadOnlyList<KeyValuePair<string, string>> _mappings =
        (prefixMappings ?? new Dictionary<string, string>())
            .Select(kv => KeyValuePair.Create(Clean(kv.Key), Clean(kv.Value)))
            .OrderByDescending(kv => kv.Key.Length)
            .ToList();

    public string Normalize(string path)
    {
        var cleaned = Clean(path);
        foreach (var (from, to) in _mappings)
        {
            if (cleaned.StartsWith(from, StringComparison.Ordinal)
                && (cleaned.Length == from.Length || cleaned[from.Length] == '/'))
            {
                return to + cleaned[from.Length..];
            }
        }
        return cleaned;
    }

    private static string Clean(string path) =>
        path.Replace('\\', '/').TrimEnd('/').Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant();
}
