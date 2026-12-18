namespace PhotoDeepView.Core.Backup;

/// <summary>Un dossier racine de l'ancienne machine et son équivalent sur celle-ci.</summary>
public sealed record RootMapping(string From, string To);

/// <summary>
/// Remplace le dossier racine des chemins enregistrés (Mac → Windows, autre disque, autre nom d'utilisateur).
/// La comparaison ignore la casse et le sens des barres ; le reste du chemin prend le séparateur du nouveau dossier.
/// </summary>
public sealed class PathRemapper
{
    private readonly List<(string[] From, string To, char Separator, int Index)> _rules;

    public PathRemapper(IEnumerable<RootMapping> mappings)
    {
        _rules = mappings
            .Select((m, i) => (m, i))
            .Where(x => !string.IsNullOrWhiteSpace(x.m.From) && !string.IsNullOrWhiteSpace(x.m.To))
            .Select(x =>
            {
                var to = x.m.To.Trim();
                var separator = SeparatorOf(to);
                // Garde « / » ou « C:\ » tels quels, enlève seulement la barre finale d'un dossier.
                if (to.Length > 1 && (to[^1] is '/' or '\\') && !(to.Length == 3 && to[1] == ':')) to = to[..^1];
                return (Segments(x.m.From), to, separator, x.i);
            })
            .Where(r => r.Item1.Length > 0)
            .OrderByDescending(r => r.Item1.Length) // le dossier le plus précis l'emporte
            .ToList();
    }

    public bool IsEmpty => _rules.Count == 0;

    /// <summary>Nouveau chemin, ou null si le chemin n'est sous aucun des dossiers à remplacer.</summary>
    public string? Map(string path) => MapWithRule(path).Path;

    /// <summary>Nouveau chemin et numéro (dans la liste donnée au constructeur) de la correspondance appliquée ; (null, -1) sinon.</summary>
    public (string? Path, int Rule) MapWithRule(string path)
    {
        var segments = Segments(path);
        foreach (var (from, to, separator, index) in _rules)
        {
            if (segments.Length < from.Length) continue;
            var match = true;
            for (var i = 0; i < from.Length && match; i++)
            {
                match = string.Equals(segments[i], from[i], StringComparison.OrdinalIgnoreCase);
            }
            if (!match) continue;
            var rest = string.Join(separator, segments.Skip(from.Length));
            if (rest.Length == 0) return (to, index);
            return (to.EndsWith(separator) ? to + rest : to + separator + rest, index);
        }
        return (null, -1);
    }

    /// <summary>Séparateur d'un chemin : « \ » pour un chemin Windows (lettre de lecteur, partage réseau ou barres inverses), sinon « / ».</summary>
    public static char SeparatorOf(string path) =>
        (path.Length >= 2 && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Contains('\\') && !path.Contains('/'))
            ? '\\'
            : '/';

    internal static string[] Segments(string path) =>
        path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Dossiers racine qui couvrent ces photos : d'abord les dossiers de photos de l'utilisateur, puis, pour les autres,
    /// les dossiers communs (deux dossiers voisins sont réunis sous leur parent s'il n'est pas trop haut, comme /Users/nom).
    /// </summary>
    public static IReadOnlyList<(string Root, int Photos)> FindRoots(IEnumerable<string> paths, IEnumerable<string> preferred)
    {
        var preferredRoots = preferred.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.TrimEnd('/', '\\')).Distinct().ToList();
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var others = new List<string>();
        foreach (var path in paths)
        {
            var root = preferredRoots.Where(r => IsUnder(path, r)).OrderByDescending(r => r.Length).FirstOrDefault();
            if (root is null)
            {
                others.Add(path);
                continue;
            }
            counts[root] = counts.GetValueOrDefault(root) + 1;
        }

        // Dossiers des autres photos, réduits aux plus hauts, puis voisins réunis sous leur parent.
        var dirs = others.Select(DirectoryOf).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var roots = Reduce(dirs);
        bool changed;
        do
        {
            changed = false;
            foreach (var group in roots.GroupBy(DirectoryOf, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            {
                if (Segments(group.Key).Length < 3) continue;
                roots = Reduce(roots.Except(group).Append(group.Key).ToList());
                changed = true;
                break;
            }
        } while (changed);
        foreach (var path in others)
        {
            var root = roots.Where(r => IsUnder(path, r)).OrderByDescending(r => r.Length).FirstOrDefault() ?? DirectoryOf(path);
            counts[root] = counts.GetValueOrDefault(root) + 1;
        }
        return counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value)).ToList();
    }

    private static List<string> Reduce(List<string> dirs) =>
        dirs.Where(d => !dirs.Any(o => !string.Equals(o, d, StringComparison.OrdinalIgnoreCase) && IsUnder(d, o)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string DirectoryOf(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var i = trimmed.LastIndexOfAny(['/', '\\']);
        if (i < 0) return string.Empty;
        return i == 0 ? trimmed[..1] : trimmed[..i];
    }

    internal static bool IsUnder(string path, string root)
    {
        var p = Segments(path);
        var r = Segments(root);
        if (r.Length == 0 || p.Length <= r.Length) return false;
        for (var i = 0; i < r.Length; i++)
        {
            if (!string.Equals(p[i], r[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}
