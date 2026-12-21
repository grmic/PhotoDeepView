namespace PhotoDeepView.Core.Imaging;

/// <summary>
/// 2.10.14 : file d'attente des vignettes, la demande la plus récente servie d'abord.
/// <para>
/// Avant, les demandes passaient dans l'ordre d'arrivée, deux à la fois. Un défilement rapide dans une longue liste
/// empilait des centaines de lignes déjà sorties de l'écran ; sur un disque lent (disque externe, réseau, Windows avec
/// l'antivirus), chaque vignette à créer depuis l'original prenait une demi-seconde ou plus, et les lignes affichées
/// attendaient derrière toutes les autres : la liste semblait figée.
/// </para>
/// <para>
/// Maintenant, la dernière demande (la ligne qui vient d'apparaître) passe en premier, et une demande dont la ligne
/// n'est plus à l'écran quand vient son tour est abandonnée sans rien lire (<c>stillWanted</c>).
/// </para>
/// </summary>
public sealed class LatestFirstQueue(int maxConcurrency)
{
    private readonly object _lock = new();
    private readonly LinkedList<Job> _pending = new();
    private int _running;

    /// <summary>Demandes en attente (tests et diagnostic).</summary>
    public int PendingCount
    {
        get
        {
            lock (_lock) return _pending.Count;
        }
    }

    /// <summary>
    /// Exécute <paramref name="work"/> hors du fil de l'interface, quand une place se libère. Rend null, sans rien
    /// exécuter, si <paramref name="stillWanted"/> répond non au moment de commencer.
    /// </summary>
    public Task<T?> RunAsync<T>(Func<CancellationToken, Task<T>> work, Func<bool> stillWanted, CancellationToken cancellationToken)
        where T : class
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<T?>(cancellationToken);
        var completion = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new Job(stillWanted, cancellationToken, completion.TrySetCanceled, async () =>
        {
            try
            {
                completion.TrySetResult(await work(cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                completion.TrySetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        }, () => completion.TrySetResult(null));
        LinkedListNode<Job> node;
        lock (_lock) node = _pending.AddFirst(job);
        // Recherche abandonnée : la demande quitte la file tout de suite au lieu d'y rester jusqu'à son tour.
        job.Registration = cancellationToken.Register(() =>
        {
            bool removed;
            lock (_lock)
            {
                removed = node.List is not null;
                if (removed) _pending.Remove(node);
            }
            if (removed) job.Cancel();
        });
        // Départ hors du fil appelant : la ligne qui a fait la demande a le temps d'être marquée « à l'écran ».
        ThreadPool.QueueUserWorkItem(_ => Pump());
        return completion.Task;
    }

    private void Pump()
    {
        while (true)
        {
            Job job;
            lock (_lock)
            {
                if (_running >= maxConcurrency || _pending.First is not { } first) return;
                job = first.Value;
                _pending.RemoveFirst();
                _running++;
            }
            job.Registration.Dispose();
            bool wanted;
            try
            {
                wanted = !job.Token.IsCancellationRequested && job.StillWanted();
            }
            catch
            {
                wanted = false;
            }
            if (!wanted)
            {
                if (job.Token.IsCancellationRequested) job.Cancel();
                else job.Skip();
                lock (_lock) _running--;
                continue;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    await job.Run().ConfigureAwait(false);
                }
                finally
                {
                    lock (_lock) _running--;
                    Pump();
                }
            });
        }
    }

    private sealed class Job(Func<bool> stillWanted, CancellationToken token, Func<bool> cancel, Func<Task> run, Func<bool> skip)
    {
        public Func<bool> StillWanted { get; } = stillWanted;
        public CancellationToken Token { get; } = token;
        public CancellationTokenRegistration Registration { get; set; }
        public Func<Task> Run { get; } = run;
        public void Cancel() => cancel();
        public void Skip() => skip();
    }
}
