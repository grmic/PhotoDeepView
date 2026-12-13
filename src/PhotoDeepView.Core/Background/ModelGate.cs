using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Background;

/// <summary>
/// Priorité d'accès au modèle d'IA : les demandes de l'utilisateur (recherche, chat) passent avant les tâches de fond
/// (indexation, analyse détaillée, nouvelle description). Une tâche de fond attend simplement qu'aucune demande
/// de l'utilisateur ne soit en cours avant d'envoyer la photo suivante ; elle n'est jamais annulée pour autant.
/// </summary>
public sealed class ModelGate
{
    /// <summary>Priorité partagée par toute l'application (un seul serveur de modèle).</summary>
    public static ModelGate Shared { get; } = new();

    private readonly object _lock = new();
    private int _interactive;
    private TaskCompletionSource _idle = Completed();

    /// <summary>Nombre de demandes de l'utilisateur en cours.</summary>
    public int InteractiveCount
    {
        get { lock (_lock) return _interactive; }
    }

    /// <summary>Signale une demande de l'utilisateur jusqu'au Dispose.</summary>
    public IDisposable BeginInteractive()
    {
        lock (_lock)
        {
            if (_interactive++ == 0)
            {
                _idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
        return new Release(this);
    }

    /// <summary>Attend qu'aucune demande de l'utilisateur ne soit en cours (immédiat s'il n'y en a pas).</summary>
    public Task WaitForInteractiveAsync(CancellationToken cancellationToken)
    {
        Task idle;
        lock (_lock)
        {
            idle = _idle.Task;
        }
        return idle.WaitAsync(cancellationToken);
    }

    private void End()
    {
        lock (_lock)
        {
            if (_interactive > 0 && --_interactive == 0)
            {
                _idle.TrySetResult();
            }
        }
    }

    private static TaskCompletionSource Completed()
    {
        var tcs = new TaskCompletionSource();
        tcs.SetResult();
        return tcs;
    }

    private sealed class Release(ModelGate gate) : IDisposable
    {
        private int _done;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) gate.End();
        }
    }
}

/// <summary>Client du modèle qui respecte la priorité de <see cref="ModelGate"/>.</summary>
public sealed class PrioritizedVisionClient(IVisionClient inner, ModelGate gate, bool interactive) : IVisionClient
{
    public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
        ChatAsync(image, turns, null, cancellationToken);

    public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options,
        CancellationToken cancellationToken = default)
    {
        if (interactive)
        {
            using (gate.BeginInteractive())
            {
                return await inner.ChatAsync(image, turns, options, cancellationToken).ConfigureAwait(false);
            }
        }
        await gate.WaitForInteractiveAsync(cancellationToken).ConfigureAwait(false);
        return await inner.ChatAsync(image, turns, options, cancellationToken).ConfigureAwait(false);
    }
}
