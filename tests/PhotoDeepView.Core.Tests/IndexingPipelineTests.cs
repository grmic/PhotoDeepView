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

        public Task<string> DescribeAsync(PreparedImage image, string prompt, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult("Un pixel solitaire.");
        }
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
        var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(),
            new PassthroughImagePreparer(), vision, new VisionSettings(), index);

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
