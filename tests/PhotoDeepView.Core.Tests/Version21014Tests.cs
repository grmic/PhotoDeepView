using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.10.14 : vignettes de la liste, la ligne apparue en dernier d'abord, les lignes sorties de l'écran abandonnées.</summary>
public class Version21014Tests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_latest_request_is_served_first_and_rows_scrolled_away_are_skipped()
    {
        var queue = new LatestFirstQueue(1);
        var started = new List<int>();
        var gate = new TaskCompletionSource();

        // Une première vignette occupe la seule place ; pendant ce temps, 200 lignes défilent.
        var first = queue.RunAsync(async _ =>
        {
            lock (started) started.Add(-1);
            await gate.Task;
            return "first";
        }, () => true, CancellationToken.None);
        await WaitUntil(() => { lock (started) return started.Count == 1; });

        var shown = new HashSet<int>();
        var tasks = new List<Task<string?>>();
        for (var i = 0; i < 200; i++)
        {
            var row = i;
            lock (shown) shown.Add(row);
            tasks.Add(queue.RunAsync(_ =>
            {
                lock (started) started.Add(row);
                return Task.FromResult($"row {row}");
            }, () => { lock (shown) return shown.Contains(row); }, CancellationToken.None));
            // Défilement : seules les 10 dernières lignes restent à l'écran.
            lock (shown) shown.Remove(row - 10);
        }
        gate.SetResult();

        Assert.Equal("first", await first.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        var results = await Task.WhenAll(tasks).WaitAsync(Timeout, TestContext.Current.CancellationToken);

        // Les lignes à l'écran ont leur vignette, la dernière apparue en premier ; les autres n'ont rien lu.
        Assert.Equal([-1, 199, 198, 197, 196, 195, 194, 193, 192, 191, 190], started);
        Assert.All(results.Take(190), Assert.Null);
        Assert.Equal("row 199", results[199]);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public async Task Never_more_than_the_allowed_number_of_thumbnails_at_once()
    {
        var queue = new LatestFirstQueue(2);
        var running = 0;
        var peak = 0;
        var tasks = Enumerable.Range(0, 40).Select(i => queue.RunAsync(async _ =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref peak, now);
            await Task.Delay(5, TestContext.Current.CancellationToken);
            Interlocked.Decrement(ref running);
            return i.ToString();
        }, () => true, CancellationToken.None)).ToList();

        var results = await Task.WhenAll(tasks).WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.Equal(40, results.Count(r => r is not null));
        Assert.InRange(peak, 1, 2);
    }

    [Fact]
    public async Task A_new_search_cancels_pending_requests_and_errors_reach_the_caller()
    {
        var queue = new LatestFirstQueue(1);
        var gate = new TaskCompletionSource();
        var busy = queue.RunAsync(async _ => { await gate.Task; return "busy"; }, () => true, CancellationToken.None);
        await WaitUntil(() => queue.PendingCount == 0);

        using var search = new CancellationTokenSource();
        var ran = false;
        var pending = queue.RunAsync(_ => { ran = true; return Task.FromResult("x"); }, () => true, search.Token);
        var failing = queue.RunAsync<string>(_ => throw new IOException("disque débranché"), () => true, CancellationToken.None);
        search.Cancel();
        gate.SetResult();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<IOException>(() => failing.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        Assert.Equal("busy", await busy.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        Assert.False(ran);
        Assert.Equal(0, queue.PendingCount);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current) { }
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
