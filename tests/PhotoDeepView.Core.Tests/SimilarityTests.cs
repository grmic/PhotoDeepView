using ImageMagick;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Similarity;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>v1.4 : recherche par image (signature visuelle locale et photos semblables).</summary>
public class SimilarityTests
{
    /// <summary>Scène en couleurs : ciel en dégradé, sol, soleil ; <paramref name="warm"/> la teinte en orange, <paramref name="gain"/> l'éclaircit ou l'assombrit.</summary>
    private static byte[] Scene(int w, int h, int layout, bool warm = false, double gain = 1)
    {
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double u = (double)x / w, v = (double)y / h;
                double r, g, b;
                var horizon = layout == 0 ? 0.6 : 0.3 + 0.4 * u; // horizon droit ou en diagonale
                if (v < horizon)
                {
                    (r, g, b) = (90 + 80 * v, 140 + 60 * v, 220); // ciel
                }
                else
                {
                    (r, g, b) = (60 + 30 * Math.Sin(u * 40), 110 + 30 * Math.Sin(v * 50), 50); // herbe texturée
                }
                var sun = layout == 0 ? (0.75, 0.2) : (0.2, 0.15);
                if (Math.Pow(u - sun.Item1, 2) + Math.Pow(v - sun.Item2, 2) < 0.01) (r, g, b) = (250, 240, 200);
                if (layout == 2 && u > 0.4 && u < 0.6 && v > 0.3) (r, g, b) = (40, 30, 30); // un arbre sombre au centre
                if (warm) (r, g, b) = (Math.Min(255, g * 1.3), g * 0.7, b * 0.3);
                var i = 3 * (y * w + x);
                rgb[i] = (byte)Math.Clamp(r * gain, 0, 255);
                rgb[i + 1] = (byte)Math.Clamp(g * gain, 0, 255);
                rgb[i + 2] = (byte)Math.Clamp(b * gain, 0, 255);
            }
        }
        return rgb;
    }

    private static float[] Signature(int w, int h, int layout, bool warm = false, double gain = 1) =>
        ImageSignature.FromRgb(Scene(w, h, layout, warm, gain), w, h);

    private static double Score(float[] a, float[] b, SimilarityMode mode = SimilarityMode.Overall) =>
        ImageSignature.Score(ImageSignature.Compare(a, b), null, mode);

    [Fact]
    public void The_same_scene_at_another_size_is_closer_than_another_scene()
    {
        var original = Signature(320, 240, 0);
        var resized = Signature(160, 120, 0);
        var other = Signature(320, 240, 1, warm: true);

        Assert.Equal(ImageSignature.Length, original.Length);
        Assert.True(Score(original, resized) > 0.9, $"redimensionnée : {Score(original, resized)}");
        Assert.True(Score(original, resized) > Score(original, other) + 0.1, $"autre : {Score(original, other)}");
        Assert.Equal(1, Score(original, original), 3);
    }

    [Fact]
    public void Each_mode_looks_at_its_own_criterion()
    {
        var reference = Signature(240, 180, 0);
        var warm = Signature(240, 180, 0, warm: true);      // même composition, autres couleurs
        var dark = Signature(240, 180, 0, gain: 0.35);       // même composition, autre lumière
        var otherLayout = Signature(240, 180, 2);            // mêmes couleurs, autre composition

        Assert.True(Score(reference, warm, SimilarityMode.Composition) > Score(reference, warm, SimilarityMode.Colors));
        Assert.True(Score(reference, dark, SimilarityMode.Composition) > Score(reference, dark, SimilarityMode.Light));
        Assert.True(Score(reference, otherLayout, SimilarityMode.Colors) > Score(reference, otherLayout, SimilarityMode.Composition));
    }

    [Fact]
    public void Subject_mode_uses_only_the_descriptions_and_overall_mixes_them_in()
    {
        var parts = new ImageSignature.Parts(0.5, 0.5, 0.5, 0.5);
        Assert.Equal(0, ImageSignature.Score(parts, null, SimilarityMode.Subject));
        Assert.Equal(0.9, ImageSignature.Score(parts, 0.9, SimilarityMode.Subject), 6);
        Assert.Equal(0.5, ImageSignature.Score(parts, null, SimilarityMode.Overall), 6);
        Assert.True(ImageSignature.Score(parts, 1, SimilarityMode.Overall) > 0.5);

        Assert.Equal(1, ImageSignature.SubjectSimilarity([1, 0, 0], [2, 0, 0]), 6); // cosinus, quelle que soit la norme
        Assert.Equal(0, ImageSignature.SubjectSimilarity([1, 0, 0], [0, 1, 0]));
        Assert.Equal(0, ImageSignature.SubjectSimilarity([1, 0], [1, 0, 0]));
    }

    [Fact]
    public void Signatures_survive_a_round_trip_and_foreign_lengths_are_ignored()
    {
        var signature = Signature(64, 48, 0);
        Assert.Equal(signature, ImageSignature.FromBytes(ImageSignature.ToBytes(signature)));
        Assert.Null(ImageSignature.FromBytes(null));
        var other = new float[ImageSignature.Length - 1];
        Assert.Equal(new ImageSignature.Parts(0, 0, 0, 0), ImageSignature.Compare(signature, other));
    }

    [Fact]
    public void Finder_ranks_the_database_and_never_proposes_the_reference()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        long Add(string name, float[]? signature, float[]? embedding = null)
        {
            db.UpsertPhoto(new Models.PhotoRecord { Path = "/p/" + name, Sha256 = name, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
            var id = db.GetByPath("/p/" + name)!.Id;
            if (signature is not null) db.SetFingerprint(id, new VisualFingerprint(1, 1) { Signature = signature });
            if (embedding is not null) db.UpsertEmbedding(id, "bge-m3", name, embedding);
            return id;
        }
        var reference = Add("ref.jpg", Signature(200, 150, 0), [1, 0, 0]);
        var copy = Add("copie.jpg", Signature(100, 75, 0), [0, 1, 0]);
        var other = Add("autre.jpg", Signature(200, 150, 1), [0.95f, 0.1f, 0]);
        Add("ancienne.jpg", null);

        Assert.Equal(1, db.CountWithoutVisualSignature());
        Assert.Equal(3, db.GetVisualSignatures().Count);
        Assert.Null(db.GetVisualSignature(db.GetByPath("/p/ancienne.jpg")!.Id));
        var stored = db.GetVisualSignature(reference)!;

        var hits = SimilarPhotoFinder.Find(db, stored, null, null, SimilarityMode.Overall, reference);
        Assert.Equal([copy, other], hits.Select(h => h.PhotoId));
        Assert.True(hits[0].Score > hits[1].Score);

        // « Sujet » ne regarde que les descriptions : « autre » parle de la même chose.
        var bySubject = SimilarPhotoFinder.Find(db, stored, [1, 0, 0], "bge-m3", SimilarityMode.Subject, reference);
        Assert.Equal(other, bySubject[0].PhotoId);
        Assert.DoesNotContain(bySubject, h => h.PhotoId == reference);
        Assert.Empty(SimilarPhotoFinder.Find(db, stored, null, "bge-m3", SimilarityMode.Subject, reference));
    }

    [Fact]
    public async Task The_fingerprinter_computes_a_signature_from_an_image_file()
    {
        using var tmp = new TempFolder();
        string Save(string name, int w, int h, int layout)
        {
            var path = Path.Combine(tmp.Path, name);
            using var image = new MagickImage(Scene(w, h, layout), new PixelReadSettings((uint)w, (uint)h, StorageType.Char, "RGB"));
            image.Format = MagickFormat.Jpeg;
            image.Quality = 85;
            image.Write(path);
            return path;
        }
        var ct = TestContext.Current.CancellationToken;
        var fingerprinter = new VisualFingerprinter();
        var a = (await fingerprinter.ComputeAsync(Save("a.jpg", 800, 600, 0), ct)).Signature!;
        var b = (await fingerprinter.ComputeAsync(Save("b.jpg", 400, 300, 0), ct)).Signature!;
        var c = (await fingerprinter.ComputeAsync(Save("c.jpg", 800, 600, 2), ct)).Signature!;

        Assert.True(Score(a, b) > 0.9, $"même photo : {Score(a, b)}");
        Assert.True(Score(a, b) > Score(a, c));
    }
}
