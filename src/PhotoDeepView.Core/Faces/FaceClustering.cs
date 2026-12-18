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
    public static IReadOnlyList<FaceCluster> Cluster(IReadOnlyList<FaceRow> faces, int minSize = 2, float threshold = ClusterThreshold)
    {
        var unnamed = faces.Where(f => f.PersonId is null && !f.Ignored).ToList();
        var parent = Enumerable.Range(0, unnamed.Count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        for (var a = 0; a < unnamed.Count; a++)
        {
            for (var b = a + 1; b < unnamed.Count; b++)
            {
                if (Root(a) != Root(b) && Similarity(unnamed[a].Embedding, unnamed[b].Embedding) >= threshold)
                {
                    parent[Root(a)] = Root(b);
                }
            }
        }
        return Enumerable.Range(0, unnamed.Count)
            .GroupBy(Root)
            .Where(g => g.Count() >= minSize)
            .Select(g => new FaceCluster(g.Select(i => unnamed[i]).OrderByDescending(f => f.Confidence).ToList()))
            .OrderByDescending(c => c.Faces.Count)
            .ToList();
    }

    /// <summary>
    /// Pour chaque visage non nommé, la personne nommée qui lui ressemble le plus (meilleure ressemblance avec
    /// un de ses visages), si elle dépasse le seuil et que l'utilisateur ne l'a pas déjà refusée.
    /// </summary>
    public static IReadOnlyList<FaceSuggestion> Suggest(IReadOnlyList<FaceRow> faces,
        IReadOnlySet<(long FaceId, long PersonId)> rejections, float threshold = SuggestionThreshold)
    {
        var named = faces.Where(f => f.PersonId is not null).GroupBy(f => f.PersonId!.Value).ToList();
        var suggestions = new List<FaceSuggestion>();
        if (named.Count == 0) return suggestions;
        foreach (var face in faces.Where(f => f.PersonId is null && !f.Ignored))
        {
            FaceSuggestion? best = null;
            foreach (var person in named)
            {
                if (rejections.Contains((face.Id, person.Key))) continue;
                var similarity = person.Max(p => Similarity(p.Embedding, face.Embedding));
                if (similarity >= threshold && (best is null || similarity > best.Similarity))
                {
                    best = new FaceSuggestion(face, person.Key, similarity);
                }
            }
            if (best is not null) suggestions.Add(best);
        }
        return suggestions.OrderByDescending(s => s.Similarity).ToList();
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
