using System.Numerics;
using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Duplicates;

/// <summary>
/// Empreinte visuelle d'une photo, calculée en local sans IA : un hachage perceptuel (dHash 64 bits, insensible
/// à la taille, à la compression et aux petites retouches) et une mesure de netteté (variance du laplacien).
/// </summary>
public readonly record struct VisualFingerprint(ulong Hash, double Sharpness)
{
    /// <summary>Signature visuelle (couleurs, composition, lumière, matière) pour « Photos semblables » ; null si non calculée.</summary>
    public float[]? Signature { get; init; }

    /// <summary>Couleurs dominantes ; null si non calculées.</summary>
    public IReadOnlyList<ColorAnalysis.DominantColor>? Colors { get; init; }

    /// <summary>Nombre de bits différents entre deux empreintes : 0 = même image, ≤ 7 = très semblables.</summary>
    public static int Distance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    /// <summary>
    /// Calcule l'empreinte à partir de pixels en niveaux de gris (une valeur 0–255 par pixel, ligne par ligne).
    /// </summary>
    public static VisualFingerprint FromGray(ReadOnlySpan<byte> gray, int width, int height)
    {
        if (width < 2 || height < 2 || gray.Length < width * height) throw new ArgumentException("Image trop petite.");
        return new VisualFingerprint(DHash(gray, width, height), LaplacianVariance(gray, width, height));
    }

    /// <summary>
    /// dHash dans les deux sens (version 2) : 32 bits « plus clair que la case de droite » sur une grille 5 × 8,
    /// et 32 bits « plus clair que la case du dessous » sur une grille 8 × 5. Le sens vertical distingue les images
    /// sans détail horizontal (ciel, mer, dégradés), que le seul sens horizontal confondait toutes.
    /// </summary>
    internal static ulong DHash(ReadOnlySpan<byte> gray, int width, int height)
    {
        ulong hash = 0;
        var bit = 0;
        Span<double> cells = stackalloc double[5 * 8];
        Average(gray, width, height, 5, 8, cells);
        for (var cy = 0; cy < 8; cy++)
            for (var cx = 0; cx < 4; cx++, bit++)
                if (cells[cy * 5 + cx] > cells[cy * 5 + cx + 1]) hash |= 1UL << bit;
        Average(gray, width, height, 8, 5, cells);
        for (var cy = 0; cy < 4; cy++)
            for (var cx = 0; cx < 8; cx++, bit++)
                if (cells[cy * 8 + cx] > cells[(cy + 1) * 8 + cx]) hash |= 1UL << bit;
        return hash;
    }

    /// <summary>Moyenne des pixels par case d'une grille <paramref name="columns"/> × <paramref name="rows"/>.</summary>
    private static void Average(ReadOnlySpan<byte> gray, int width, int height, int columns, int rows, Span<double> cells)
    {
        for (var cy = 0; cy < rows; cy++)
        {
            int y0 = cy * height / rows, y1 = Math.Max(y0 + 1, (cy + 1) * height / rows);
            for (var cx = 0; cx < columns; cx++)
            {
                int x0 = cx * width / columns, x1 = Math.Max(x0 + 1, (cx + 1) * width / columns);
                double sum = 0;
                for (var y = y0; y < y1; y++)
                    for (var x = x0; x < x1; x++)
                        sum += gray[y * width + x];
                cells[cy * columns + cx] = sum / ((y1 - y0) * (x1 - x0));
            }
        }
    }

    /// <summary>
    /// Empreinte presque vide (image unie, ou presque) : elle ne dit rien de l'image et ne sert pas à trouver des photos semblables.
    /// </summary>
    public static bool IsUninformative(ulong hash) => BitOperations.PopCount(hash) <= 3;

    /// <summary>Netteté : variance du laplacien (plus elle est grande, plus l'image est nette).</summary>
    internal static double LaplacianVariance(ReadOnlySpan<byte> gray, int width, int height)
    {
        double sum = 0, sumSq = 0;
        var n = 0;
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var i = y * width + x;
                double lap = gray[i - 1] + gray[i + 1] + gray[i - width] + gray[i + width] - 4 * gray[i];
                sum += lap;
                sumSq += lap * lap;
                n++;
            }
        }
        if (n == 0) return 0;
        var mean = sum / n;
        return sumSq / n - mean * mean;
    }
}

/// <summary>Calcule l'empreinte visuelle d'un fichier (RAW : aperçu embarqué), réduite à 256 px.</summary>
public sealed class VisualFingerprinter
{
    private readonly MagickImagePreparer _preparer = new(maxLongSide: 256, jpegQuality: 95);

    public bool CanCompute(string path) => _preparer.CanPrepare(path);

    public async Task<VisualFingerprint> ComputeAsync(string path, CancellationToken cancellationToken = default)
    {
        var image = await _preparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
        using var magick = new ImageMagick.MagickImage(image.Bytes, ImageMagick.MagickFormat.Jpeg);
        var width = (int)magick.Width;
        var height = (int)magick.Height;
        var rgb = magick.ToByteArray(ImageMagick.MagickFormat.Rgb);
        return VisualFingerprint.FromGray(magick.ToByteArray(ImageMagick.MagickFormat.Gray), width, height) with
        {
            Signature = Similarity.ImageSignature.FromRgb(rgb, width, height),
            Colors = Core.ColorAnalysis.DominantColors.FromRgb(rgb, width, height),
        };
    }
}
