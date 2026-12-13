using System.Runtime.InteropServices;

namespace PhotoDeepView.Core.Similarity;

/// <summary>Critère de ressemblance choisi par l'utilisateur pour « Photos semblables ».</summary>
public enum SimilarityMode
{
    /// <summary>Tout à la fois : couleurs, composition, lumière, matière, et sujet si la description est connue.</summary>
    Overall = 0,
    Composition = 1,
    Light = 2,
    Colors = 3,
    /// <summary>Le sujet seul, d'après les descriptions (recherche en langage naturel).</summary>
    Subject = 4,
}

/// <summary>
/// Signature visuelle d'une photo, calculée en local et sans IA sur une image réduite (256 px) :
/// couleurs (histogramme teinte / saturation / luminosité), composition (répartition des clairs et des sombres
/// sur une grille 8 × 8, et format), lumière (histogramme des luminances, exposition, contraste) et matière
/// (orientation et densité des contours). Sert à « Photos semblables » et à la recherche par image.
/// </summary>
public static class ImageSignature
{
    // Découpage du vecteur (float32) : chaque bloc est comparé à part.
    private const int GreyBins = 4;                // pixels presque gris, par luminosité
    private const int HueBins = 8, SatBins = 2, ValBins = 3;
    private const int ColorLength = GreyBins + HueBins * SatBins * ValBins; // 52
    private const int GridSide = 8;
    private const int LayoutLength = GridSide * GridSide;                   // 64
    private const int LumaBins = 16;
    private const int LightLength = LumaBins + 2;                           // + moyenne, écart-type
    private const int OrientationBins = 8, EdgeGrid = 4;
    private const int TextureLength = OrientationBins + EdgeGrid * EdgeGrid; // 24

    private const int ColorStart = 0;
    private const int LayoutStart = ColorStart + ColorLength;
    private const int RatioIndex = LayoutStart + LayoutLength;
    private const int LightStart = RatioIndex + 1;
    private const int TextureStart = LightStart + LightLength;

    /// <summary>Longueur du vecteur ; une signature d'une autre longueur (autre version) est ignorée.</summary>
    public const int Length = TextureStart + TextureLength;

