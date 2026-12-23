using System.Globalization;
using ImageMagick;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Platform;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.2 Suivi : vitesse d'indexation, photo en cours par serveur, mesures des modèles, test de vitesse.</summary>
public class MonitoringTests
{
    private sealed class Clock
    {
        public DateTimeOffset Now = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
    }

    private sealed class FixedClient(Func<string> answer) : IVisionClient
    {
        public int Calls;

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Calls);
            return Task.FromResult(answer());
        }
    }

    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        private readonly object _lock = new();

        public void Report(T value)
        {
            lock (_lock) action(value);
        }
    }

    [Fact]
    public void Speed_is_counted_per_minute_in_total_and_per_server()
    {
        var clock = new Clock();
        var meter = new ThroughputMeter(() => clock.Now);
        // a finit une photo toutes les 10 s, b toutes les 30 s, pendant 2 minutes.
        for (var s = 1; s <= 120; s++)
        {
            clock.Advance(1);
            if (s % 10 == 0) meter.Finished("a:1", clock.Now.AddSeconds(-10));
            if (s % 30 == 0) meter.Finished("b:1", clock.Now.AddSeconds(-30));
        }

        var a = meter.Measure("a:1");
        var b = meter.Measure("b:1");
        var total = meter.Measure();
        Assert.Equal(12, a.Done);
        Assert.Equal(4, b.Done);
        Assert.Equal(16, total.Done);
        Assert.Equal(6, a.Overall!.Value, 1);
        Assert.Equal(2, b.Overall!.Value, 1);
        Assert.Equal(8, total.Overall!.Value, 1);
        Assert.Equal(8, total.Recent!.Value, 1);
        Assert.Equal(["a:1", "b:1"], meter.Servers);
    }

    [Fact]
    public void The_sliding_average_follows_a_change_of_pace_and_pauses_do_not_count()
    {
        var clock = new Clock();
        var meter = new ThroughputMeter(() => clock.Now);
        // 10 minutes à 6 images/min…
        for (var i = 0; i < 60; i++)
        {
            clock.Advance(10);
            meter.Finished("a:1");
        }
        // …puis 5 minutes à 2 images/min.
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(30);
            meter.Finished("a:1");
        }
        var speed = meter.Measure();
        Assert.Equal(2, speed.Recent!.Value, 1); // les 5 dernières minutes
        Assert.Equal(70 / 15.0, speed.Overall!.Value, 1); // depuis le début

        // Une heure de pause ne fait pas baisser la vitesse.
        meter.Pause();
        clock.Advance(3600);
        Assert.Equal(70 / 15.0, meter.Measure().Overall!.Value, 1);
        meter.Resume();
        Assert.Equal(70 / 15.0, meter.Measure().Overall!.Value, 1);
    }

    [Fact]
    public void Speed_is_unknown_until_a_photo_is_finished_and_formatted_for_display()
    {
        var clock = new Clock();
        var meter = new ThroughputMeter(() => clock.Now);
        clock.Advance(20);
        Assert.Null(meter.Measure().Overall);
        Assert.Equal("—", ThroughputMeter.Format(null, CultureInfo.InvariantCulture));
        Assert.Equal("12", ThroughputMeter.Format(12.4, CultureInfo.InvariantCulture));
        Assert.Equal("2,5", ThroughputMeter.Format(2.46, CultureInfo.GetCultureInfo("fr-FR")));
    }

    [Fact]
    public void Skipped_photos_count_neither_in_number_nor_in_time()
    {
        var clock = new Clock();
        var meter = new ThroughputMeter(() => clock.Now);
        // 3 minutes à sauter des photos déjà décrites (rien n'est passé au compteur), puis 1 photo toutes les 20 s.
        clock.Advance(180);
        for (var i = 0; i < 6; i++)
        {
            var start = clock.Now;
            clock.Advance(20);
            meter.Finished("a:1", start);
        }
        var speed = meter.Measure();
        Assert.Equal(6, speed.Done);
        Assert.Equal(3, speed.Overall!.Value, 1);
        Assert.Equal(3, speed.Recent!.Value, 1);
    }

    private static async Task<(PhotoDatabase Db, List<string> Paths)> LibraryAsync(TempFolder tmp, int count)
    {
        MagickSecurity.Apply();
        var paths = new List<string>();
        for (var i = 0; i < count; i++)
        {
            using var image = new MagickImage(new MagickColor((byte)(i * 40), 90, 160), 64, 48) { Format = MagickFormat.Jpeg };
            var path = Path.Combine(tmp.Path, $"photo{i}.jpg");
            await File.WriteAllBytesAsync(path, image.ToByteArray(), TestContext.Current.CancellationToken);
            paths.Add(path);
        }
        return (new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db")), paths);
    }

    [Fact]
    public async Task Indexing_reports_the_full_path_being_processed_by_each_server_and_records_model_timings()
    {
        using var tmp = new TempFolder();
        var (db, paths) = await LibraryAsync(tmp, 4);
        using var _ = db;
        using var db1 = new PhotoDatabase(db.FilePath);
        using var db2 = new PhotoDatabase(db.FilePath);
        IndexingPipeline Worker(PhotoDatabase d, string server, string model) => new(d, new PhotoScanner(), new PhotoMetadataReader(),
            new MagickImagePreparer(), new FixedClient(() => "Une photo de test."),
            new VisionSettings { Endpoint = new Uri($"http://{server}/"), Model = model }, null);
        var events = new List<WorkerActivity>();

        await IndexingPipeline.RunParallelAsync([Worker(db1, "192.168.1.20:1234", "qwen"), Worker(db2, "192.168.1.21:1234", "gemma")], paths,
            null, TestContext.Current.CancellationToken, activity: new SyncProgress<WorkerActivity>(events.Add));

        Assert.Equal(8, events.Count); // un début et une fin par photo
        Assert.Equal(paths.Order(), events.Where(e => !e.Finished).Select(e => e.Path).Order());
        Assert.All(events, e => Assert.True(Path.IsPathRooted(e.Path)));
        Assert.All(events, e => Assert.Contains(e.Server, new[] { "192.168.1.20:1234", "192.168.1.21:1234" }));
        foreach (var path in paths)
        {
            var started = events.FindIndex(e => e.Path == path && !e.Finished);
            var finished = events.FindIndex(e => e.Path == path && e.Finished);
            Assert.True(started < finished);
            Assert.Equal(events[started].Server, events[finished].Server);
        }

        Assert.All(events.Where(e => e.Finished), e => Assert.True(e.Counted));

        // Deuxième passage : tout est déjà décrit, rien ne compte dans la vitesse.
        events.Clear();
        await IndexingPipeline.RunParallelAsync([Worker(db1, "192.168.1.20:1234", "qwen")], paths,
            null, TestContext.Current.CancellationToken, activity: new SyncProgress<WorkerActivity>(events.Add));
        Assert.Equal(4, events.Count(e => e.Finished));
        Assert.All(events, e => Assert.False(e.Counted));

        var stats = db.GetModelStats();
        Assert.Equal(4, stats.Where(s => s.Task == PhotoDatabase.TimingDescription).Sum(s => s.Count));
        Assert.All(stats, s => Assert.Equal(s.Server == "192.168.1.20:1234" ? "qwen" : "gemma", s.Model));
    }

    [Fact]
    public void Model_statistics_give_average_median_extremes_failures_and_speed()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var at = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);
        foreach (var s in new[] { 4.0, 6.0, 5.0, 20.0 }) db.AddModelTiming("mac:1234", "qwen3-vl-8b", PhotoDatabase.TimingDescription, s, true, at);
        db.AddModelTiming("mac:1234", "qwen3-vl-8b", PhotoDatabase.TimingDescription, 180, false, at.AddMinutes(1));
        db.AddModelTiming("pc:1234", "gemma3", PhotoDatabase.TimingDescription, 3, true, at.AddDays(10));
        db.AddModelTiming("pc:1234", "gemma3", PhotoDatabase.TimingBenchmark, 2, true, at.AddDays(10));

        var stats = db.GetModelStats();
        Assert.Equal(3, stats.Count);
        var qwen = stats.Single(s => s.Model == "qwen3-vl-8b");
        Assert.Equal(4, qwen.Count);
        Assert.Equal(1, qwen.Failures);
        Assert.Equal(8.75, qwen.Average, 3);
        Assert.Equal(5.5, qwen.Median, 3);
        Assert.Equal(4, qwen.Fastest);
        Assert.Equal(20, qwen.Slowest);
        Assert.Equal(60 / 8.75, qwen.PerMinute, 3);
        Assert.Equal(at.AddMinutes(1), qwen.Last);

        // Période : seules les mesures récentes.
        var recent = db.GetModelStats(at.AddDays(5));
        Assert.Equal(2, recent.Count);
        Assert.All(recent, s => Assert.Equal("gemma3", s.Model));

        Assert.Equal(7, db.ClearModelTimings());
        Assert.Empty(db.GetModelStats());
    }

    [Fact]
    public async Task The_speed_test_times_answers_without_saving_any_description()
    {
        using var tmp = new TempFolder();
        var (db, paths) = await LibraryAsync(tmp, 3);
        using var _ = db;
        var preparer = new MagickImagePreparer();
        // Les photos sont dans la base, sans description.
        var indexer = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), preparer, null, new VisionSettings(), null);
        await IndexingPipeline.RunParallelAsync([indexer], paths, null, TestContext.Current.CancellationToken);
        var samples = ModelBenchmark.PickSamples(db, preparer, 2);
        Assert.Equal(2, samples.Count);
        Assert.All(samples, s => Assert.Contains(s, paths));

        var answers = 0;
        var client = new FixedClient(() => ++answers == 2 ? "" : "Description jetée.");
        var reports = new List<BenchmarkProgress>();
        var result = await ModelBenchmark.RunAsync("mac:1234", client, preparer, new VisionSettings { Model = "qwen" }, paths,
            (seconds, ok) => db.AddModelTiming("mac:1234", "qwen", PhotoDatabase.TimingBenchmark, seconds, ok),
            new SyncProgress<BenchmarkProgress>(reports.Add), TestContext.Current.CancellationToken);

        Assert.Equal(3, client.Calls);
        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Failed); // réponse vide
        Assert.NotNull(result.Average);
        Assert.Contains(reports, r => r.CurrentPath is null && r.Done == 3);
        var stats = Assert.Single(db.GetModelStats());
        Assert.Equal(PhotoDatabase.TimingBenchmark, stats.Task);
        Assert.Equal((2, 1), (stats.Count, stats.Failures));
        Assert.All(paths, p => Assert.Null(db.GetByPath(p)!.Description));
    }

    [Fact]
    public void Print_opens_only_pdf_files()
    {
        using var tmp = new TempFolder();
        var exe = Path.Combine(tmp.Path, "piege.exe");
        File.WriteAllText(exe, "x");
        Assert.NotNull(FileLauncher.OpenDocument(exe));
        Assert.NotNull(FileLauncher.OpenDocument(Path.Combine(tmp.Path, "absent.pdf")));
    }
}
