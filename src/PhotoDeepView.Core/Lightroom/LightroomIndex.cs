using System.Text.RegularExpressions;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Lightroom;

/// <summary>
/// Index en mémoire de tous les catalogues chargés. Une photo indexée est reliée à un catalogue :
/// <list type="number">
/// <item>par son chemin exact ;</item>
/// <item>sinon par son nom de fichier sans extension (un JPEG exporté et le RAW du catalogue), en ignorant la casse
/// et les suffixes d'export courants (« -c », « -Modifier », « -Edit », « -2 »…), confirmé par la date de prise de vue :
/// mêmes noms, même date = certain ; date absente d'un côté = probable ; dates différentes = rejeté
/// (les noms comme _DSF1082 se répètent d'un appareil ou d'une année à l'autre).</item>
/// </list>
/// </summary>
public sealed partial class LightroomIndex(PathNormalizer normalizer)
{
    /// <summary>Écart toléré entre les dates (arrondis, secondes perdues à l'export).</summary>
    private static readonly TimeSpan DateTolerance = TimeSpan.FromSeconds(2);

    private readonly Dictionary<string, List<LightroomReference>> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<LightroomReference>> _byName = new(StringComparer.Ordinal);

    public int Count => _byPath.Count;

    public void Add(IEnumerable<LightroomReference> references)
    {
        foreach (var reference in references)
        {
            AddTo(_byPath, normalizer.Normalize(reference.FilePath), reference);
            AddTo(_byName, NameKey(reference.FilePath), reference);
        }
    }

    /// <summary>Catalogues qui référencent cette photo (liste vide si aucun), avec le degré de certitude.</summary>
    public IReadOnlyList<LightroomReference> Find(string photoPath, DateTime? takenAt = null, string? cameraModel = null)
    {
        var results = new List<LightroomReference>();
        if (_byPath.TryGetValue(normalizer.Normalize(photoPath), out var exact))
        {
            results.AddRange(exact.Select(r => r with { Match = LightroomMatch.ExactPath }));
        }

        if (_byName.TryGetValue(NameKey(photoPath), out var sameName))
        {
            foreach (var r in sameName)
            {
                if (results.Any(e => e.CatalogPath == r.CatalogPath && e.LightroomFileId == r.LightroomFileId))
                {
                    continue; // déjà trouvé par le chemin
                }
                if (!string.IsNullOrWhiteSpace(cameraModel) && !string.IsNullOrWhiteSpace(r.CameraModel)
                    && !string.Equals(cameraModel.Trim(), r.CameraModel.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    continue; // autre appareil
                }
                if (takenAt is { } t && r.CaptureTime is { } c)
                {
                    if ((t - c).Duration() <= DateTolerance)
                    {
                        results.Add(r with { Match = LightroomMatch.NameAndDate });
                    }
                    continue; // dates différentes : homonyme
                }
                results.Add(r with { Match = LightroomMatch.NameOnly });
            }
        }
        return results;
    }

    /// <summary>Nom de fichier sans dossier, sans extension, sans suffixe d'export, en minuscules.</summary>
    internal static string NameKey(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path.Replace('\\', '/').Split('/')[^1]);
        name = name.Normalize(System.Text.NormalizationForm.FormC).ToLowerInvariant().Trim();
        while (true)
        {
            var stripped = ExportSuffix().Replace(name, string.Empty);
            // On garde au moins le numéro de la photo : « DSC-01 » reste « dsc-01 », pas « dsc ».
            if (stripped == name || stripped.Length == 0 || !stripped.Any(char.IsDigit))
            {
                return name;
            }
            name = stripped;
        }
    }

    [GeneratedRegex(@"([-_ ](c|modifier|modifié|modifie|edit|edited|copie|copy|hdr|pano|export|\d{1,2})| \(\d+\))$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ExportSuffix();

    private static void AddTo(Dictionary<string, List<LightroomReference>> map, string key, LightroomReference r)
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = [];
        }
        list.Add(r);
    }
}
