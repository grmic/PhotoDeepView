using System.Collections.Concurrent;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>v0.2 : plusieurs dossiers, plusieurs serveurs d'IA en parallèle, priorité à l'utilisateur.</summary>
public class ParallelAndFoldersTests
{
    [Fact]
    public void Several_folders_are_scanned_each_with_its_subfolder_option_and_without_duplicates()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("A/a.jpg", TempFolder.TinyPng);
        tmp.File("A/sous/a2.jpg", TempFolder.TinyPng);
        var b = tmp.File("B/b.png", TempFolder.TinyPng);
        var b2 = tmp.File("B/sous/b2.png", TempFolder.TinyPng);

        var paths = PhotoScanner.ScanAll([
            new PhotoFolderSetting(Path.Combine(tmp.Path, "A"), IncludeSubfolders: false),
            new PhotoFolderSetting(Path.Combine(tmp.Path, "B")),
            new PhotoFolderSetting(Path.Combine(tmp.Path, "B", "sous")),     // inclus dans B : pas de doublon
            new PhotoFolderSetting(Path.Combine(tmp.Path, "introuvable")),   // ignoré
        ], TestContext.Current.CancellationToken).Select(Path.GetFullPath).OrderBy(p => p).ToList();

        Assert.Equal(new[] { a, b, b2 }.Select(Path.GetFullPath).OrderBy(p => p), paths);
    }

    [Fact]
    public void Old_single_folder_setting_and_extra_servers_are_read()
    {
        var old = new AppSettings { PhotoFolder = "/Photos", IncludeSubfolders = false };
        Assert.Equal([new PhotoFolderSetting("/Photos", false)], old.EffectivePhotoFolders);
        Assert.Empty(new AppSettings().EffectivePhotoFolders);

        var settings = new AppSettings
        {
            Vision = new VisionSettings { Model = "qwen3-vl", Language = "fr", DescriptionPrompt = "Décris.", ImageMaxSide = 2048 },
            ExtraVisionServers =
            [
                new VisionServer { Endpoint = new Uri("http://192.168.1.30:1234"), Model = "qwen3-vl-8b" },
                new VisionServer { Endpoint = new Uri("http://192.168.1.31:1234"), Model = "x", Enabled = false },
                new VisionServer { Endpoint = new Uri("http://192.168.1.32:1234"), Model = "" },
            ],
        };
        var servers = settings.BackgroundVisionServers;
        Assert.Equal(2, servers.Count);
        Assert.Equal("http://192.168.1.30:1234/", servers[1].Endpoint.ToString());
        Assert.Equal("qwen3-vl-8b", servers[1].Model);
        Assert.Equal("Décris.", servers[1].DescriptionPrompt);  // langue, prompts et taille du serveur principal
        Assert.Equal(2048, servers[1].ImageMaxSide);
    }

    /// <summary>Serveur lent qui note les photos traitées en même temps qu'un autre.</summary>
    private sealed class SlowVision(string name, ConcurrentBag<string> log, int delayMs) : IVisionClient
    {
        public static int Running;
        public static int MaxRunning;

        public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            var now = Interlocked.Increment(ref Running);
            int max;
            while ((max = Volatile.Read(ref MaxRunning)) < now && Interlocked.CompareExchange(ref MaxRunning, now, max) != max) { }
            // Attend (5 s au plus) qu'un autre serveur travaille en même temps : le test ne dépend plus de la vitesse
            // de la machine (sous Windows, le reste de l'indexation pouvait durer plus que la réponse simulée).
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (Volatile.Read(ref MaxRunning) < 2 && clock.ElapsedMilliseconds < 5000) await Task.Delay(10, ct);
            await Task.Delay(delayMs, ct);
            Interlocked.Decrement(ref Running);
            log.Add(name);
            return $"Description par {name}.";
        }
    }

    private sealed class PngPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => true;
        public async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            new(await File.ReadAllBytesAsync(path, ct), "image/png");
    }

    [Fact]
    public async Task Indexing_spreads_photos_over_two_servers_in_parallel()
    {
        using var tmp = new TempFolder();
        for (var i = 0; i < 8; i++) tmp.File($"photos/p{i}.png", TempFolder.TinyPng.Concat(new[] { (byte)i }).ToArray());
        var dbPath = Path.Combine(tmp.Path, "pdv.db");
        var log = new ConcurrentBag<string>();
        SlowVision.Running = SlowVision.MaxRunning = 0;
        using var db1 = new PhotoDatabase(dbPath);
        using var db2 = new PhotoDatabase(dbPath);
        IndexingPipeline Worker(PhotoDatabase db, string name) =>
            new(db, new PhotoScanner(), new PhotoMetadataReader(), new PngPreparer(), new SlowVision(name, log, 60), new VisionSettings(), null);
        var processed = new ConcurrentBag<int>();
        var ct = TestContext.Current.CancellationToken;

        await IndexingPipeline.RunParallelAsync([Worker(db1, "A"), Worker(db2, "B")],
            PhotoScanner.ScanAll([new PhotoFolderSetting(Path.Combine(tmp.Path, "photos"))], ct),
            new SyncProgress(p => { Assert.Null(p.Error); processed.Add(p.Processed); }), ct);

        Assert.Equal(8, log.Count);
        Assert.Contains("A", log);
        Assert.Contains("B", log);
        Assert.Equal(2, SlowVision.MaxRunning);                      // les deux serveurs ont travaillé en même temps
        Assert.Equal(Enumerable.Range(1, 8), processed.OrderBy(n => n)); // compteur sans trou ni doublon
        Assert.Equal(8, db1.Search("").Count(p => p.Description?.StartsWith("Description par", StringComparison.Ordinal) == true));
    }

    [Fact]
    public async Task Batch_spreads_over_workers_and_a_broken_server_does_not_block_the_others()
    {
        var byWorker = new ConcurrentDictionary<long, string>();
        Func<long, CancellationToken, Task<bool>> Worker(string name, bool broken) => async (id, ct) =>
        {
            await Task.Delay(20, ct);
            if (broken) throw new HttpRequestException("Connection refused");
            byWorker[id] = name;
            return true;
        };

        var result = await BatchRunner.RunAsync(Enumerable.Range(1, 10).Select(i => (long)i).ToList(),
            [Worker("A", false), Worker("panne", true)], null, null, TestContext.Current.CancellationToken,
            delay: (_, _) => Task.CompletedTask);

        // Le serveur en panne échoue sur les photos qu'il prend ; les autres sont toutes traitées par A.
        Assert.Equal(10, result.Outcomes.Count + result.Failed);
        Assert.All(byWorker.Values, v => Assert.Equal("A", v));
        Assert.True(result.Outcomes.Count >= 7);
    }

    [Fact]
    public async Task Background_tasks_are_told_when_a_user_request_starts_and_ends()
    {
        var gate = new ModelGate();
        var events = new List<bool>();
        gate.InteractiveChanged += events.Add;

        var search = gate.BeginInteractive();
        var chat = gate.BeginInteractive();   // deux demandes en même temps : un seul signal
        chat.Dispose();
        Assert.Equal([true], events);
        search.Dispose();
        Assert.Equal([true, false], events);
        await gate.WaitForInteractiveAsync(TestContext.Current.CancellationToken);
    }

    private sealed class SyncProgress(Action<IndexingProgress> report) : IProgress<IndexingProgress>
    {
        public void Report(IndexingProgress value) => report(value);
    }
}
