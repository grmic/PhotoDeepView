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

    public static async Task<BatchResult<TOutcome>> RunAsync<TOutcome>(
        IReadOnlyList<long> ids,
        Func<long, CancellationToken, Task<TOutcome>> work,
        PauseController? pause,
        IProgress<BatchProgress>? progress,
        CancellationToken cancellationToken,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Action<long, Exception>? onGiveUp = null,
        Func<TOutcome, bool>? isFailure = null)
    {
        delay ??= Task.Delay;
        var outcomes = new Dictionary<long, TOutcome>();
        var failed = 0;
        var consecutive = 0;
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            for (var attempt = 1; ; attempt++)
            {
                if (pause is not null) await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new BatchProgress(i, ids.Count, id, Attempt: attempt, Failed: failed));
                try
                {
                    var outcome = await work(id, cancellationToken).ConfigureAwait(false);
                    outcomes[id] = outcome;
                    // Échec définitif signalé par le travail lui-même (réponse illisible…) : compté, sans nouvel essai.
                    if (isFailure?.Invoke(outcome) == true) failed++;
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
                        failed++;
                        onGiveUp?.Invoke(id, ex);
                    }
                    progress?.Report(new BatchProgress(i, ids.Count, id,
                        $"{Describe(ex)} {(last ? "Photo passée en échec ; suite" : $"Essai {attempt + 1}/{Attempts}")} dans {Format(wait)}.",
                        attempt, failed));
                    await delay(wait, cancellationToken).ConfigureAwait(false);
                    if (last) break;
                }
            }
        }
        progress?.Report(new BatchProgress(ids.Count, ids.Count, 0, Failed: failed));
        return new BatchResult<TOutcome>(outcomes, failed);
    }

    /// <summary>Texte court d'une erreur pour la fiche ou le bandeau.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        OperationCanceledException => "Le modèle n'a pas répondu à temps.",
        HttpRequestException => "Le serveur du modèle ne répond pas.",
        _ => $"Erreur : {ex.Message}.",
    };

    private static string Format(TimeSpan t) => t.TotalMinutes >= 1 ? $"{t.TotalMinutes:0} min" : $"{t.TotalSeconds:0} s";
}
