using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Backup;

/// <summary>Résultat d'une correspondance « ancien dossier → nouveau dossier » avant de l'appliquer.</summary>
public sealed record MappingRowPreview(RootMapping Mapping, int Photos, int Found, int Missing, int Unchecked, int Conflicts, int Catalogs, int CatalogsFound);

/// <summary>Aperçu d'une table de correspondance : ce qui sera retrouvé, ce qui manquera, et les conflits.</summary>
public sealed record MappingPreview(
    IReadOnlyList<MappingRowPreview> Rows,
    int TotalPhotos,
    int UnchangedFound,
    IReadOnlyList<(string Root, int Photos)> Unresolved,
    int Catalogs,
    int CatalogsFound,
    IReadOnlyList<string> CatalogsMissing)
{
    public int Found => Rows.Sum(r => r.Found) + UnchangedFound;

    public int Conflicts => Rows.Sum(r => r.Conflicts);

    public int UnresolvedPhotos => Unresolved.Sum(u => u.Photos);
}

/// <summary>
/// 2.7 : table de correspondance des emplacements. Avant d'adapter les chemins (base importée d'un autre ordinateur,
/// disque renommé, photos rangées ailleurs), on montre pour chaque dossier combien de photos et de catalogues
/// Lightroom seront retrouvés, ce qui restera introuvable et les chemins qui entreraient en conflit.
/// Ne fait que lire le disque.
/// </summary>
public static class LocationMapping
{
    /// <summary>
    /// Calcule l'aperçu. <paramref name="exists"/> vérifie un fichier (remplaçable pour les tests). Un chemin réseau Windows
    /// (\\serveur\…) n'est vérifié que si <paramref name="allowNetwork"/> : le contacter présenterait l'identité de la session.
    /// </summary>
    public static MappingPreview Preview(IReadOnlyList<string> photoPaths, IReadOnlyList<string> catalogPaths, IReadOnlyList<RootMapping> mappings,
        IEnumerable<string> preferredRoots, bool allowNetwork = false, Func<string, bool>? exists = null, CancellationToken cancellationToken = default)
    {
        exists ??= File.Exists;
        var remapper = new PathRemapper(mappings);
        bool Check(string path, out bool known)
        {
            known = allowNetwork || !PhotoDatabase.IsNetworkPath(path);
            return known && exists(path);
        }

        var final = new Dictionary<string, int>(StringComparer.Ordinal);
        var mapped = new (string? Path, int Rule)[photoPaths.Count];
        for (var i = 0; i < photoPaths.Count; i++)
        {
            mapped[i] = remapper.MapWithRule(photoPaths[i]);
            var target = mapped[i].Path ?? photoPaths[i];
            final[target] = final.GetValueOrDefault(target) + 1;
        }

        var photos = new int[mappings.Count];
        var found = new int[mappings.Count];
        var missing = new int[mappings.Count];
        var unchecked_ = new int[mappings.Count];
        var conflicts = new int[mappings.Count];
        var unresolved = new List<string>();
        var unchangedFound = 0;
        for (var i = 0; i < photoPaths.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (path, rule) = mapped[i];
            if (rule < 0)
            {
                if (Check(photoPaths[i], out _)) unchangedFound++;
                else unresolved.Add(photoPaths[i]);
                continue;
            }
            photos[rule]++;
            if (final[path!] > 1)
            {
                conflicts[rule]++;
                continue;
            }
            if (Check(path!, out var known)) found[rule]++;
            else if (!known) unchecked_[rule]++;
            else missing[rule]++;
        }

        var catalogs = new int[mappings.Count];
        var catalogsFound = new int[mappings.Count];
        var catalogsMissing = new List<string>();
        var catalogsFoundTotal = 0;
        foreach (var catalog in catalogPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var (path, rule) = remapper.MapWithRule(catalog);
            if (rule >= 0) catalogs[rule]++;
            if (Check(path ?? catalog, out _))
            {
                catalogsFoundTotal++;
                if (rule >= 0) catalogsFound[rule]++;
            }
            else
            {
                catalogsMissing.Add(path ?? catalog);
            }
        }

        var rows = mappings.Select((m, i) => new MappingRowPreview(m, photos[i], found[i], missing[i], unchecked_[i], conflicts[i], catalogs[i], catalogsFound[i])).ToList();
        return new MappingPreview(rows, photoPaths.Count, unchangedFound, PathRemapper.FindRoots(unresolved, preferredRoots),
            catalogPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count(), catalogsFoundTotal, catalogsMissing);
    }

    /// <summary>
    /// Propose un nouveau dossier pour un ancien : la correspondance déjà utilisée pour ce dossier, sinon le dossier
    /// lui-même s'il existe ici, sinon un dossier du même nom parmi <paramref name="candidates"/> (dossiers de photos actuels).
    /// </summary>
    public static string? Suggest(string from, IEnumerable<RootMapping> remembered, IEnumerable<string> candidates)
    {
        if (remembered.LastOrDefault(m => string.Equals(m.From.TrimEnd('/', '\\'), from.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase)) is { } known)
        {
            return known.To;
        }
        if (!PhotoDatabase.IsNetworkPath(from) && Directory.Exists(from)) return null; // déjà en place
        var name = PathRemapper.Segments(from).LastOrDefault();
        if (name is null) return null;
        return candidates.Where(c => !PhotoDatabase.IsNetworkPath(c))
            .FirstOrDefault(c => string.Equals(PathRemapper.Segments(c).LastOrDefault(), name, StringComparison.OrdinalIgnoreCase) && Directory.Exists(c));
    }
}
