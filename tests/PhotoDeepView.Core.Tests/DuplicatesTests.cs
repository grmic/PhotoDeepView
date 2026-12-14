using ImageMagick;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>v0.4 : empreintes visuelles, doublons, photos semblables et rafales.</summary>
public class DuplicatesTests
{
    /// <summary>Une « scène » synthétique, échantillonnée à la taille voulue (même image, autre définition).</summary>
    private static byte[] Scene(int w, int h, int seed)
    {
        var gray = new byte[w * h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double u = (double)x / w, v = (double)y / h;
                var value = 128 + 60 * Math.Sin((u * 3 + seed) * Math.PI * (1 + seed % 3)) + 50 * Math.Cos((v * 2 + seed * 0.7) * Math.PI);
                if (seed % 2 == 0 && u > 0.6 && v < 0.4) value = 230; // un objet clair
                gray[y * w + x] = (byte)Math.Clamp(value, 0, 255);
            }
        }
        return gray;
    }

    private static byte[] BoxBlur(byte[] gray, int w, int h, int radius)
    {
        var result = new byte[gray.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                int sum = 0, n = 0;
                for (var dy = -radius; dy <= radius; dy++)
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h) continue;
                        sum += gray[yy * w + xx];
                        n++;
                    }
                result[y * w + x] = (byte)(sum / n);
            }
        }
        return result;
    }

    private static byte[] AddNoise(byte[] gray, int seed)
    {
        var random = new Random(seed);
        return gray.Select(g => (byte)Math.Clamp(g + random.Next(-40, 41), 0, 255)).ToArray();
    }

    [Fact]
    public void Same_image_at_another_size_has_a_close_hash_and_another_image_does_not()
    {
        var big = VisualFingerprint.FromGray(Scene(256, 192, 2), 256, 192);
        var small = VisualFingerprint.FromGray(Scene(120, 90, 2), 120, 90);
        var other = VisualFingerprint.FromGray(Scene(256, 192, 5), 256, 192);

        Assert.True(VisualFingerprint.Distance(big.Hash, small.Hash) <= DuplicateFinder.SimilarDistance);
        Assert.True(VisualFingerprint.Distance(big.Hash, other.Hash) > DuplicateFinder.BurstDistance);
        Assert.Equal(0, VisualFingerprint.Distance(big.Hash, big.Hash));
        Assert.Throws<ArgumentException>(() => VisualFingerprint.FromGray(new byte[1], 1, 1));
    }

    [Fact]
    public void A_sharp_image_scores_higher_than_its_blurred_copy()
    {
        var sharp = AddNoise(Scene(160, 120, 2), 1);
        var blurred = BoxBlur(sharp, 160, 120, 3);
        var a = VisualFingerprint.FromGray(sharp, 160, 120);
        var b = VisualFingerprint.FromGray(blurred, 160, 120);
        Assert.True(a.Sharpness > b.Sharpness * 3);
        Assert.True(VisualFingerprint.Distance(a.Hash, b.Hash) <= DuplicateFinder.SimilarDistance,
            $"distance {VisualFingerprint.Distance(a.Hash, b.Hash)}");
    }

    [Fact]
    public void Smooth_gradients_are_told_apart_and_blank_images_are_never_similar()
    {
        static byte[] Gradient(int w, int h, bool vertical, bool reverse)
        {
            var g = new byte[w * h];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var t = vertical ? (double)y / h : (double)x / w;
                    g[y * w + x] = (byte)(reverse ? 255 - 200 * t : 30 + 200 * t);
                }
            return g;
        }
        var skyDown = VisualFingerprint.FromGray(Gradient(160, 120, vertical: true, reverse: true), 160, 120);
        var skyUp = VisualFingerprint.FromGray(Gradient(160, 120, vertical: true, reverse: false), 160, 120);
        var sideways = VisualFingerprint.FromGray(Gradient(160, 120, vertical: false, reverse: true), 160, 120);
        // Ciel clair en haut et lumière venant de la gauche : deux images sans détail, mais bien distinctes.
        Assert.True(VisualFingerprint.Distance(skyDown.Hash, sideways.Hash) > DuplicateFinder.BurstDistance);
        // Dégradé qui s'éclaircit vers le bas : rien que des « plus sombre que le voisin », empreinte vide, jamais regroupée.
        Assert.True(VisualFingerprint.IsUninformative(skyUp.Hash));

        var blank = VisualFingerprint.FromGray(new byte[160 * 120], 160, 120);
        Assert.True(VisualFingerprint.IsUninformative(blank.Hash));
        Assert.Empty(DuplicateFinder.Find([Row(1, "a", blank.Hash), Row(2, "b", blank.Hash)]));
    }

    private static FingerprintRow Row(long id, string sha, ulong hash, double sharpness = 10, long size = 1000,
        DateTimeOffset? taken = null, string? camera = null, bool described = false, bool edited = false) =>
        new(id, $"/p/{id}.jpg", sha, hash, sharpness, size, taken, camera, described, edited);

    [Fact]
    public void Finder_groups_identical_files_similar_images_and_bursts_and_suggests_the_best()
    {
        var t = new DateTimeOffset(2026, 7, 14, 10, 0, 0, TimeSpan.Zero);
        const ulong h = 0xF0F0_1234_ABCD_5555UL;
        const ulong B = 0xA5A5_A5A5_5A5A_5A5AUL; // base des rafales : une empreinte presque vide serait ignorée
        var rows = new List<FingerprintRow>
        {
            // Identiques : la fiche modifiée à la main est gardée.
            Row(1, "same", 0x1111_1111_1111_1111UL),
            Row(2, "same", 0x1111_1111_1111_1111UL, edited: true),
            Row(3, "same", 0x1111_1111_1111_1111UL, described: true),
            // Semblables : 3 bits d'écart, la plus nette est suggérée.
            Row(10, "a", h, sharpness: 50, size: 900),
            Row(11, "b", h ^ 0b111, sharpness: 200, size: 300),
            // Rafale : même appareil, 1 s d'écart, 12 bits d'écart.
            Row(20, "r1", B ^ 0x0000_0000_0000_0FFFUL, sharpness: 30, taken: t, camera: "X-T5"),
            Row(21, "r2", B ^ 0x0000_0000_0000_0000UL, sharpness: 90, taken: t.AddSeconds(1), camera: "X-T5"),
            Row(22, "r3", B ^ 0x0000_0000_00FF_0000UL, sharpness: 60, taken: t.AddSeconds(2), camera: "X-T5"),
            // Même seconde mais autre appareil et image très différente : seule.
            Row(30, "z", B ^ 0xFFFF_FFFF_FFFF_0000UL, taken: t.AddSeconds(1), camera: "Autre"),
            // Même appareil 10 minutes plus tard, image différente : seule.
            Row(31, "y", B ^ 0x0F0F_0000_0000_0000UL, taken: t.AddMinutes(10), camera: "X-T5"),
        };

        var groups = DuplicateFinder.Find(rows);
        Assert.Equal([DuplicateKind.Identical, DuplicateKind.Similar, DuplicateKind.Burst], groups.Select(g => g.Kind));

        var identical = groups[0];
        Assert.Equal(2, identical.Best.Id);
        Assert.Equal([2, 3, 1], identical.Members.Select(m => m.Id));

        var similar = groups[1];
        Assert.Equal(11, similar.Best.Id);
        // Netteté presque égale (export réduit) : le fichier le plus lourd est suggéré.
        var close = DuplicateFinder.Find([Row(40, "o", h, sharpness: 38, size: 5_000_000), Row(41, "w", h ^ 1, sharpness: 40, size: 200_000)]);
        Assert.Equal(40, Assert.Single(close).Best.Id);
        Assert.Equal(2, similar.Members.Count);

        var burst = groups[2];
        Assert.Equal([21, 22, 20], burst.Members.Select(m => m.Id));
        Assert.Contains("Rafale", burst.Reason);

        Assert.DoesNotContain(groups.SelectMany(g => g.Members), m => m.Id is 30 or 31);
        Assert.Empty(DuplicateFinder.Find([]));
    }

    [Fact]
    public void Fingerprints_are_stored_including_hashes_with_the_high_bit_set()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var taken = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        db.UpsertPhoto(new Models.PhotoRecord
        {
            Path = "/p/a.jpg", Sha256 = "a", SizeBytes = 42, ModifiedUtc = DateTimeOffset.UnixEpoch,
            TakenAt = taken, CameraModel = "X-T5", Description = "Une plage.",
        });
        db.UpsertPhoto(new Models.PhotoRecord { Path = "/p/b.jpg", Sha256 = "b", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        var a = db.GetByPath("/p/a.jpg")!.Id;
        var b = db.GetByPath("/p/b.jpg")!.Id;

        Assert.Equal([a, b], db.IdsWithoutFingerprint());
        Assert.False(db.HasFingerprint(a));
        db.SetFingerprint(a, new VisualFingerprint(0x8000_0000_0000_0001UL, 123.5) { Signature = new float[Similarity.ImageSignature.Length], Colors = [] });

        Assert.True(db.HasFingerprint(a));
        Assert.Equal([b], db.IdsWithoutFingerprint());
        var row = Assert.Single(db.GetFingerprints());
        Assert.Equal(0x8000_0000_0000_0001UL, row.Hash);
        Assert.Equal(123.5, row.Sharpness);
        Assert.Equal(42, row.SizeBytes);
        Assert.Equal(taken, row.TakenAt);
        Assert.Equal("X-T5", row.Camera);
        Assert.True(row.Described);
        Assert.False(row.UserEdited);
    }

    [Fact]
    public async Task Indexing_computes_fingerprints_and_finds_a_resized_copy()
    {
        using var tmp = new TempFolder();
        var folder = Path.Combine(tmp.Path, "photos");
        Directory.CreateDirectory(folder);
        void Save(string name, int w, int h, int seed)
        {
            using var image = new MagickImage(Scene(w, h, seed), new PixelReadSettings((uint)w, (uint)h, StorageType.Char, "I"));
            image.Format = MagickFormat.Jpeg;
            image.Quality = 85;
            image.Write(Path.Combine(folder, name));
        }
        Save("original.jpg", 800, 600, 2);
        Save("export.jpg", 400, 300, 2);
        Save("autre.jpg", 800, 600, 5);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;

        await new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null,
            new VisionSettings(), null) { Fingerprinter = new VisualFingerprinter() }.RunAsync(folder, null, ct);

        Assert.Empty(db.IdsWithoutFingerprint());
        var group = Assert.Single(DuplicateFinder.Find(db.GetFingerprints()));
        Assert.Equal(DuplicateKind.Similar, group.Kind);
        Assert.Equal(["export.jpg", "original.jpg"], group.Members.Select(m => Path.GetFileName(m.Path)).Order());
    }
}
