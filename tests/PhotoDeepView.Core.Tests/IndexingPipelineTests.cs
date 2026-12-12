using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

public class IndexingPipelineTests
{
    private sealed class CountingVision : IVisionClient
    {
        public int Calls { get; private set; }

        public Task<string> ChatAsync(PreparedImage image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult("Un pixel solitaire.");
        }
    }

    /// <summary>Ne prépare que les PNG, pour tester le cas d'un format non convertible.</summary>
    private sealed class PngOnlyPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        public async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            new(await File.ReadAllBytesAsync(path, ct), "image/png");
    }

    private static IndexingPipeline CreatePipeline(PhotoDatabase db, IVisionClient vision, LightroomIndex? index = null) =>
        new(db, new PhotoScanner(), new PhotoMetadataReader(), new PngOnlyPreparer(), vision, new VisionSettings(), index);

    [Fact]
    public async Task Reindexing_a_modified_file_keeps_user_edits()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var pipeline = CreatePipeline(db, vision);
        var ct = TestContext.Current.CancellationToken;

        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);
        var id = db.GetByPath(a)!.Id;
        db.UpdateByUser(id, "Ma description à moi", null, "Leica M6", 48.85, 2.35);

        File.WriteAllBytes(a, [.. TempFolder.TinyPng, 0, 0]); // le fichier change
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(5));
        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);

        var stored = db.GetByPath(a)!;
        Assert.Equal(1, vision.Calls);
        Assert.True(stored.UserEdited);
        Assert.Equal("Ma description à moi", stored.Description);
        Assert.Equal("Leica M6", stored.CameraModel);
        Assert.Equal(TempFolder.TinyPng.Length + 2, stored.SizeBytes);
    }

    [Fact]
    public async Task Pipeline_describes_links_and_skips_already_described_photos()
    {
        using var tmp = new TempFolder();
        var photos = Path.Combine(tmp.Path, "photos");
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        tmp.File("photos/copie/a-copie.png", TempFolder.TinyPng);
        var raw = tmp.File("photos/b.dng", [.. TempFolder.TinyPng, 0]); // pas encore convertible : métadonnées seulement

        var index = new LightroomIndex(new PathNormalizer());
        index.Add([new LightroomReference("/c/Main.lrcat", a, 1)]);

        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var pipeline = CreatePipeline(db, vision, index);

        var errors = new List<string>();
        var progress = new SynchronousProgress(p => { if (p.Error is not null) errors.Add(p.Error); });
        var ct = TestContext.Current.CancellationToken;

        await pipeline.RunAsync(photos, progress, ct);
        await pipeline.RunAsync(photos, progress, ct);

        Assert.Empty(errors);
        Assert.Equal(1, vision.Calls); // la copie identique réutilise la description, le 2e passage ne refait rien
        var stored = db.GetByPath(a)!;
        Assert.Equal(PhotoStatus.Described, stored.Status);
        Assert.Equal("Un pixel solitaire.", stored.Description);
        Assert.Equal("fr", stored.DescriptionLanguage);
        Assert.NotEmpty(db.GetMetadata(stored.Id));
        Assert.Equal("/c/Main.lrcat", Assert.Single(db.GetLightroomRefs(stored.Id)).CatalogPath);
        Assert.Equal(PhotoStatus.MetadataExtracted, db.GetByPath(raw)!.Status);
    }

    private sealed class SynchronousProgress(Action<IndexingProgress> onReport) : IProgress<IndexingProgress>
    {
        public void Report(IndexingProgress value) => onReport(value);
    }
}
