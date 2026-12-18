using System.Numerics.Tensors;

namespace PhotoDeepView.Core.Faces;

/// <summary>Un visage enregistré dans la base (sans sa vignette).</summary>
public sealed record FaceRow(long Id, long PhotoId, float X, float Y, float Width, float Height, float Confidence,
    float[] Embedding, long? PersonId, bool Ignored);

/// <summary>Une personne nommée par l'utilisateur.</summary>
public sealed record Person(long Id, string Name, int FaceCount, int PhotoCount);

/// <summary>Visages non nommés qui se ressemblent assez pour être, sans doute, la même personne.</summary>
public sealed record FaceCluster(IReadOnlyList<FaceRow> Faces);

/// <summary>Visage non nommé qui ressemble à une personne déjà nommée : à confirmer par l'utilisateur.</summary>
public sealed record FaceSuggestion(FaceRow Face, long PersonId, float Similarity);

/// <summary>
/// Regroupe les visages non nommés et propose des correspondances avec les personnes nommées.
/// Rien n'est jamais nommé automatiquement : l'utilisateur confirme chaque nom.
/// </summary>
public static class FaceClustering
{
    /// <summary>Ressemblance (cosinus des signatures ArcFace) à partir de laquelle deux visages sont regroupés.</summary>
    public const float ClusterThreshold = 0.45f;

    /// <summary>Ressemblance minimale pour proposer un visage non nommé comme une personne nommée.</summary>
    public const float SuggestionThreshold = 0.40f;

    /// <remarks>0 si une empreinte manque (archive anonymisée, 2.9) ou n'a pas la même taille.</remarks>
    public static float Similarity(float[] a, float[] b) => a.Length == 0 || a.Length != b.Length ? 0f : TensorPrimitives.Dot<float>(a, b);

    /// <summary>Groupes d'au moins <paramref name="minSize"/> visages non nommés et non ignorés, les plus grands d'abord.</summary>
    public static IReadOnlyList<FaceCluster> Cluster(IReadOnlyList<FaceRow> faces, int minSize = 2, float threshold = ClusterThreshold) =>
        Cluster(faces, null, out _, minSize, threshold);

    /// <summary>
    /// Même chose, en reprenant les groupes déjà calculés (<paramref name="cachedRoots"/> : visage → groupe) : seuls
    /// les visages qui n'y sont pas encore sont comparés, à tous les autres. Le calcul complet compare chaque paire
    /// de visages (n²/2) : il est fait sur une matrice contiguë, sur tous les cœurs. <paramref name="roots"/> reçoit
    /// le groupe de chaque visage non nommé, à garder pour la fois suivante.
    /// </summary>
    public static IReadOnlyList<FaceCluster> Cluster(IReadOnlyList<FaceRow> faces, IReadOnlyDictionary<long, long>? cachedRoots,
        out Dictionary<long, long> roots, int minSize = 2, float threshold = ClusterThreshold,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        var unnamed = faces.Where(f => f.PersonId is null && !f.Ignored && f.Embedding.Length > 0).ToList();
        var dim = unnamed.Count == 0 ? 0 : unnamed.GroupBy(f => f.Embedding.Length).MaxBy(g => g.Count())!.Key;
        unnamed = unnamed.Where(f => f.Embedding.Length == dim).ToList();
        // Les visages déjà groupés d'abord, puis les nouveaux : seuls ceux-ci sont comparés.
        var known = cachedRoots is null ? [] : unnamed.Where(f => cachedRoots.ContainsKey(f.Id)).ToList();
        var fresh = cachedRoots is null ? unnamed : unnamed.Where(f => !cachedRoots.ContainsKey(f.Id)).ToList();
        var ordered = known.Concat(fresh).ToList();
        var n = ordered.Count;
        var firstNew = known.Count;

        var matrix = new float[(long)n * dim];
        for (var i = 0; i < n; i++) ordered[i].Embedding.CopyTo(matrix, (long)i * dim);

        var parent = Enumerable.Range(0, n).ToArray();
        if (cachedRoots is not null)
        {
            // Groupes repris : chaque visage est rattaché au premier visage de son groupe.
            var firstOfGroup = new Dictionary<long, int>();
            for (var i = 0; i < firstNew; i++)
            {
                var group = cachedRoots[ordered[i].Id];
                if (firstOfGroup.TryGetValue(group, out var first)) parent[i] = first;
                else firstOfGroup[group] = i;
            }
        }

        long total = 0;
        for (var i = firstNew; i < n; i++) total += i;
        long done = 0;
        var lastReport = 0L;
        Parallel.For(firstNew, n, new ParallelOptions { CancellationToken = cancellationToken }, i =>
        {
            var row = matrix.AsSpan((int)((long)i * dim), dim);
            for (var j = 0; j < i; j++)
            {
                if (TensorPrimitives.Dot<float>(row, matrix.AsSpan((int)((long)j * dim), dim)) < threshold) continue;
                if (Find(parent, i) != Find(parent, j)) Union(parent, i, j);
            }
            var now = Interlocked.Add(ref done, i);
            if (progress is not null && total > 0 && now - Interlocked.Read(ref lastReport) > total / 100)
            {
                Interlocked.Exchange(ref lastReport, now);
                progress.Report((double)now / total);
            }
        });

        roots = new Dictionary<long, long>(n);
        var rootFace = new long[n];
        for (var i = 0; i < n; i++) rootFace[i] = ordered[Find(parent, i)].Id;
        for (var i = 0; i < n; i++) roots[ordered[i].Id] = rootFace[i];
        return Enumerable.Range(0, n)
            .GroupBy(i => rootFace[i])
            .Where(g => g.Count() >= minSize)
            .Select(g => new FaceCluster(g.Select(i => ordered[i]).OrderByDescending(f => f.Confidence).ToList()))
            .OrderByDescending(c => c.Faces.Count)
            .ToList();
    }

