using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Platform;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.1 Fiabilité : reconnexion aux serveurs d'IA (bandeau d'état), veille bloquée pendant les tâches, journal des erreurs.</summary>
public partial class MainViewModel
{
    /// <summary>État des serveurs d'IA en panne pendant une tâche (vide si tout répond).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasServerStatus))]
    public partial string ServerStatusText { get; private set; } = string.Empty;

    public bool HasServerStatus => ServerStatusText.Length > 0;

    private IDisposable? _sleepBlock;
    private Avalonia.Threading.DispatcherTimer? _serverStatusTimer;
    private string _reconnectedNote = string.Empty;
    private DateTimeOffset _reconnectedUntil;

    partial void OnSettingsChanged(AppSettings value)
    {
        VisionClientFactory.MaxServerWait = value.EffectiveServerWait;
        Core.Embedded.EmbeddedModelManager.Shared.Folder = value.EmbeddedModelsFolder;
        RefreshQuickPassChoices();
    }

    /// <summary>Abonnement à l'état des serveurs (une fois, au démarrage).</summary>
    private void WatchServerHealth()
    {
        ServerHealth.Shared.Changed += status => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (status.State == ServerState.Ok && ServerStatusText.Length > 0)
            {
                _reconnectedNote = ServerHealth.Describe(status, DateTimeOffset.Now);
                _reconnectedUntil = DateTimeOffset.Now.AddSeconds(8);
            }
            RefreshServerStatus();
        });
        // Le compte à rebours (« nouveau contrôle dans 12 s ») avance chaque seconde tant qu'un serveur est en panne.
        _serverStatusTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _serverStatusTimer.Tick += (_, _) => RefreshServerStatus();
    }

    private void RefreshServerStatus()
    {
        var now = DateTimeOffset.Now;
        var lines = ServerHealth.Shared.Waiting.Select(s => "⚠ " + ServerHealth.Describe(s, now)).ToList();
        if (now < _reconnectedUntil) lines.Add("✓ " + _reconnectedNote);
        ServerStatusText = string.Join("\n", lines);
        if (lines.Count > 0) _serverStatusTimer?.Start();
        else _serverStatusTimer?.Stop();
    }

    /// <summary>Début d'une tâche : la veille est bloquée si l'option est cochée (Paramètres › IA).</summary>
    private void BlockSleep(string title)
    {
        _sleepBlock?.Dispose();
        _sleepBlock = Settings.PreventSleepDuringTasks ? SleepInhibitor.Acquire(title) : null;
    }

    private void AllowSleep()
    {
        _sleepBlock?.Dispose();
        _sleepBlock = null;
    }

    /// <summary>Message de fin quand les serveurs d'IA sont restés injoignables trop longtemps.</summary>
    private static string ServerGaveUpMessage(ServerUnavailableException ex, int done) =>
        L.F("Indexation interrompue après {0} photo(s) : {1}", done, ex.Message);

    /// <summary>Dossier du journal des erreurs (menu Aide), créé s'il n'existe pas encore.</summary>
    public static string OpenErrorLogFolder()
    {
        Directory.CreateDirectory(Errors.LogFolder);
        return Errors.LogFolder;
    }
}
