using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Lightroom;

/// <summary>Index en mémoire de tous les catalogues chargés : chemin normalisé → références.</summary>
public sealed class LightroomIndex(PathNormalizer normalizer)
{
    private readonly Dictionary<string, List<LightroomReference>> _byPath = new(StringComparer.Ordinal);

    public int Count => _byPath.Count;

    public void Add(IEnumerable<LightroomReference> references)
    {
        foreach (var reference in references)
        {
            var key = normalizer.Normalize(reference.FilePath);
            if (!_byPath.TryGetValue(key, out var list))
            {
                _byPath[key] = list = [];
            }
            list.Add(reference);
        }
    }

    /// <summary>Catalogues qui référencent cette photo (liste vide si aucun).</summary>
    public IReadOnlyList<LightroomReference> Find(string photoPath) =>
        _byPath.TryGetValue(normalizer.Normalize(photoPath), out var list) ? list : [];
}
