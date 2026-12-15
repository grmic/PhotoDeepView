using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhotoDeepView.Core.Locations;

/// <summary>
/// Un emplacement indexé : un dossier ou un disque de la liste à indexer, ou un site web (son dossier de cache).
/// </summary>
/// <param name="Root">Dossier racine, tel qu'il est enregistré (les photos dont le chemin commence par lui en font partie).</param>
/// <param name="Label">Nom affiché : le dossier, ou l'adresse du site.</param>
/// <param name="IsWebSite">Site web indexé (ses images sont dans le cache de PhotoDeepView).</param>
/// <param name="Online">Le dossier est accessible (faux : disque débranché, partage réseau absent).</param>
/// <param name="Count">Nombre de photos de la base dans cet emplacement.</param>
public sealed record PhotoLocation(string Root, string Label, bool IsWebSite, bool Online, int Count);

/// <summary>
/// Filtre « Emplacements » de la recherche : seules les photos des emplacements cochés sont affichées.
/// <see cref="IncludeOthers"/> garde aussi les photos qui ne sont dans aucun emplacement connu
/// (dossier retiré de la liste, base importée d'un autre ordinateur…).
/// </summary>
public sealed record LocationFilter(IReadOnlyList<string> Roots, bool IncludeOthers)
{
    /// <summary>Comparaison des chemins : sans tenir compte de la casse sous Windows et macOS (systèmes de fichiers habituels).</summary>
    public static StringComparison PathComparison { get; } =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Racine sous la forme « dossier + séparateur » (« D:\Photos\ », « /Volumes/Photos/ »), pour qu'un dossier
    /// « Photos » ne contienne pas les photos du dossier voisin « Photos 2024 ».
    /// </summary>
    public static string NormalizeRoot(string root)
    {
        var trimmed = root.Trim();
        if (trimmed.Length == 0) return trimmed;
        if (trimmed.EndsWith(Path.DirectorySeparatorChar) || trimmed.EndsWith(Path.AltDirectorySeparatorChar)) return trimmed;
        return trimmed + Path.DirectorySeparatorChar;
    }

    /// <summary>Vrai si le fichier <paramref name="path"/> est dans le dossier <paramref name="root"/> (ou un de ses sous-dossiers).</summary>
    public static bool IsUnder(string? path, string root)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrWhiteSpace(root)) return false;
        var prefix = NormalizeRoot(root);
        if (path.StartsWith(prefix, PathComparison)) return true;
        // Séparateur de l'autre système (base venue de Windows ouverte sur Mac, ou l'inverse).
        var alt = prefix[..^1] + (prefix[^1] == '\\' ? '/' : '\\');
        return path.StartsWith(alt, PathComparison);
    }

    /// <summary>
    /// Vrai si la photo passe le filtre. <paramref name="allRoots"/> : tous les emplacements connus,
    /// pour savoir si une photo est « ailleurs ».
    /// </summary>
    public bool Accepts(string path, IReadOnlyList<string> allRoots)
    {
        if (Roots.Any(r => IsUnder(path, r))) return true;
        return IncludeOthers && !allRoots.Any(r => IsUnder(path, r));
    }

    /// <summary>Filtre qui n'élimine rien : tous les emplacements cochés, et les autres photos.</summary>
    public bool IsEverything(IReadOnlyList<string> allRoots) =>
        IncludeOthers && allRoots.All(r => Roots.Any(s => string.Equals(NormalizeRoot(s), NormalizeRoot(r), PathComparison)));

    private sealed record Stored(
        [property: JsonPropertyName("roots")] List<string> Roots,
        [property: JsonPropertyName("others")] bool Others);

    /// <summary>Forme enregistrée avec une collection intelligente.</summary>
    public string Serialize() => JsonSerializer.Serialize(new Stored([.. Roots], IncludeOthers));

    /// <summary>Relit un filtre enregistré ; null si le texte est vide ou illisible (= pas de filtre).</summary>
    public static LocationFilter? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json);
            if (stored?.Roots is null) return null;
            return new LocationFilter(stored.Roots.Where(r => !string.IsNullOrWhiteSpace(r)).ToList(), stored.Others);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Nombre de photos par emplacement, et nombre de photos qui ne sont dans aucun (dernier élément du résultat : « autres »).
    /// Une photo dans deux emplacements imbriqués (« C:\ » et « C:\Photos ») compte dans les deux.
    /// </summary>
    public static (int[] PerRoot, int Others) Count(IEnumerable<string> paths, IReadOnlyList<string> roots)
    {
        var counts = new int[roots.Count];
        var others = 0;
        foreach (var path in paths)
        {
            var found = false;
            for (var i = 0; i < roots.Count; i++)
            {
                if (!IsUnder(path, roots[i])) continue;
                counts[i]++;
                found = true;
            }
            if (!found) others++;
        }
        return (counts, others);
    }
}