    /// <summary>Calcule la signature à partir de pixels RVB (3 octets par pixel, ligne par ligne).</summary>
    public static float[] FromRgb(ReadOnlySpan<byte> rgb, int width, int height)
    {
        if (width < 4 || height < 4 || rgb.Length < width * height * 3) throw new ArgumentException("Image trop petite.");
        var s = new float[Length];
        var n = width * height;
        var luma = new float[n];

        // Couleurs et histogramme des luminances.
        var color = new double[ColorLength];
        var lumaHist = new double[LumaBins];
        double sum = 0, sumSq = 0;
        for (var i = 0; i < n; i++)
        {
            double r = rgb[3 * i] / 255.0, g = rgb[3 * i + 1] / 255.0, b = rgb[3 * i + 2] / 255.0;
            var y = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            luma[i] = (float)y;
            sum += y;
            sumSq += y * y;
            lumaHist[Math.Min(LumaBins - 1, (int)(y * LumaBins))]++;

            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var sat = max <= 0 ? 0 : (max - min) / max;
            if (sat < 0.18 || max < 0.08)
            {
                color[Math.Min(GreyBins - 1, (int)(max * GreyBins))]++;
                continue;
            }
            var hue = Hue(r, g, b, max, min);
            var h = Math.Min(HueBins - 1, (int)(hue / 360.0 * HueBins));
            var sb = sat < 0.55 ? 0 : 1;
            var vb = Math.Min(ValBins - 1, (int)(max * ValBins));
            color[GreyBins + (h * SatBins + sb) * ValBins + vb]++;
        }
        WriteSqrtDistribution(color, s.AsSpan(ColorStart, ColorLength));
        WriteSqrtDistribution(lumaHist, s.AsSpan(LightStart, LumaBins));
        var mean = sum / n;
        s[LightStart + LumaBins] = (float)mean;
        s[LightStart + LumaBins + 1] = (float)Math.Sqrt(Math.Max(0, sumSq / n - mean * mean));

        // Composition : luminance moyenne par case, centrée et normée (où sont les clairs et les sombres).
        var layout = new double[LayoutLength];
        for (var cy = 0; cy < GridSide; cy++)
        {
            int y0 = cy * height / GridSide, y1 = Math.Max(y0 + 1, (cy + 1) * height / GridSide);
            for (var cx = 0; cx < GridSide; cx++)
            {
                int x0 = cx * width / GridSide, x1 = Math.Max(x0 + 1, (cx + 1) * width / GridSide);
                double cell = 0;
                for (var y = y0; y < y1; y++)
                    for (var x = x0; x < x1; x++)
                        cell += luma[y * width + x];
                layout[cy * GridSide + cx] = cell / ((y1 - y0) * (x1 - x0));
            }
        }
        var layoutMean = layout.Average();
        var norm = Math.Sqrt(layout.Sum(v => (v - layoutMean) * (v - layoutMean)));
        for (var i = 0; i < LayoutLength; i++) s[LayoutStart + i] = norm < 1e-6 ? 0 : (float)((layout[i] - layoutMean) / norm);
        s[RatioIndex] = (float)Math.Log((double)width / height);

        // Matière : orientation des contours (pondérée par leur force) et densité des contours par zone.
        var orientation = new double[OrientationBins];
        var edges = new double[EdgeGrid * EdgeGrid];
        var counts = new int[EdgeGrid * EdgeGrid];
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                double gx = luma[i + 1] - luma[i - 1], gy = luma[i + width] - luma[i - width];
                var mag = Math.Sqrt(gx * gx + gy * gy);
                var cell = Math.Min(EdgeGrid - 1, y * EdgeGrid / height) * EdgeGrid + Math.Min(EdgeGrid - 1, x * EdgeGrid / width);
                edges[cell] += mag;
                counts[cell]++;
                if (mag < 0.02) continue;
                var angle = Math.Atan2(gy, gx);
                if (angle < 0) angle += Math.PI; // orientation sans sens
                orientation[Math.Min(OrientationBins - 1, (int)(angle / Math.PI * OrientationBins))] += mag;
            }
        }
        WriteSqrtDistribution(orientation, s.AsSpan(TextureStart, OrientationBins));
        for (var i = 0; i < edges.Length; i++) s[TextureStart + OrientationBins + i] = counts[i] == 0 ? 0 : (float)Math.Min(1, edges[i] / counts[i] * 4);
        return s;
    }

    private static double Hue(double r, double g, double b, double max, double min)
    {
        var d = max - min;
        if (d <= 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    /// <summary>Distribution normalisée puis racine carrée : le produit scalaire de deux blocs est le coefficient de Bhattacharyya.</summary>
    private static void WriteSqrtDistribution(double[] counts, Span<float> target)
    {
        var total = counts.Sum();
        for (var i = 0; i < counts.Length; i++) target[i] = total <= 0 ? 0 : (float)Math.Sqrt(counts[i] / total);
    }

    /// <summary>Ressemblances partielles, de 0 (rien en commun) à 1 (identique).</summary>
    public readonly record struct Parts(double Colors, double Composition, double Light, double Texture);

    public static Parts Compare(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != Length || b.Length != Length) return new Parts(0, 0, 0, 0);
        var colors = Dot(a.Slice(ColorStart, ColorLength), b.Slice(ColorStart, ColorLength));

        var layout = (Dot(a.Slice(LayoutStart, LayoutLength), b.Slice(LayoutStart, LayoutLength)) + 1) / 2;
        var ratio = 1 - Math.Min(1, Math.Abs(a[RatioIndex] - b[RatioIndex]) / 0.8);
        var composition = 0.85 * layout + 0.15 * ratio;

        var histogram = Dot(a.Slice(LightStart, LumaBins), b.Slice(LightStart, LumaBins));
        var exposure = 1 - Math.Min(1, Math.Abs(a[LightStart + LumaBins] - b[LightStart + LumaBins]) * 2.5);
        var contrast = 1 - Math.Min(1, Math.Abs(a[LightStart + LumaBins + 1] - b[LightStart + LumaBins + 1]) * 4);
        var light = 0.5 * histogram + 0.3 * exposure + 0.2 * contrast;

        var orientation = Dot(a.Slice(TextureStart, OrientationBins), b.Slice(TextureStart, OrientationBins));
        double density = 0;
        for (var i = TextureStart + OrientationBins; i < Length; i++) density += Math.Abs(a[i] - b[i]);
        density = 1 - Math.Min(1, density / (EdgeGrid * EdgeGrid) * 3);
        var texture = 0.5 * orientation + 0.5 * density;

        return new Parts(Clamp(colors), Clamp(composition), Clamp(light), Clamp(texture));
    }

    /// <summary>
    /// Note globale de ressemblance (0 à 1) selon le critère choisi. <paramref name="subject"/> est la ressemblance
    /// des descriptions (0 à 1), ou null si l'une des deux photos n'en a pas.
    /// </summary>
    public static double Score(Parts p, double? subject, SimilarityMode mode)
    {
        (double c, double l, double li, double t, double s) w = mode switch
        {
            SimilarityMode.Composition => (0.05, 0.7, 0.1, 0.15, 0),
            SimilarityMode.Light => (0.15, 0.1, 0.7, 0.05, 0),
            SimilarityMode.Colors => (0.6, 0.05, 0.3, 0.05, 0),
            SimilarityMode.Subject => (0, 0, 0, 0, 1),
            _ => (0.25, 0.25, 0.2, 0.1, 0.2),
        };
        if (subject is null)
        {
            if (mode == SimilarityMode.Subject) return 0;
            var visual = w.c + w.l + w.li + w.t;
            return (w.c * p.Colors + w.l * p.Composition + w.li * p.Light + w.t * p.Texture) / visual;
        }
        return w.c * p.Colors + w.l * p.Composition + w.li * p.Light + w.t * p.Texture + w.s * subject.Value;
    }

    /// <summary>Ressemblance des descriptions à partir du cosinus de leurs embeddings (bge-m3 : ~0,35 sans rapport, ~0,9 très proche).</summary>
    public static double SubjectSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0;
        var norm = Math.Sqrt(Dot(a, a) * Dot(b, b));
        return norm == 0 ? 0 : Clamp((Dot(a, b) / norm - 0.35) / 0.55);
    }

    private static double Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        double d = 0;
        for (var i = 0; i < a.Length; i++) d += a[i] * b[i];
        return d;
    }

    private static double Clamp(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);

    public static byte[] ToBytes(float[] signature) => MemoryMarshal.AsBytes(signature.AsSpan()).ToArray();

    public static float[]? FromBytes(byte[]? bytes)
    {
        if (bytes is null || bytes.Length != Length * sizeof(float)) return null;
        return MemoryMarshal.Cast<byte, float>(bytes).ToArray();
    }
}
