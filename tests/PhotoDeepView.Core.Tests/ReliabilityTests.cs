using System.Net;
using System.Net.Sockets;
using ImageMagick;
using PhotoDeepView.Core.Diagnostics;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Platform;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.1 Fiabilité : reconnexion aux serveurs d'IA, journal des erreurs, veille.</summary>
public class ReliabilityTests
{
    private static HttpRequestException Refused() =>
        new("Connection refused (192.168.1.20:1234)", new SocketException((int)SocketError.ConnectionRefused));

    /// <summary>Client dont le comportement est décidé appel par appel.</summary>
    private sealed class ScriptedClient(Func<int, string> answer) : IVisionClient
    {
        public int Calls;

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(answer(Interlocked.Increment(ref Calls)));
        }
    }

    /// <summary>Horloge et attentes simulées : une attente avance l'horloge sans perdre de temps.</summary>
    private sealed class FakeClock
    {
        public DateTimeOffset Now = new(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        public readonly List<TimeSpan> Waits = [];

        public Task Delay(TimeSpan delay, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Waits.Add(delay);
            Now += delay;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_server_that_comes_back_is_waited_for_with_growing_intervals_then_the_request_is_sent_again()
    {
        var clock = new FakeClock();
        var health = new ServerHealth();
        var states = new List<ServerStatus>();
        health.Changed += states.Add;
        var inner = new ScriptedClient(call => call == 1 ? throw Refused() : "Une église.");
        var checks = 0;
        var client = new ResilientVisionClient(inner, "192.168.1.20:1234",
            _ => ++checks < 4 ? throw Refused() : Task.CompletedTask, // le serveur revient au 4e contrôle
            ResiliencePolicy.Background(TimeSpan.FromMinutes(30)), health, clock.Delay, () => clock.Now);

        var answer = await client.ChatAsync(null, [ChatTurn.User("Décris")], TestContext.Current.CancellationToken);

        Assert.Equal("Une église.", answer);
        Assert.Equal(2, inner.Calls);
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40)], clock.Waits);
        Assert.Equal(ServerState.Waiting, states[0].State);
        Assert.Contains("refusée", states[0].Cause);
        Assert.Equal(4, states.Count(s => s.State == ServerState.Waiting));
        Assert.Equal(ServerState.Ok, states[^1].State);
        Assert.Empty(health.Waiting);
        Assert.False(client.IsWaitingForServer);
        var line = ServerHealth.Describe(states[3], states[3].DownSince!.Value + TimeSpan.FromSeconds(90));
        Assert.Contains("injoignable depuis 1 min", line);
        Assert.Contains("essai 4", line);
    }

    [Fact]
    public async Task A_server_away_longer_than_allowed_ends_with_server_unavailable()
    {
        var clock = new FakeClock();
        var inner = new ScriptedClient(_ => throw Refused());
        var client = new ResilientVisionClient(inner, "nas:1234", _ => throw Refused(),
            ResiliencePolicy.Background(TimeSpan.FromMinutes(5)), new ServerHealth(), clock.Delay, () => clock.Now);

        var ex = await Assert.ThrowsAsync<ServerUnavailableException>(() =>
            client.ChatAsync(null, [ChatTurn.User("Décris")], TestContext.Current.CancellationToken));

        Assert.Equal("nas:1234", ex.Server);
        Assert.IsType<HttpRequestException>(ex.InnerException);
        Assert.Equal(1, inner.Calls);
        Assert.True(clock.Waits.Aggregate(TimeSpan.Zero, (a, b) => a + b) <= TimeSpan.FromMinutes(5));
        Assert.Contains("nas:1234", ErrorText.Short(ex));
    }

    [Fact]
    public async Task A_busy_server_gets_a_few_retries_and_a_permanent_error_none()
    {
        var clock = new FakeClock();
        var busy = new ScriptedClient(_ => throw new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable));
        var client = new ResilientVisionClient(busy, "s", _ => Task.CompletedTask, ResiliencePolicy.Background(TimeSpan.FromMinutes(30)),
            new ServerHealth(), clock.Delay, () => clock.Now);
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.ChatAsync(null, [ChatTurn.User("x")], TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal(3, busy.Calls); // 1 + 2 nouvelles tentatives
        Assert.Equal([TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)], clock.Waits);

        var missing = new ScriptedClient(_ => throw new HttpRequestException("not found", null, HttpStatusCode.NotFound));
        client = new ResilientVisionClient(missing, "s", _ => Task.CompletedTask, ResiliencePolicy.Background(TimeSpan.FromMinutes(30)),
            new ServerHealth(), clock.Delay, () => clock.Now);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.ChatAsync(null, [ChatTurn.User("x")], TestContext.Current.CancellationToken));
        Assert.Equal(1, missing.Calls);

        // Délai dépassé, mais le serveur répond : le modèle est trop lent pour cette photo, pas d'attente.
        var slow = new ScriptedClient(_ => throw new TaskCanceledException("timeout", new TimeoutException()));
        client = new ResilientVisionClient(slow, "s", _ => Task.CompletedTask, ResiliencePolicy.Background(TimeSpan.FromMinutes(30)),
            new ServerHealth(), clock.Delay, () => clock.Now);
        await Assert.ThrowsAsync<TaskCanceledException>(() => client.ChatAsync(null, [ChatTurn.User("x")], TestContext.Current.CancellationToken));
        Assert.Equal(1, slow.Calls);
    }

    [Fact]
    public void Failures_are_classified_and_explained_in_short()
    {
        Assert.Equal(FailureKind.ServerDown, ResilientVisionClient.Classify(Refused()));
        Assert.Equal(FailureKind.Busy, ResilientVisionClient.Classify(new HttpRequestException("x", null, HttpStatusCode.TooManyRequests)));
        Assert.Equal(FailureKind.Permanent, ResilientVisionClient.Classify(new HttpRequestException("x", null, HttpStatusCode.Unauthorized)));
        Assert.Equal(FailureKind.Timeout, ResilientVisionClient.Classify(new TaskCanceledException()));
        Assert.Equal(FailureKind.Permanent, ResilientVisionClient.Classify(new InvalidOperationException("Réponse vide")));

        Assert.Contains("LM Studio ou Ollama est-il lancé", ErrorText.Short(Refused()));
        Assert.Contains("404", ErrorText.Short(new HttpRequestException("x", null, HttpStatusCode.NotFound)));
        Assert.Contains("clé d'API", ErrorText.Short(new HttpRequestException("x", null, HttpStatusCode.Forbidden)));
        Assert.Contains("pas répondu à temps", ErrorText.Short(new TaskCanceledException()));
        Assert.Contains("introuvable", ErrorText.Short(new FileNotFoundException("x")));
        Assert.Contains("Image illisible", ErrorText.Short(new MagickCorruptImageErrorException("bad")));
        Assert.Contains("introuvable", ErrorText.Short(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound))));
        Assert.Equal("autre", ErrorText.Short(new InvalidOperationException("autre")));
    }

    [Fact]
    public void The_error_log_keeps_the_detail_one_file_per_day_and_forgets_old_days()
    {
        using var tmp = new TempFolder();
        var folder = Path.Combine(tmp.Path, "logs");
        Directory.CreateDirectory(folder);
        var old = Path.Combine(folder, "photodeepview-2026-11-01.log");
        File.WriteAllText(old, "ancien");
        var recent = Path.Combine(folder, "photodeepview-2026-12-10.log");
        File.WriteAllText(recent, "récent");
        var log = new ErrorLog(folder, () => new DateTimeOffset(2026, 12, 18, 4, 5, 6, TimeSpan.FromHours(1)));

        Exception error;
        try
        {
            throw new HttpRequestException("Connection refused", new SocketException((int)SocketError.ConnectionRefused));
        }
        catch (HttpRequestException ex)
        {
            error = ex;
        }
        log.Write("ERREUR", "Indexation", "/photos/DSF1234.RAF (nas:1234)", ErrorText.Short(error), error);
        log.Write("INFO", "Serveur d'IA reconnecté", "nas:1234", "Le serveur répond à nouveau.", null);

        Assert.Equal(Path.Combine(folder, "photodeepview-2026-12-18.log"), log.CurrentFile);
        var text = File.ReadAllText(log.CurrentFile);
        Assert.Contains("2026-12-18 04:05:06.000 +01:00 [ERREUR] Indexation — /photos/DSF1234.RAF (nas:1234)", text);
        Assert.Contains("Connexion refusée", text);
        Assert.Contains("System.Net.Http.HttpRequestException: Connection refused", text);
        Assert.Contains("SocketException", text);
        Assert.Contains("[INFO] Serveur d'IA reconnecté — nas:1234", text);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(recent));

        // Sans journal configuré, Report donne quand même la cause courte.
        Assert.Contains("refusée", ErrorLog.Report("Test", error));
    }

    [Fact]
    public void Sleep_blocking_is_counted_and_released_once_per_request()
    {
        var first = SleepInhibitor.Acquire("test");
        var second = SleepInhibitor.Acquire("test");
        var active = SleepInhibitor.IsActive;
        first.Dispose();
        Assert.Equal(active, SleepInhibitor.IsActive); // la deuxième tâche tient encore la veille
        first.Dispose(); // deux fois : sans effet
        Assert.Equal(active, SleepInhibitor.IsActive);
        second.Dispose();
        Assert.False(SleepInhibitor.IsActive);
    }

    // ---------- Indexation avec un serveur en panne ----------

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

    private readonly List<PhotoDatabase> _connections = [];

    private IndexingPipeline Pipeline(PhotoDatabase db, IVisionClient client, string server)
    {
        var connection = new PhotoDatabase(db.FilePath);
        _connections.Add(connection);
        return new(connection, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), client,
            new VisionSettings { Endpoint = new Uri($"http://{server}/") }, null);
    }

    private void CloseConnections()
    {
        foreach (var c in _connections) c.Dispose();
        _connections.Clear();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    private static ResilientVisionClient DeadServer(string server, TimeSpan maxWait) =>
        new(new ScriptedClient(_ => throw Refused()), server, _ => throw Refused(),
            new ResiliencePolicy(maxWait, [TimeSpan.FromMilliseconds(20)], 0, TimeSpan.Zero), new ServerHealth());

    [Fact]
    public async Task When_one_server_is_down_the_other_takes_over_its_photo_and_finishes_the_indexing()
    {
        using var tmp = new TempFolder();
        var (db, paths) = await LibraryAsync(tmp, 4);
        using var _ = db;
        var healthy = new ScriptedClient(_ => "Une photo.");
        var down = DeadServer("panne:1234", TimeSpan.FromHours(1)); // attendrait une heure : un autre serveur reprend sa photo
        var workers = new[] { Pipeline(db, down, "panne:1234"), Pipeline(db, healthy, "ok:1234") };
        var reports = new List<IndexingProgress>();

        await IndexingPipeline.RunParallelAsync(workers, paths, new SyncProgress<IndexingProgress>(reports.Add),
            TestContext.Current.CancellationToken);

        Assert.All(reports, r => Assert.True(r.Error is null, r.Error));
        Assert.Equal(paths.Order(), reports.Select(r => r.CurrentPath).Order());
        Assert.All(paths, p => Assert.Equal(PhotoStatus.Described, db.GetByPath(p)!.Status));
        Assert.Equal(4, healthy.Calls);
        CloseConnections();
    }

    [Fact]
    public async Task When_every_server_stays_down_indexing_stops_without_counting_errors()
    {
        using var tmp = new TempFolder();
        var (db, paths) = await LibraryAsync(tmp, 3);
        using var _ = db;
        var workers = new[] { Pipeline(db, DeadServer("a:1", TimeSpan.FromMilliseconds(60)), "a:1") };
        var reports = new List<IndexingProgress>();

        await Assert.ThrowsAsync<ServerUnavailableException>(() => IndexingPipeline.RunParallelAsync(workers, paths,
            new SyncProgress<IndexingProgress>(reports.Add), TestContext.Current.CancellationToken));

        Assert.Empty(reports); // aucune photo comptée en erreur : elles seront reprises
        Assert.All(paths, p => Assert.NotEqual(PhotoStatus.Described, db.GetByPath(p)?.Status ?? PhotoStatus.Discovered));
        CloseConnections();
    }

    private sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
    {
        private readonly object _lock = new();

        public void Report(T value)
        {
            lock (_lock) action(value);
        }
    }
}