    /// <summary>Union-find sans verrou : les liens vont toujours vers le plus petit indice, il ne peut pas y avoir de cycle.</summary>
    private static int Find(int[] parent, int x)
    {
        while (true)
        {
            var p = Volatile.Read(ref parent[x]);
            if (p == x) return x;
            var gp = Volatile.Read(ref parent[p]);
            if (gp != p) Interlocked.CompareExchange(ref parent[x], gp, p); // raccourci du chemin
            x = gp;
        }
    }

    private static void Union(int[] parent, int a, int b)
    {
        while (true)
        {
            a = Find(parent, a);
            b = Find(parent, b);
            if (a == b) return;
            if (a < b) (a, b) = (b, a);
            if (Interlocked.CompareExchange(ref parent[a], b, a) == a) return;
        }
    }

    /// <summary>Visages d'une personne comparés au plus pour les suggestions (répartis sur toute sa liste).</summary>
    public const int SuggestionSamplesPerPerson = 64;

    /// <summary>
    /// Pour chaque visage non nommé, la personne nommée qui lui ressemble le plus (meilleure ressemblance avec
    /// un de ses visages), si elle dépasse le seuil et que l'utilisateur ne l'a pas déjà refusée. Pour une personne
    /// qui a beaucoup de visages, au plus <see cref="SuggestionSamplesPerPerson"/> d'entre eux, répartis sur toute
    /// la liste, sont comparés. Le calcul se fait sur tous les cœurs.
    /// </summary>
    public static IReadOnlyList<FaceSuggestion> Suggest(IReadOnlyList<FaceRow> faces,
        IReadOnlySet<(long FaceId, long PersonId)> rejections, float threshold = SuggestionThreshold, CancellationToken cancellationToken = default)
    {
        var named = faces.Where(f => f.PersonId is not null && f.Embedding.Length > 0).GroupBy(f => f.PersonId!.Value)
            .Select(g =>
            {
                var list = g.OrderBy(f => f.Id).ToList();
                var step = Math.Max(1, (list.Count + SuggestionSamplesPerPerson - 1) / SuggestionSamplesPerPerson);
                return (PersonId: g.Key, Samples: list.Where((_, i) => i % step == 0).Select(f => f.Embedding).ToArray());
            }).ToList();
        if (named.Count == 0) return [];
        var unnamed = faces.Where(f => f.PersonId is null && !f.Ignored && f.Embedding.Length > 0).ToList();
        var best = new FaceSuggestion?[unnamed.Count];
        Parallel.For(0, unnamed.Count, new ParallelOptions { CancellationToken = cancellationToken }, i =>
        {
            var face = unnamed[i];
            FaceSuggestion? found = null;
            foreach (var (personId, samples) in named)
            {
                if (rejections.Contains((face.Id, personId))) continue;
                var similarity = 0f;
                foreach (var sample in samples) similarity = Math.Max(similarity, Similarity(sample, face.Embedding));
                if (similarity >= threshold && (found is null || similarity > found.Similarity))
                {
                    found = new FaceSuggestion(face, personId, similarity);
                }
            }
            best[i] = found;
        });
        return best.OfType<FaceSuggestion>().OrderByDescending(s => s.Similarity).ToList();
    }

    /// <summary>Recouvrement de deux cadres (intersection sur union), pour garder les noms quand une photo est réanalysée.</summary>
    public static float Overlap(float ax, float ay, float aw, float ah, float bx, float by, float bw, float bh)
    {
        var ix = Math.Max(0, Math.Min(ax + aw, bx + bw) - Math.Max(ax, bx));
        var iy = Math.Max(0, Math.Min(ay + ah, by + bh) - Math.Max(ay, by));
        var inter = ix * iy;
        var union = aw * ah + bw * bh - inter;
        return union <= 0 ? 0 : inter / union;
    }

    internal static byte[] ToBlob(float[] vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        Buffer.BlockCopy(vector, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    internal static float[] FromBlob(byte[] bytes)
    {
        var vector = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, vector, 0, vector.Length * sizeof(float));
        return vector;
    }
}
