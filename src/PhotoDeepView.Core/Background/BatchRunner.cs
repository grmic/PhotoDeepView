using PhotoDeepView.Core.Localization;
namespace PhotoDeepView.Core.Background;

/// <summary>Avancement d'une tâche de fond photo par photo.</summary>
/// <param name="Done">Photos terminées (réussies ou non).</param>
/// <param name="Waiting">Le serveur ne répond pas : la tâche attend avant de réessayer (texte affiché), sinon null.</param>
/// <param name="Attempt">Essai en cours pour cette photo (1 à <see cref="BatchRunner.Attempts"/>).</param>
/// <param name="Failed">Photos passées en échec jusqu'ici.</param>
public sealed record BatchProgress(int Done, int Total, long CurrentId, string? Waiting = null, int Attempt = 1, int Failed = 0);

/// <summary>Bilan d'une tâche de fond.</summary>
public sealed record BatchResult<TOutcome>(IReadOnlyDictionary<long, TOutcome> Outcomes, int Failed);

/// <summary>
/// Déroule une tâche longue photo par photo, en arrière-plan, jusqu'au bout ou jusqu'à une Pause ou un Arrêt
/// demandés par l'utilisateur. Une erreur passagère (serveur occupé ou injoignable, délai dépassé, base occupée)
/// n'arrête jamais la tâche : la photo est réessayée, puis comptée en échec, et la tâche ralentit tant que le serveur
/// ne répond pas. Seul le jeton d'arrêt de l'utilisateur interrompt la tâche.
/// </summary>
public static class BatchRunner
{
    /// <summary>Essais par photo avant de la compter en échec.</summary>
    public const int Attempts = 3;

    /// <summary>Attente avant un nouvel essai, selon le nombre d'échecs de suite (10 s, 30 s, 1 min, puis 2 min au plus).</summary>
    public static TimeSpan RetryDelay(int consecutiveFailures) => consecutiveFailures switch
    {
        <= 0 => TimeSpan.Zero,
        1 => TimeSpan.FromSeconds(10),
        2 => TimeSpan.FromSeconds(30),
        3 => TimeSpan.FromMinutes(1),
        _ => TimeSpan.FromMinutes(2),
    };

    public static Task<BatchResult<TOutcome>> RunAsync<TOutcome>(
        IReadOnlyList<long> ids,
        Func<long, CancellationToken, Task<TOutcome>> work,
        PauseController? pause,
        IProgress<BatchProgress>? progress,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Action<long, Exception>? onGiveUp = null,
        Func<TOutcome, bool>? isFailure = null) =>
        RunAsync(ids, [work], pause, progress, cancellationToken, delay, onGiveUp, isFailure);

    /// <summary>
    /// Même chose avec plusieurs travailleurs en parallèle (en général un par serveur d'IA) : chacun prend la photo
    /// suivante dès qu'il a fini la sienne. Un serveur lent ou en panne ne bloque pas les autres.
    /// </summary>
    public static async Task<BatchResult<TOutcome>> RunAsync<TOutcome>(
        IReadOnlyList<long> ids,
        IReadOnlyList<Func<long, CancellationToken, Task<TOutcome>>> workers,
        PauseController? pause,
        IProgress<BatchProgress>? progress,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Action<long, Exception>? onGiveUp = null,
        Func<TOutcome, bool>? isFailure = null)
    {
        if (workers.Count == 0) throw new ArgumentException("Au moins un travailleur.", nameof(workers));
        delay ??= Task.Delay;
        var outcomes = new System.Collections.Concurrent.ConcurrentDictionary<long, TOutcome>();
        var failed = 0;
        var done = 0;
        var next = -1;

        async Task Work(Func<long, CancellationToken, Task<TOutcome>> work)
        {
            var consecutive = 0;
            while (true)
            {
                var i = Interlocked.Increment(ref next);
                if (i >= ids.Count) return;
                var id = ids[i];
                for (var attempt = 1; ; attempt++)
                {
                    if (pause is not null) await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(new BatchProgress(Volatile.Read(ref done), ids.Count, id, Attempt: attempt, Failed: Volatile.Read(ref failed)));
                    try
                    {
                        var outcome = await work(id, cancellationToken).ConfigureAwait(false);
                        outcomes[id] = outcome;
                        // Échec définitif signalé par le travail lui-même (réponse illisible…) : compté, sans nouvel essai.
                        if (isFailure?.Invoke(outcome) == true) Interlocked.Increment(ref failed);
                        consecutive = 0;
                        break;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw; // Arrêt demandé par l'utilisateur
                    }
                    catch (Exception ex)
                    {
                        // Délai du client HTTP dépassé (TaskCanceledException), serveur occupé, base verrouillée… :
                        // ce n'est pas un arrêt. On attend, puis on réessaie.
                        consecutive++;
                        var wait = RetryDelay(consecutive);
                        var last = attempt >= Attempts;
                        if (last)
                        {
                            Interlocked.Increment(ref failed);
                            onGiveUp?.Invoke(id, ex);
                        }
                        progress?.Report(new BatchProgress(Volatile.Read(ref done), ids.Count, id,
                            last ? L.F("{0} Photo passée en échec ; suite dans {1}.", Describe(ex), Format(wait))
                                : L.F("{0} Essai {1}/{2} dans {3}.", Describe(ex), attempt + 1, Attempts, Format(wait)),
                            attempt, Volatile.Read(ref failed)));
                        await delay(wait, cancellationToken).ConfigureAwait(false);
                        if (last) break;
                    }
                }
                Interlocked.Increment(ref done);
            }
        }

        if (workers.Count == 1)
        {
            await Work(workers[0]).ConfigureAwait(false);
        }
        else
        {
            await Task.WhenAll(workers.Select(w => Task.Run(() => Work(w), cancellationToken))).ConfigureAwait(false);
        }
        progress?.Report(new BatchProgress(ids.Count, ids.Count, 0, Failed: failed));
        return new BatchResult<TOutcome>(new Dictionary<long, TOutcome>(outcomes), failed);
    }

    /// <summary>Texte court d'une erreur pour la fiche ou le bandeau.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException => L.T("Le modèle n'a pas répondu à temps."),
        HttpRequestException => L.T("Le serveur du modèle ne répond pas."),
        _ => L.F("Erreur : {0}.", ex.Message),
    };

    private static string Format(TimeSpan t) => t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} min" : $"{t.TotalSeconds:0} s";
}
