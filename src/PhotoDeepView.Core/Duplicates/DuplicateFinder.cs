using PhotoDeepView.Core.Localization;
namespace PhotoDeepView.Core.Duplicates;

/// <summary>Ce qu'on sait d'une photo pour la comparer aux autres.</summary>
public sealed record FingerprintRow(long Id, string Path, string Sha256, ulong Hash, double Sharpness, long SizeBytes,
    DateTimeOffset? TakenAt, string? Camera, bool Described, bool UserEdited);

public enum DuplicateKind
{
    /// <summary>Fichiers identiques (même contenu, SHA-256), à des endroits différents.</summary>
    Identical,

    /// <summary>Même image, autre fichier : export, recadrage léger, autre taille ou compression.</summary>
    Similar,

    /// <summary>Rafale : photos prises à quelques secondes d'intervalle par le même appareil, presque pareilles.</summary>
    Burst,
}

/// <summary>Un groupe de doublons ou de photos semblables. <see cref="Members"/> commence par la photo suggérée.</summary>
public sealed record DuplicateGroup(DuplicateKind Kind, IReadOnlyList<FingerprintRow> Members, string Reason)
{
    public FingerprintRow Best => Members[0];

    /// <summary>
    /// Le même fichier figure plusieurs fois dans l'index, sous des chemins qui ne diffèrent que par la casse ou les
    /// séparateurs (2.10.13) : ce n'est pas une vraie copie sur le disque.
    /// </summary>
    public bool IndexedTwice { get; init; }
}

/// <summary>
/// Regroupe les doublons et les photos semblables d'après leur empreinte visuelle, sans jamais rien supprimer :
/// le logiciel suggère la meilleure photo de chaque groupe (la plus nette, puis la plus grande), l'utilisateur décide.
/// </summary>
public static class DuplicateFinder
{
    /// <summary>Distance de hachage maximale pour « même image ».</summary>
    public const int SimilarDistance = 7;

    /// <summary>Distance maximale entre deux vues d'une même rafale (le sujet bouge un peu).</summary>
    public const int BurstDistance = 16;

    /// <summary>Écart maximal entre deux prises d'une même rafale.</summary>
    public static readonly TimeSpan BurstGap = TimeSpan.FromSeconds(3);

    /// <summary>Durée maximale couverte par une rafale, depuis sa première photo.</summary>
    public static readonly TimeSpan MaxBurstSpan = TimeSpan.FromSeconds(30);

    public static IReadOnlyList<DuplicateGroup> Find(IReadOnlyList<FingerprintRow> rows, int similarDistance = SimilarDistance)
    {
        // Fichiers identiques (même SHA-256) : une seule « unité », comparée une seule fois aux autres.
        var units = Enumerable.Range(0, rows.Count).GroupBy(i => rows[i].Sha256, StringComparer.Ordinal)
            .Select(g => g.ToArray()).ToArray();
        FingerprintRow Rep(int u) => rows[units[u][0]];

        var parent = Enumerable.Range(0, units.Length).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        void Union(int a, int b) => parent[Root(a)] = Root(b);

        // Images semblables : deux empreintes à 7 bits près ont forcément un octet identique sur les 8
        // (principe des tiroirs), on ne compare donc que les photos qui partagent un octet au même rang.
        var buckets = new Dictionary<(int, byte), List<int>>();
        for (var u = 0; u < units.Length; u++)
        {
            if (VisualFingerprint.IsUninformative(Rep(u).Hash)) continue; // image unie : pas de ressemblance fiable
            for (var b = 0; b < 8; b++)
            {
                var key = (b, (byte)(Rep(u).Hash >> (8 * b)));
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = [];
                list.Add(u);
            }
        }
        foreach (var list in buckets.Values.Where(l => l.Count > 1 && l.Count < 5000))
        {
            for (var x = 0; x < list.Count; x++)
                for (var y = x + 1; y < list.Count; y++)
                    if (VisualFingerprint.Distance(Rep(list[x]).Hash, Rep(list[y]).Hash) <= similarDistance)
                        Union(list[x], list[y]);
        }

        // Rafales : même appareil, prises consécutives à quelques secondes, images proches.
        var timed = Enumerable.Range(0, units.Length).Where(u => Rep(u).TakenAt is not null)
            .GroupBy(u => Rep(u).Camera ?? string.Empty);
        foreach (var camera in timed)
        {
            var ordered = camera.OrderBy(u => Rep(u).TakenAt).ToList();
            for (var k = 1; k < ordered.Count; k++)
            {
                FingerprintRow a = Rep(ordered[k - 1]), b = Rep(ordered[k]);
                if (b.TakenAt - a.TakenAt <= BurstGap && IsBurstPair(a, b)) Union(ordered[k - 1], ordered[k]);
            }
        }

        // 2.10.13 : la ressemblance n'est pas transitive. A proche de B, B proche de C… finissait par réunir des milliers
        // de photos sans rapport dans un seul groupe. Chaque ensemble relié est donc redécoupé autour d'une photo de
        // référence : un groupe ne garde que les photos proches de sa référence elle-même.
        var groups = new List<DuplicateGroup>();
        foreach (var component in Enumerable.Range(0, units.Length).GroupBy(Root))
        {
            var remaining = component.OrderBy(u => Rep(u).TakenAt ?? DateTimeOffset.MaxValue).ThenBy(u => u).ToList();
            while (remaining.Count > 0)
            {
                var seed = Rep(remaining[0]);
                var taken = new List<int>();
                var rest = new List<int>();
                foreach (var u in remaining)
                {
                    var row = Rep(u);
                    var join = taken.Count == 0 || IsClose(seed, row, similarDistance) || IsBurstWith(seed, row, taken.Select(Rep));
                    (join ? taken : rest).Add(u);
                }
                remaining = rest;
                var members = taken.SelectMany(u => units[u]).Select(i => rows[i]).ToList();
                if (members.Count > 1) groups.Add(MakeGroup(members));
            }
        }
        return groups.OrderBy(g => g.Kind).ThenByDescending(g => g.Members.Count).ToList();
    }

