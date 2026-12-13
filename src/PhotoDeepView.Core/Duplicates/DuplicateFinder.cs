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

    public static IReadOnlyList<DuplicateGroup> Find(IReadOnlyList<FingerprintRow> rows, int similarDistance = SimilarDistance)
    {
        var parent = Enumerable.Range(0, rows.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        void Union(int a, int b) => parent[Root(a)] = Root(b);

        // Fichiers identiques.
        foreach (var same in Enumerable.Range(0, rows.Count).GroupBy(i => rows[i].Sha256).Where(g => g.Count() > 1))
        {
            var first = same.First();
            foreach (var i in same.Skip(1)) Union(first, i);
        }

        // Images semblables : deux empreintes à 7 bits près ont forcément un octet identique sur les 8
        // (principe des tiroirs), on ne compare donc que les photos qui partagent un octet au même rang.
        var buckets = new Dictionary<(int, byte), List<int>>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (VisualFingerprint.IsUninformative(rows[i].Hash)) continue; // image unie : pas de ressemblance fiable
            for (var b = 0; b < 8; b++)
            {
                var key = (b, (byte)(rows[i].Hash >> (8 * b)));
                if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = [];
                list.Add(i);
            }
        }
        foreach (var list in buckets.Values.Where(l => l.Count > 1 && l.Count < 5000))
        {
            for (var x = 0; x < list.Count; x++)
                for (var y = x + 1; y < list.Count; y++)
                    if (VisualFingerprint.Distance(rows[list[x]].Hash, rows[list[y]].Hash) <= similarDistance)
                        Union(list[x], list[y]);
        }

        // Rafales : même appareil, prises consécutives à quelques secondes, images proches.
        var timed = Enumerable.Range(0, rows.Count).Where(i => rows[i].TakenAt is not null)
            .GroupBy(i => rows[i].Camera ?? string.Empty);
        foreach (var camera in timed)
        {
            var ordered = camera.OrderBy(i => rows[i].TakenAt).ToList();
            for (var k = 1; k < ordered.Count; k++)
            {
                int a = ordered[k - 1], b = ordered[k];
                if (rows[b].TakenAt - rows[a].TakenAt <= BurstGap
                    && !VisualFingerprint.IsUninformative(rows[a].Hash) && !VisualFingerprint.IsUninformative(rows[b].Hash)
                    && VisualFingerprint.Distance(rows[a].Hash, rows[b].Hash) <= BurstDistance)
                    Union(a, b);
            }
        }

        return Enumerable.Range(0, rows.Count)
            .GroupBy(Root)
            .Where(g => g.Count() > 1)
            .Select(g => MakeGroup(g.Select(i => rows[i]).ToList()))
            .OrderBy(g => g.Kind)
            .ThenByDescending(g => g.Members.Count)
            .ToList();
    }

    private static DuplicateGroup MakeGroup(List<FingerprintRow> members)
    {
        DuplicateKind kind;
        string reason;
        if (members.Select(m => m.Sha256).Distinct().Count() == 1)
        {
            kind = DuplicateKind.Identical;
            reason = L.T("Fichiers identiques : même contenu à des endroits différents.");
            // Garder de préférence la fiche la plus travaillée.
            members = [.. members.OrderByDescending(m => m.UserEdited).ThenByDescending(m => m.Described).ThenBy(m => m.Path, StringComparer.Ordinal)];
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
