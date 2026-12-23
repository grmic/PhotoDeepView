using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Imaging;

/// <summary>Détermine si une photo est en couleur, en noir et blanc, ou monochrome virée (sépia, cyanotype…).</summary>
public interface IColorAnalyzer
{
    Task<ColorMode> AnalyzeAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Couleur et, sur la même image réduite, indice sur la nature de l'image (2.10 ; null si l'analyseur ne le sait pas).</summary>
    async Task<(ColorMode Mode, Nature.NatureClue? Look)> AnalyzeWithLookAsync(string path, CancellationToken cancellationToken = default) =>
        (await AnalyzeAsync(path, cancellationToken).ConfigureAwait(false), null);
}

/// <summary>
/// Analyse déterministe des pixels, sans IA : l'image est réduite (256 px), puis on mesure pour chaque pixel
/// sa « chrominance » (écart à un gris de même luminosité, composantes Cb/Cr) et sa teinte.
/// <list type="bullet">
/// <item>Presque aucun pixel coloré → noir et blanc.</item>
/// <item>Des pixels colorés, mais tous de la même teinte et peu saturés → monochrome viré.</item>
/// <item>Sinon → couleur.</item>
/// </list>
/// </summary>
public sealed class ColorAnalyzer : IColorAnalyzer
{
    /// <summary>Chrominance (0–181) en dessous de laquelle un pixel est considéré comme gris.</summary>
    internal const double GrayChroma = 6;

    private readonly MagickImagePreparer _preparer = new(maxLongSide: 256, jpegQuality: 95);

    public async Task<ColorMode> AnalyzeAsync(string path, CancellationToken cancellationToken = default) =>
        (await AnalyzeWithLookAsync(path, cancellationToken).ConfigureAwait(false)).Mode;

    public async Task<(ColorMode Mode, Nature.NatureClue? Look)> AnalyzeWithLookAsync(string path, CancellationToken cancellationToken = default)
    {
        var image = await _preparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
        using var magick = new ImageMagick.MagickImage(image.Bytes, ImageMagick.MagickFormat.Jpeg);
        var rgb = magick.ToByteArray(ImageMagick.MagickFormat.Rgb);
        return (Classify(rgb), Nature.ImageLook.Classify(rgb, (int)magick.Width, (int)magick.Height));
    }

    /// <summary>Classe des pixels RGB 8 bits entrelacés (R, G, B, R, G, B…).</summary>
    internal static ColorMode Classify(ReadOnlySpan<byte> rgb)
    {
        var count = rgb.Length / 3;
        if (count == 0) return ColorMode.Unknown;

        int chromatic = 0;
        double sumCos = 0, sumSin = 0, sumChroma = 0;
        for (var i = 0; i < count; i++)
        {
            double r = rgb[3 * i], g = rgb[3 * i + 1], b = rgb[3 * i + 2];
            var y = 0.299 * r + 0.587 * g + 0.114 * b;
            // Les ombres et hautes lumières extrêmes ont une teinte peu fiable : on les ignore.
            if (y < 12 || y > 245) continue;
            var cb = 0.564 * (b - y);
            var cr = 0.713 * (r - y);
            var chroma = Math.Sqrt(cb * cb + cr * cr);
            if (chroma < GrayChroma) continue;

            chromatic++;
            sumChroma += chroma;
            // Moyenne circulaire de la teinte, pondérée par la chrominance.
            sumCos += cb;
            sumSin += cr;
        }

        var chromaticShare = (double)chromatic / count;
        if (chromaticShare < 0.01)
        {
            return ColorMode.BlackAndWhite;
        }

        // Concentration de la teinte : 1 = une seule teinte partout, 0 = teintes dispersées.
        var concentration = Math.Sqrt(sumCos * sumCos + sumSin * sumSin) / sumChroma;
        var meanChroma = sumChroma / chromatic;
        // Seuils réglés sur des virages sépia forts (chrominance ~40, concentration ~0,99). Une photo très monochrome
        // (coucher de soleil tout orange) peut être classée « virée » : l'utilisateur peut corriger dans la fiche.
        return concentration > 0.96 && meanChroma < 60 ? ColorMode.Toned : ColorMode.Color;
    }
}