    private static bool IsBurstPair(FingerprintRow a, FingerprintRow b) =>
        !VisualFingerprint.IsUninformative(a.Hash) && !VisualFingerprint.IsUninformative(b.Hash)
        && VisualFingerprint.Distance(a.Hash, b.Hash) <= BurstDistance;

    /// <summary>Même image que la référence <paramref name="seed"/> du groupe.</summary>
    private static bool IsClose(FingerprintRow seed, FingerprintRow other, int similarDistance) =>
        !VisualFingerprint.IsUninformative(seed.Hash) && !VisualFingerprint.IsUninformative(other.Hash)
        && VisualFingerprint.Distance(seed.Hash, other.Hash) <= similarDistance;

    /// <summary>
    /// Suite de la rafale de la référence : même appareil, au plus <see cref="MaxBurstSpan"/> après elle, et proche d'une
    /// photo déjà prise dans le groupe à quelques secondes près (le sujet bouge peu à peu au fil de la rafale).
    /// </summary>
    private static bool IsBurstWith(FingerprintRow seed, FingerprintRow other, IEnumerable<FingerprintRow> taken)
    {
        if (seed.TakenAt is not { } start || other.TakenAt is not { } at) return false;
        var camera = other.Camera ?? string.Empty;
        if ((seed.Camera ?? string.Empty) != camera || (at - start).Duration() > MaxBurstSpan) return false;
        return taken.Any(m => m.TakenAt is { } t && (m.Camera ?? string.Empty) == camera && (at - t).Duration() <= BurstGap
                              && IsBurstPair(m, other));
    }

    /// <summary>
    /// Clé d'un chemin pour reconnaître le même fichier écrit autrement : casse, séparateurs « / » et « \ »,
    /// forme Unicode (macOS décompose les accents). Windows et macOS ignorent la casse des noms de fichiers.
    /// </summary>
    public static string PathKey(string path) =>
        path.Replace('\\', '/').Normalize(System.Text.NormalizationForm.FormC).ToUpperInvariant();

    private static DuplicateGroup MakeGroup(List<FingerprintRow> members)
    {
        DuplicateKind kind;
        string reason;
        if (members.Select(m => m.Sha256).Distinct().Count() == 1)
        {
            kind = DuplicateKind.Identical;
            var twice = members.Select(m => PathKey(m.Path)).Distinct().Count() < members.Count;
            reason = twice
                ? L.T("Même fichier indexé plusieurs fois : son chemin est écrit de deux façons (majuscules, séparateurs). Ce n'est pas une copie sur le disque : retirez les autres de l'index.")
                : L.T("Fichiers identiques : même contenu à des endroits différents.");
            // Garder de préférence la fiche la plus travaillée.
            members = [.. members.OrderByDescending(m => m.UserEdited).ThenByDescending(m => m.Described).ThenBy(m => m.Path, StringComparer.Ordinal)];
            return new DuplicateGroup(kind, members, reason) { IndexedTwice = twice };
        }
        else
        {
            var times = members.Where(m => m.TakenAt is not null).Select(m => m.TakenAt!.Value).ToList();
            var burst = times.Count == members.Count && members.Select(m => m.Camera).Distinct().Count() == 1
                && times.Max() - times.Min() <= TimeSpan.FromSeconds(BurstGap.TotalSeconds * members.Count);
            kind = burst ? DuplicateKind.Burst : DuplicateKind.Similar;
            reason = burst
                ? L.F("Rafale : {0} photos prises en {1:0} s. La plus nette est suggérée.", members.Count, (times.Max() - times.Min()).TotalSeconds)
                : L.T("Même image dans plusieurs fichiers (export, autre taille ou retouche légère). La plus nette, puis la plus grande, est suggérée.");
            // Netteté à 15 % près : égalité, c'est alors le fichier le plus lourd (meilleure définition) qui l'emporte.
            var sharpest = members.Max(m => m.Sharpness);
            members = [.. members.OrderByDescending(m => m.Sharpness >= sharpest * 0.85)
                .ThenByDescending(m => m.Sharpness >= sharpest * 0.85 ? m.SizeBytes : 0)
                .ThenByDescending(m => m.Sharpness).ThenBy(m => m.Path, StringComparer.Ordinal)];
        }
        return new DuplicateGroup(kind, members, reason);
    }
}
