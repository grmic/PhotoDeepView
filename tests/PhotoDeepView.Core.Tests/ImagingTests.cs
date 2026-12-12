using ImageMagick;
using PhotoDeepView.Core.Imaging;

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
}
