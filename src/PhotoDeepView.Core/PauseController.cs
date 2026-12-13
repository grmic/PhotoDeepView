namespace PhotoDeepView.Core;

/// <summary>
/// Met l'indexation en pause entre deux photos. La photo en cours se termine d'abord,
/// pour que tout ce qui a été traité reste enregistré.
/// </summary>
public sealed class PauseController
{
    private readonly object _lock = new();
    private TaskCompletionSource _resumed = CompletedSource();

    public bool IsPaused { get; private set; }

    public void Pause()
    {
        lock (_lock)
        {
            if (IsPaused) return;
            IsPaused = true;
            _resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (!IsPaused) return;
            IsPaused = false;
            _resumed.TrySetResult();
        }
    }

    /// <summary>Attend la reprise si l'indexation est en pause ; l'arrêt (annulation) interrompt aussi l'attente.</summary>
    public Task WaitIfPausedAsync(CancellationToken cancellationToken)
    {
        Task wait;
        lock (_lock)
        {
            wait = _resumed.Task;
        }
        return wait.WaitAsync(cancellationToken);
    }

    private static TaskCompletionSource CompletedSource()
    {
        var tcs = new TaskCompletionSource();
        tcs.SetResult();
        return tcs;
    }
}
