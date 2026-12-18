using ImageMagick;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.4 : passe rapide sans IA, puis passe IA sur les photos sans description.</summary>
public class QuickPassTests
{
    private sealed class CountingClient : IVisionClient
    {
        public int Calls;

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult("Une photo de test.");
        }
    }

    private sealed class ListProgress<T> : IProgress<T>
    {
        public readonly List<T> Items = [];

        public void Report(T value)
        {
            lock (Items) Items.Add(value);
        }
    }

    private static async Task<List<string>> PhotosAsync(TempFolder tmp, int count)
    {
        MagickSecurity.Apply();
        var paths = new List<string>();
        for (var i = 0; i < count; i++)
        {
            using var image = new MagickImage(new MagickColor((byte)(i * 50), 120, 60), 64, 48) { Format = MagickFormat.Jpeg };
            var path = Path.Combine(tmp.Path, $"p{i}.jpg");
            await File.WriteAllBytesAsync(path, image.ToByteArray(), TestContext.Current.CancellationToken);
            paths.Add(path);
        }
        return paths;
    }

    private static IndexingPipeline Pipeline(PhotoDatabase db, IVisionClient? client) =>
        new(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), client,
            new VisionSettings { Endpoint = new Uri("http://mac:1234/"), Model = "qwen" }, null);

    [Fact]
    public async Task The_quick_pass_indexes_without_ai_and_the_ai_pass_only_describes()
    {
        using var tmp = new TempFolder();
        var paths = await PhotosAsync(tmp, 3);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;

        // Passe rapide : métadonnées, pas de description.
        await IndexingPipeline.RunParallelAsync([Pipeline(db, null)], paths, null, ct);
        Assert.All(paths, p => Assert.Equal(PhotoStatus.MetadataExtracted, db.GetByPath(p)!.Status));
        Assert.Equal(paths.Order(), db.GetPathsWithoutDescription());
        var stamps = paths.ToDictionary(p => p, p => db.GetByPath(p)!.Id);

        // Une nouvelle passe rapide saute les photos déjà indexées.
        var again = new ListProgress<WorkerActivity>();
        await IndexingPipeline.RunParallelAsync([Pipeline(db, null)], paths, null, ct, activity: again);
        Assert.All(again.Items.Where(a => a.Finished), a => Assert.False(a.Counted));

        // Passe IA : chaque photo est décrite une fois, sans changer de fiche.
        var client = new CountingClient();
        var activity = new ListProgress<WorkerActivity>();
        await IndexingPipeline.RunParallelAsync([Pipeline(db, client)], paths, null, ct, activity: activity);
        Assert.Equal(3, client.Calls);
        Assert.All(paths, p =>
        {
            var photo = db.GetByPath(p)!;
            Assert.Equal(PhotoStatus.Described, photo.Status);
            Assert.Equal("Une photo de test.", photo.Description);
            Assert.Equal(stamps[p], photo.Id);
        });
        Assert.All(activity.Items.Where(a => a.Finished), a => Assert.True(a.Counted));
        Assert.Empty(db.GetPathsWithoutDescription());
    }

    [Fact]
    public async Task A_copy_indexed_by_the_quick_pass_reuses_the_description_of_its_twin()
    {
        using var tmp = new TempFolder();
        var paths = await PhotosAsync(tmp, 1);
        var copy = Path.Combine(tmp.Path, "copie.jpg");
        File.Copy(paths[0], copy);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;
        await IndexingPipeline.RunParallelAsync([Pipeline(db, null)], [paths[0], copy], null, ct);

        var client = new CountingClient();
        var worker = Pipeline(db, client);
        await IndexingPipeline.RunParallelAsync([worker], [paths[0]], null, ct);
        await IndexingPipeline.RunParallelAsync([worker], [copy], null, ct);

        Assert.Equal(1, client.Calls);
        Assert.Equal("Une photo de test.", db.GetByPath(copy)!.Description);
        Assert.Equal(PhotoStatus.Described, db.GetByPath(copy)!.Status);
    }

    [Fact]
    public async Task The_quick_pass_processes_several_photos_at_once_without_errors()
    {
        using var tmp = new TempFolder();
        var paths = await PhotosAsync(tmp, 12);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var connections = Enumerable.Range(0, 4).Select(_ => new PhotoDatabase(db.FilePath)).ToList();
        try
        {
            var workers = connections.Select(c => new IndexingPipeline(c, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(),
                null, new VisionSettings(), null, new ColorAnalyzer()) { Fingerprinter = new Duplicates.VisualFingerprinter() }).ToList();
            var progress = new ListProgress<IndexingProgress>();
            var running = 0;
            var maxRunning = 0;
            var concurrency = new SyncActivity(a =>
            {
                running += a.Finished ? -1 : 1;
                maxRunning = Math.Max(maxRunning, running);
            });

            await IndexingPipeline.RunParallelAsync(workers, paths, progress, TestContext.Current.CancellationToken, activity: concurrency);

            Assert.Equal(12, progress.Items.Count);
            Assert.All(progress.Items, p => Assert.Null(p.Error));
            Assert.All(paths, p => Assert.Equal(PhotoStatus.MetadataExtracted, db.GetByPath(p)!.Status));
            Assert.All(paths, p => Assert.NotEqual(ColorMode.Unknown, db.GetByPath(p)!.ColorMode));
            Assert.True(maxRunning > 1, $"au plus {maxRunning} photo(s) à la fois");
        }
        finally
        {
            foreach (var c in connections) c.Dispose();
        }
    }

    private sealed class SyncActivity(Action<WorkerActivity> action) : IProgress<WorkerActivity>
    {
        private readonly object _lock = new();

        public void Report(WorkerActivity value)
        {
            lock (_lock) action(value);
        }
    }

    [Fact]
    public void The_quick_pass_uses_half_the_cores_by_default()
    {
        Assert.Equal(Math.Max(1, Environment.ProcessorCount / 2), new Settings.AppSettings().EffectiveQuickPassThreads);
        Assert.Equal(Settings.AppSettings.DefaultQuickPassThreads, new Settings.AppSettings { QuickPassThreads = -3 }.EffectiveQuickPassThreads);
        Assert.Equal(Environment.ProcessorCount, new Settings.AppSettings { QuickPassThreads = 10_000 }.EffectiveQuickPassThreads);
        Assert.Equal(1, new Settings.AppSettings { QuickPassThreads = 1 }.EffectiveQuickPassThreads);
    }

    [Fact]
    public void The_ai_pass_follows_the_order_of_the_folder_list()
    {
        var sep = Path.DirectorySeparatorChar;
        string P(params string[] parts) => sep + string.Join(sep, parts);
        var paths = new[] { P("a", "1.jpg"), P("b", "1.jpg"), P("ab", "1.jpg"), P("c", "1.jpg"), P("b", "2.jpg") };
        var ordered = PhotoDatabase.OrderByFolders(paths, [P("b"), P("a") + sep]);
        Assert.Equal([P("b", "1.jpg"), P("b", "2.jpg"), P("a", "1.jpg"), P("ab", "1.jpg"), P("c", "1.jpg")], ordered);
    }
}
