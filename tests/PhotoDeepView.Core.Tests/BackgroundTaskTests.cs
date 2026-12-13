using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>Les tâches de fond ne s'arrêtent que sur Pause ou Arrêt de l'utilisateur.</summary>
public class BackgroundTaskTests
{
    private static Task NoWait(TimeSpan _, CancellationToken __) => Task.CompletedTask;

    [Fact]
    public async Task A_model_timeout_or_busy_server_never_stops_the_batch()
    {
        var calls = new Dictionary<long, int>();
        var waits = new List<string>();
        var result = await BatchRunner.RunAsync<string>([1, 2, 3, 4],
            (id, _) =>
            {
                calls[id] = calls.GetValueOrDefault(id) + 1;
                return (id, calls[id]) switch
                {
                    // Délai du client HTTP dépassé : il lève une TaskCanceledException, ce n'est pas un arrêt.
                    (1, 1) => throw new TaskCanceledException("HttpClient.Timeout"),
                    (2, _) => throw new HttpRequestException("Connection refused"),
                    _ => Task.FromResult("ok"),
                };
            },
            pause: null, new SyncProgress(p => { if (p.Waiting is not null) waits.Add(p.Waiting); }),
            TestContext.Current.CancellationToken, NoWait);

        Assert.Equal(["ok", "ok", "ok"], result.Outcomes.Values);
        Assert.Equal(1, result.Failed);                       // photo 2 passée après 3 essais
        Assert.Equal(BatchRunner.Attempts, calls[2]);
        Assert.Equal(2, calls[1]);                            // photo 1 réussie au 2e essai
        Assert.Equal(1, calls[4]);                            // la tâche est allée au bout
        Assert.Contains(waits, w => w.Contains("pas répondu à temps", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMinutes(2), BatchRunner.RetryDelay(10));
    }

    [Fact]
    public async Task Progress_shows_attempts_and_failures_and_never_loops_on_one_photo()
    {
        var reports = new List<BatchProgress>();
        var givenUp = new List<long>();
        var calls = 0;
        var result = await BatchRunner.RunAsync<string>([1, 2, 3],
            (id, _) =>
            {
                calls++;
                return id switch
                {
                    1 => throw new TaskCanceledException("HttpClient.Timeout"), // toujours trop long
                    2 => Task.FromResult("illisible"),                          // échec signalé par le travail
                    _ => Task.FromResult("ok"),
                };
            },
            pause: null, new SyncProgress(reports.Add), TestContext.Current.CancellationToken, NoWait,
            onGiveUp: (id, _) => givenUp.Add(id), isFailure: o => o == "illisible");

        Assert.Equal(BatchRunner.Attempts + 2, calls);           // 3 essais pour la photo 1, puis une fois chacune
        Assert.Equal([1L], givenUp);
        Assert.Equal(2, result.Failed);
        Assert.Contains(reports, r => r.CurrentId == 1 && r.Attempt == BatchRunner.Attempts);
        Assert.Contains(reports, r => r.CurrentId == 3 && r.Done == 2 && r.Failed == 2);
        Assert.Equal(3, reports[^1].Done);                       // le compteur arrive au bout
    }

    [Fact]
    public async Task Only_the_user_stop_cancels_the_batch_and_pause_waits()
    {
        using var stop = new CancellationTokenSource();
        var pause = new PauseController();
        var processed = new List<long>();
        var run = BatchRunner.RunAsync<bool>([1, 2, 3],
            (id, _) =>
            {
                processed.Add(id);
                if (id == 1) pause.Pause(); // l'utilisateur clique sur Pause pendant la photo 1
                return Task.FromResult(true);
            },
            pause, null, stop.Token, NoWait);

        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Equal([1L], processed);   // en pause après la photo en cours
        Assert.False(run.IsCompleted);
        stop.Cancel();                    // Arrêter
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal([1L], processed);
    }

    [Fact]
    public async Task Background_model_calls_wait_for_user_requests()
    {
        var gate = new ModelGate();
        var inner = new RecordingVision();
        var background = new PrioritizedVisionClient(inner, gate, interactive: false);
        var interactive = new PrioritizedVisionClient(inner, gate, interactive: true);
        var ct = TestContext.Current.CancellationToken;

        var search = gate.BeginInteractive(); // une recherche est en cours
        var analysis = background.AskTextAsync("analyse", ct);
        await Task.Delay(50, ct);
        Assert.False(analysis.IsCompleted);   // la tâche de fond attend, sans être annulée
        await interactive.AskTextAsync("recherche", ct);
        Assert.Equal(["recherche"], inner.Prompts);
        search.Dispose();
        search.Dispose();                      // sans effet la deuxième fois
        await analysis;
        Assert.Equal(["recherche", "analyse"], inner.Prompts);
        Assert.Equal(0, gate.InteractiveCount);
    }

    [Fact]
    public async Task Indexing_continues_after_a_model_timeout()
    {
        using var tmp = new TempFolder();
        tmp.File("photos/a.png", TempFolder.TinyPng);
        tmp.File("photos/b.png", TempFolder.TinyPng.Concat(new byte[] { 1 }).ToArray());
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new TimeoutOnceVision();
        var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new PngPreparer(), vision,
            new VisionSettings(), null);
        var errors = new List<string>();

        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"),
            new SyncIndexingProgress(p => { if (p.Error is not null) errors.Add(p.Error); }), TestContext.Current.CancellationToken);

        Assert.Equal(2, vision.Calls);    // la deuxième photo a bien été traitée
        Assert.Equal(["Le modèle n'a pas répondu à temps."], errors);
    }

    private sealed class SyncProgress(Action<BatchProgress> report) : IProgress<BatchProgress>
    {
        public void Report(BatchProgress value) => report(value);
    }

    private sealed class SyncIndexingProgress(Action<IndexingProgress> report) : IProgress<IndexingProgress>
    {
        public void Report(IndexingProgress value) => report(value);
    }

    private sealed class RecordingVision : IVisionClient
    {
        public List<string> Prompts { get; } = [];
        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            lock (Prompts) Prompts.Add(turns[^1].Content);
            return Task.FromResult("ok");
        }
    }

    private sealed class TimeoutOnceVision : IVisionClient
    {
        public int Calls { get; private set; }
        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default) =>
            ++Calls == 1 ? throw new TaskCanceledException("HttpClient.Timeout") : Task.FromResult("Une photo.");
    }

    private sealed class PngPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        public async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            new(await File.ReadAllBytesAsync(path, ct), "image/png");
    }
}
