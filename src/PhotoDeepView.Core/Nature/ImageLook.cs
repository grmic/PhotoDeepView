namespace PhotoDeepView.Core.Nature;

/// <summary>
/// Analyse locale de l'image réduite (256 px), sans IA : un indice faible, utilisé quand ni les métadonnées
/// ni le modèle ne disent rien. Les dessins et graphismes ont des aplats et peu de nuances ; une page de document
/// est claire avec des traits sombres ; une photo a beaucoup de nuances (même en noir et blanc).
/// </summary>
public static class ImageLook
{
    /// <summary>Classe des pixels RGB 8 bits entrelacés de l'image réduite ; null si rien de net.</summary>
    public static NatureClue? Classify(ReadOnlySpan<byte> rgb, int width, int height)
    {
        var count = width * height;
        if (count < 64 || rgb.Length < count * 3) return null;

        // Histogramme des luminances et part des pixels identiques à leurs voisins (aplats).
        Span<int> levels = stackalloc int[256];
        var luma = new byte[count];
        long light = 0, dark = 0, chroma = 0;
        for (var i = 0; i < count; i++)
        {
            int r = rgb[3 * i], g = rgb[3 * i + 1], b = rgb[3 * i + 2];
            var y = (byte)Math.Clamp((299 * r + 587 * g + 114 * b + 500) / 1000, 0, 255);
            luma[i] = y;
            levels[y]++;
            if (y > 215) light++;
            else if (y < 90) dark++;
            chroma += Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
        }

        long flat = 0, pairs = 0;
        for (var row = 0; row < height - 1; row++)
        {
            for (var col = 0; col < width - 1; col++)
            {
                var i = row * width + col;
                pairs++;
                if (Math.Abs(luma[i] - luma[i + 1]) <= 1 && Math.Abs(luma[i] - luma[i + width]) <= 1) flat++;
            }
        }

        var minShare = Math.Max(1, count / 1000); // une nuance compte si elle couvre au moins 0,1 % de l'image
        var used = 0;
        var sorted = new int[256];
        for (var v = 0; v < 256; v++)
        {
            if (levels[v] >= minShare) used++;
            sorted[v] = levels[v];
        }
        Array.Sort(sorted);
        Array.Reverse(sorted);
        var top8 = sorted.Take(8).Sum() / (double)count;
        var flatShare = pairs == 0 ? 0 : flat / (double)pairs;
        var lightShare = light / (double)count;
        var darkShare = dark / (double)count;
        var meanChroma = chroma / (double)count;

        if (lightShare >= 0.6 && darkShare is >= 0.01 and <= 0.3 && meanChroma < 25 && flatShare >= 0.45)
        {
            return new NatureClue(ImageNature.Document, 0.5, NatureSource.Analysis, "page");
        }
        if (used <= 48 && top8 >= 0.6 && flatShare >= 0.5)
        {
            return new NatureClue(ImageNature.Illustration, 0.55, NatureSource.Analysis, "flat");
        }
        if (used >= 120 && flatShare < 0.45 && top8 < 0.35)
        {
            return new NatureClue(ImageNature.Photo, 0.45, NatureSource.Analysis, "tones");
        }
        return null;
    }
}
