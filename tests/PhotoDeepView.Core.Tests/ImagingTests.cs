using ImageMagick;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Tests;

public class ImagingTests
{
    private static byte[] Jpeg(uint width, uint height)
    {
        using var image = new MagickImage(MagickColors.SteelBlue, width, height) { Format = MagickFormat.Jpeg, Quality = 80 };
        return image.ToByteArray();
    }

    /// <summary>Faux RAW : en-tête, vignette, données « JPEG sans perte » (SOF3), aperçu pleine taille, données de fin.</summary>
    private static byte[] FakeRaw(byte[] thumbnail, byte[] preview)
    {
        byte[] header = [0x49, 0x49, 0x2A, 0x00, 0x10, 0x00, 0x00, 0x00, 0xFF, 0xD8, 0xFF, 0x00];
        byte[] lossless = [0xFF, 0xD8, 0xFF, 0xC3, 0x00, 0x0B, 0x08, 0x10, 0x00, 0x10, 0x00, 0x01, 0x01, 0x11, 0x00, 0xFF, 0xD9];
        var tail = Enumerable.Repeat((byte)0xFF, 64).ToArray();
        return [.. header, .. thumbnail, .. lossless, .. preview, .. tail];
    }

    [Fact]
    public void Extractor_returns_the_largest_regular_jpeg()
    {
        var preview = Jpeg(1600, 1200);
        var raw = FakeRaw(Jpeg(160, 120), preview);

        var candidates = EmbeddedJpegExtractor.FindAll(raw);
        var largest = EmbeddedJpegExtractor.ExtractLargest(raw);

        Assert.Equal(2, candidates.Count);
        Assert.Equal(preview, largest);
    }

    [Fact]
    public void Extractor_ignores_previews_that_are_too_small()
    {
        Assert.Null(EmbeddedJpegExtractor.ExtractLargest(FakeRaw(Jpeg(160, 120), Jpeg(640, 480))));
    }

    [Fact]
    public async Task Preparer_uses_the_embedded_preview_of_a_raw_and_resizes_it()
    {
        using var tmp = new TempFolder();
        var path = tmp.File("IMG_0001.CR2", FakeRaw(Jpeg(160, 120), Jpeg(4000, 3000)));

        var prepared = await new MagickImagePreparer().PrepareAsync(path, TestContext.Current.CancellationToken);

        using var result = new MagickImage(prepared.Bytes);
        Assert.Equal("image/jpeg", prepared.MimeType);
        Assert.Equal((1536u, 1152u), (result.Width, result.Height));
    }

    [Fact]
    public async Task Preparer_converts_png_and_keeps_small_images_unchanged_in_size()
    {
        using var tmp = new TempFolder();
        using var png = new MagickImage(MagickColors.Orange, 800, 600) { Format = MagickFormat.Png };
        var path = tmp.File("a.png", png.ToByteArray());

        var prepared = await new MagickImagePreparer().PrepareAsync(path, TestContext.Current.CancellationToken);

        using var result = new MagickImage(prepared.Bytes);
        Assert.Equal(MagickFormat.Jpeg, result.Format);
        Assert.Equal((800u, 600u), (result.Width, result.Height));
    }

    [Fact]
    public async Task Preparer_applies_exif_orientation()
    {
        using var tmp = new TempFolder();
        using var jpg = new MagickImage(MagickColors.Green, 1200, 800) { Format = MagickFormat.Jpeg };
        // Balise EXIF Orientation = 6 : rotation de 90° à appliquer. ImageMagick l'écrit à partir des deux réglages.
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Orientation, (ushort)6);
        jpg.SetProfile(exif);
        jpg.Orientation = Orientation.RightTop;
        var path = tmp.File("portrait.jpg", jpg.ToByteArray());

        var prepared = await new MagickImagePreparer().PrepareAsync(path, TestContext.Current.CancellationToken);

        using var result = new MagickImage(prepared.Bytes);
        Assert.Equal((800u, 1200u), (result.Width, result.Height));
    }

    private static byte[] Pixels(int count, Func<int, (int R, int G, int B)> pixel)
    {
        var bytes = new byte[count * 3];
        for (var i = 0; i < count; i++)
        {
            var (r, g, b) = pixel(i);
            bytes[3 * i] = (byte)Math.Clamp(r, 0, 255);
            bytes[3 * i + 1] = (byte)Math.Clamp(g, 0, 255);
            bytes[3 * i + 2] = (byte)Math.Clamp(b, 0, 255);
        }
        return bytes;
    }

    [Fact]
    public void Classify_recognises_gray_toned_and_color_pixels()
    {
        var gray = Pixels(10_000, i => (i % 256, i % 256, i % 256));
        var sepia = Pixels(10_000, i => { var l = 20 + i % 210; return (l + 20, l + 5, l - 15); });
        var color = Pixels(10_000, i => i % 2 == 0 ? (200, 60, 60) : (60, 80, 200));
        // Photo grise avec quelques pixels bruités (compression JPEG) : reste noir et blanc.
        var noisyGray = Pixels(10_000, i => i % 200 == 0 ? (140, 120, 120) : (128, 128, 128));

        Assert.Equal(ColorMode.BlackAndWhite, ColorAnalyzer.Classify(gray));
        Assert.Equal(ColorMode.Toned, ColorAnalyzer.Classify(sepia));
        Assert.Equal(ColorMode.Color, ColorAnalyzer.Classify(color));
        Assert.Equal(ColorMode.BlackAndWhite, ColorAnalyzer.Classify(noisyGray));
    }

    [Fact]
    public async Task Analyzer_works_on_real_image_files()
    {
        using var tmp = new TempFolder();
        var ct = TestContext.Current.CancellationToken;

        // Dégradé de couleurs construit pixel par pixel (les générateurs « plasma: »… sont interdits par les règles de sécurité).
        var pixels = new byte[600 * 400 * 3];
        for (var y = 0; y < 400; y++)
        {
            for (var x = 0; x < 600; x++)
            {
                var i = (y * 600 + x) * 3;
                (pixels[i], pixels[i + 1], pixels[i + 2]) = ((byte)(x * 255 / 599), (byte)(y * 255 / 399), (byte)((x + y) % 256));
            }
        }
        using var colorful = new MagickImage(pixels, new MagickReadSettings { Format = MagickFormat.Rgb, Width = 600, Height = 400, Depth = 8 })
        {
            Format = MagickFormat.Jpeg,
        };
        using var bw = colorful.Clone();
        // Saturation à zéro (et non Grayscale(), qui passe l'image en niveaux de gris et empêche ensuite de la virer).
        bw.Modulate(new Percentage(100), new Percentage(0), new Percentage(100));
        using var toned = bw.Clone();
        toned.SepiaTone();

        var analyzer = new ColorAnalyzer();
        Assert.Equal(ColorMode.Color, await analyzer.AnalyzeAsync(tmp.File("c.jpg", colorful.ToByteArray()), ct));
        Assert.Equal(ColorMode.BlackAndWhite, await analyzer.AnalyzeAsync(tmp.File("bw.jpg", bw.ToByteArray()), ct));
        Assert.Equal(ColorMode.Toned, await analyzer.AnalyzeAsync(tmp.File("sepia.jpg", toned.ToByteArray()), ct));
    }
}
