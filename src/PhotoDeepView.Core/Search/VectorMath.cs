using System.Runtime.InteropServices;

namespace PhotoDeepView.Core.Search;

/// <summary>Calculs sur les vecteurs : normalisation, similarité, stockage en BLOB.</summary>
public static class VectorMath
{
    /// <summary>Ramène le vecteur à une longueur 1 : la similarité cosinus devient un simple produit scalaire.</summary>
    public static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v)
        {
            sum += (double)x * x;
        }
        if (sum == 0)
        {
            return v;
        }
        var inv = (float)(1 / Math.Sqrt(sum));
        var r = new float[v.Length];
        for (var i = 0; i < v.Length; i++)
        {
            r[i] = v[i] * inv;
        }
        return r;
    }

    /// <summary>Similarité de deux vecteurs normalisés (−1 à 1). 0 si les tailles diffèrent.</summary>
    public static float Similarity(float[] a, float[] b)
    {
        if (a.Length != b.Length)
        {
            return 0f;
        }
        float dot = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
        }
        return dot;
    }

    public static byte[] ToBytes(float[] v) => MemoryMarshal.AsBytes(v.AsSpan()).ToArray();

    public static float[] FromBytes(byte[] bytes) => MemoryMarshal.Cast<byte, float>(bytes).ToArray();
}
