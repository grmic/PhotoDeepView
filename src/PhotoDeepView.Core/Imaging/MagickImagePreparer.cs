using ImageMagick;
using PhotoDeepView.Core.Scanning;

namespace PhotoDeepView.Core.Imaging;

/// <summary>
/// Prépare toute image reconnue pour le modèle vision, en JPEG réduit :
/// <list type="bullet">
/// <item>RAW : aperçu JPEG intégré (rapide) ; à défaut, développement par Magick.NET (LibRaw).</item>
/// <item>HEIC, TIFF : décodage par Magick.NET (libheif, libtiff), identique sur macOS et Windows.</item>
/// <item>JPEG, PNG, WebP : simplement réduits.</item>
/// </list>
/// L'orientation EXIF est appliquée, pour que le modèle voie l'image à l'endroit.
/// </summary>
public sealed class MagickImagePreparer(int maxLongSide = 1536, uint jpegQuality = 85) : IImagePreparer
{
    public bool CanPrepare(string path) => SupportedFormats.IsSupported(path);

    public async Task<PreparedImage> PrepareAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => Prepare(path, bytes), cancellationToken).ConfigureAwait(false);
    }

    internal PreparedImage Prepare(string path, byte[] bytes)
    {
        using var image = Load(path, bytes);
        image.AutoOrient();
        image.Resize(new MagickGeometry((uint)maxLongSide, (uint)maxLongSide) { Greater = true });
        image.Strip();
        image.Quality = jpegQuality;
        image.Format = MagickFormat.Jpeg;
        return new PreparedImage(image.ToByteArray(), "image/jpeg");
    }

    private static MagickImage Load(string path, byte[] bytes)
    {
        if (SupportedFormats.IsRaw(path))
        {
            var preview = EmbeddedJpegExtractor.ExtractLargest(bytes);
            if (preview is not null)
            {
                var image = new MagickImage(preview);
                // L'aperçu n'a souvent pas sa propre orientation : on reprend celle du RAW.
                if (image.Orientation == Orientation.Undefined)
                {
                    image.Orientation = RawOrientation(bytes, path);
                }
                return image;
            }
        }

        var settings = new MagickReadSettings { Format = FormatFor(path) };
        return new MagickImage(bytes, settings);
    }

    private static Orientation RawOrientation(byte[] bytes, string path)
    {
        try
        {
            using var info = new MagickImage();
            info.Ping(bytes, new MagickReadSettings { Format = FormatFor(path) });
            return info.Orientation;
        }
        catch (MagickException)
        {
            return Orientation.Undefined;
        }
    }

    private static MagickFormat FormatFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".heic" or ".heif" => MagickFormat.Heic,
        ".dng" => MagickFormat.Dng,
        ".cr2" => MagickFormat.Cr2,
        ".cr3" => MagickFormat.Cr3,
        ".nef" => MagickFormat.Nef,
        ".arw" => MagickFormat.Arw,
        ".raf" => MagickFormat.Raf,
        ".orf" => MagickFormat.Orf,
        ".rw2" => MagickFormat.Rw2,
        ".pef" => MagickFormat.Pef,
        ".srw" => MagickFormat.Srw,
        _ => MagickFormat.Unknown,
    };
}
