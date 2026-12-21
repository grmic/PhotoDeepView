using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Une ligne « serveur » du bandeau d'indexation : photo en cours (chemin complet) et vitesse.</summary>
public sealed partial class WorkerLine : ObservableObject
{
    public WorkerLine(string server, string label)
    {
        Server = server;
        Label = label;
    }

    public string Server { get; }

    /// <summary>« 192.168.1.20:1234 » ou « localhost (127.0.0.1) ».</summary>
    public string Label { get; }

    /// <summary>Chemins complets des photos en cours sur ce serveur, un par ligne (plusieurs si deux modèles partagent l'adresse).</summary>
    [ObservableProperty] public partial string CurrentPath { get; private set; } = string.Empty;

    private readonly List<string> _paths = [];

    public void Begin(string path)
    {
        _paths.Add(path);
        CurrentPath = string.Join("\n", _paths);
    }

    public void End(string path)
    {
        _paths.Remove(path);
        CurrentPath = string.Join("\n", _paths);
    }

    /// <summary>Copie avec un nouveau libellé (adresse IP connue), photos en cours comprises.</summary>
    public WorkerLine WithLabel(string label)
    {
        var copy = new WorkerLine(Server, label) { Speed = Speed };
        foreach (var path in _paths) copy.Begin(path);
        return copy;
    }

    [ObservableProperty] public partial string Speed { get; set; } = string.Empty;
}

/// <summary>2.2 Suivi : vitesse en direct, photo en cours par serveur, bandeau et dossiers repliables, liste figée.</summary>
public partial class MainViewModel
{
    private ThroughputMeter? _meter;
    private readonly Dictionary<string, string> _serverLabels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Une ligne par serveur pendant l'indexation.</summary>
    public ObservableCollection<WorkerLine> WorkerLines { get; } = [];

    public bool HasWorkerLines => WorkerLines.Count > 0;

    /// <summary>« 12,5 images/min (5 dernières min) · 11,8 depuis le début », à côté du compteur.</summary>
    [ObservableProperty] public partial string TaskSpeed { get; private set; } = string.Empty;

    // --- Bandeau d'indexation repliable (point 8) ---

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskBannerExpanded), nameof(TaskBannerToggleLabel))]
    public partial bool TaskBannerCollapsed { get; set; }

    public bool TaskBannerExpanded => !TaskBannerCollapsed;

    public string TaskBannerToggleLabel => TaskBannerCollapsed ? "▸" : "▾";

    partial void OnTaskBannerCollapsedChanged(bool value)
    {
        if (Settings.TaskBannerCollapsed != value) SaveSettings(Settings with { TaskBannerCollapsed = value });
    }

    [RelayCommand]
    private void ToggleTaskBanner() => TaskBannerCollapsed = !TaskBannerCollapsed;

    // --- Zone « Dossiers de photos » repliable (point 2) ---

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PhotoFoldersExpanded), nameof(PhotoFoldersHeader))]
    public partial bool PhotoFoldersCollapsed { get; set; }

    public bool PhotoFoldersExpanded => !PhotoFoldersCollapsed;

    public string PhotoFoldersHeader => (PhotoFoldersCollapsed ? "▸ " : "▾ ") + L.T("Dossiers de photos");

    /// <summary>Résumé affiché quand la zone est repliée.</summary>
    public string PhotoFoldersSummary => PhotoFolders.Count == 0
        ? L.T("Aucun dossier.")
        : L.F("{0} dossier(s) : {1}", PhotoFolders.Count, string.Join(" · ", PhotoFolders.Select(f => f.Path)));

    partial void OnPhotoFoldersCollapsedChanged(bool value)
    {
        OnPropertyChanged(nameof(PhotoFoldersSummary));
        if (Settings.PhotoFoldersCollapsed != value) SaveSettings(Settings with { PhotoFoldersCollapsed = value });
    }

    [RelayCommand]
    private void TogglePhotoFolders() => PhotoFoldersCollapsed = !PhotoFoldersCollapsed;

    // --- Liste figée pendant l'indexation (points 5 et 7) ---

    /// <summary>Case « Figer la liste pendant l'indexation » : les photos indexées n'y entrent plus au fil de l'eau.</summary>
    [ObservableProperty] public partial bool FreezeResults { get; set; }

    partial void OnFreezeResultsChanged(bool value)
    {
        if (Settings.FreezeResultsDuringIndexing != value) SaveSettings(Settings with { FreezeResultsDuringIndexing = value });
        if (!value && _pendingNew.Count > 0) ShowNewImages();
    }

    private readonly HashSet<long> _pendingNew = [];

    /// <summary>Photos indexées depuis que la liste est figée.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingNew), nameof(PendingNewLabel))]
    public partial int PendingNewCount { get; private set; }

    public bool HasPendingNew => PendingNewCount > 0;

    public string PendingNewLabel => L.F("{0} nouvelle(s) image(s) : afficher", PendingNewCount);

    /// <summary>Photo indexée pendant que la liste est figée : comptée, pas affichée.</summary>
    private bool HoldIndexedPhoto(long id)
    {
        if (!FreezeResults) return false;
        if (_pendingNew.Add(id)) PendingNewCount = _pendingNew.Count;
        return true;
    }

    /// <summary>Bouton « N nouvelles images » : la liste est refaite (même recherche, mêmes filtres).</summary>
    [RelayCommand]
    private void ShowNewImages()
    {
        _pendingNew.Clear();
        PendingNewCount = 0;
        ReapplyLocationFilter();
    }

    /// <summary>Intervalle minimal entre deux rafraîchissements automatiques de la liste pendant l'indexation.</summary>
    public static readonly TimeSpan LiveRefreshInterval = TimeSpan.FromSeconds(10);

    private DateTimeOffset _lastLiveRefresh = DateTimeOffset.MinValue;
    private bool _liveRefreshScheduled;
    private bool _keepDetailWhileRefreshing;

    /// <summary>
    /// 2.10.14 : beaucoup de nouvelles photos, liste non figée. Depuis la 2.10.5, elles n'étaient qu'annoncées
    /// (« N nouvelles images : afficher ») même sans « Figer la vue » : pendant une première indexation, la liste restait
    /// sur les quelques photos du début. Elle est maintenant refaite d'un coup, au plus toutes les 10 secondes.
    /// </summary>
    private void ScheduleLiveRefresh()
    {
        if (_liveRefreshScheduled) return;
        _liveRefreshScheduled = true;
        var wait = _lastLiveRefresh + LiveRefreshInterval - DateTimeOffset.Now;
        if (wait < TimeSpan.FromMilliseconds(200)) wait = TimeSpan.FromMilliseconds(200);
        Avalonia.Threading.DispatcherTimer.RunOnce(() =>
        {
            _liveRefreshScheduled = false;
            if (_pendingNew.Count == 0) return;
            if (FreezeResults || IsSimilarMode)
            {
                PendingNewCount = _pendingNew.Count; // case cochée entre-temps, ou photos semblables : annoncées seulement
                return;
            }
            _lastLiveRefresh = DateTimeOffset.Now;
            RefreshKeepingSelection();
        }, wait);
    }

    /// <summary>
    /// Refait la liste (même recherche, mêmes filtres) sans toucher à la fiche affichée : la photo sélectionnée reste
    /// sélectionnée et une modification en cours dans sa fiche n'est pas perdue.
    /// </summary>
    private void RefreshKeepingSelection()
    {
        var selected = SelectedItem;
        _pendingNew.Clear();
        PendingNewCount = 0;
        _keepDetailWhileRefreshing = selected is not null;
        try
        {
            ReapplyLocationFilter();
            if (selected is null) return;
            var again = Results.FirstOrDefault(r => r.Photo.Id == selected.Photo.Id);
            if (again is null)
            {
                // Sortie des 2000 photos affichées : gardée en tête pour ne pas perdre la fiche en cours.
                again = selected;
                Results.Insert(0, again);
            }
            SelectedItem = again;
        }
        finally
        {
            _keepDetailWhileRefreshing = false;
        }
    }

    // --- Vitesse et photo en cours (points 1, 6, 9) ---

    private readonly Dictionary<string, DateTimeOffset> _photoStarts = new(StringComparer.Ordinal);

    /// <summary>Début d'une indexation : un compteur de vitesse et une ligne par serveur.</summary>
    private Progress<WorkerActivity> StartMonitoring(IEnumerable<string> servers)
    {
        _meter = new ThroughputMeter();
        _photoStarts.Clear();
        WorkerLines.Clear();
        foreach (var server in servers.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            WorkerLines.Add(new WorkerLine(server, ServerLabel(server)));
        }
        OnPropertyChanged(nameof(HasWorkerLines));
        TaskSpeed = string.Empty;
        return new Progress<WorkerActivity>(a =>
        {
            if (_meter is null) return;
            var line = WorkerLines.FirstOrDefault(l => string.Equals(l.Server, a.Server, StringComparison.OrdinalIgnoreCase));
            if (a.Finished)
            {
                // Seules les photos réellement traitées comptent (décrites par l'IA, ou indexées sans IA) : les photos
                // déjà décrites et inchangées sont sautées en une fraction de seconde et fausseraient la vitesse.
                var started = _photoStarts.Remove(a.Path, out var at) ? at : (DateTimeOffset?)null;
                if (a.Counted) _meter.Finished(a.Server, started);
                line?.End(a.Path);
            }
            else
            {
                _photoStarts[a.Path] = DateTimeOffset.Now;
                line?.Begin(a.Path);
            }
            RefreshSpeed();
        });
    }

    private void StopMonitoring()
    {
        _meter = null;
        WorkerLines.Clear();
        OnPropertyChanged(nameof(HasWorkerLines));
        TaskSpeed = string.Empty;
    }

    private void RefreshSpeed()
    {
        if (_meter is null) return;
        var culture = CultureInfo.GetCultureInfo(L.Language);
        var total = _meter.Measure();
        TaskSpeed = total.Done == 0 ? string.Empty
            : L.F("{0} images/min ({1} dernières min) · {2} depuis le début", ThroughputMeter.Format(total.Recent, culture),
                (int)ThroughputMeter.Window.TotalMinutes, ThroughputMeter.Format(total.Overall, culture));
        foreach (var line in WorkerLines)
        {
            var speed = _meter.Measure(line.Server);
            line.Speed = speed.Done == 0 ? string.Empty
                : L.F("{0} images/min · {1} photo(s)", ThroughputMeter.Format(speed.Recent, culture), speed.Done);
        }
    }

    /// <summary>Pause : le temps passé en pause ne compte pas dans la vitesse.</summary>
    private void PauseMonitoring(bool paused)
    {
        if (paused) _meter?.Pause();
        else _meter?.Resume();
    }

    /// <summary>Adresse du serveur avec son adresse IP (résolue une fois) : « mac-studio.local:1234 (192.168.1.20) ».</summary>
    private string ServerLabel(string server)
    {
        if (server == IndexingPipeline.LocalServer) return L.T("cet ordinateur (sans IA)");
        if (_serverLabels.TryGetValue(server, out var known)) return known;
        var label = server;
        var host = server.Contains(':', StringComparison.Ordinal) && !server.StartsWith('[') ? server[..server.LastIndexOf(':')] : server;
        if (!IPAddress.TryParse(host.Trim('[', ']'), out _))
        {
            _serverLabels[server] = label;
            // Résolution en arrière-plan : le libellé est complété dès que l'adresse est connue.
            _ = Task.Run(async () =>
            {
                try
                {
                    var addresses = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false);
                    var ip = addresses.FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) ?? addresses.FirstOrDefault();
                    if (ip is null) return;
                    var full = $"{server} ({ip})";
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        _serverLabels[server] = full;
                        var index = WorkerLines.ToList().FindIndex(l => l.Server == server);
                        if (index < 0) return;
                        WorkerLines[index] = WorkerLines[index].WithLabel(full);
                    });
                }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
                {
                    // Nom inconnu : on garde l'adresse telle quelle.
                }
            });
        }
        _serverLabels[server] = label;
        return label;
    }

    /// <summary>Dossier des PDF créés pour « Imprimer » ; ceux de plus de 7 jours sont effacés.</summary>
    public static string PrintFolder()
    {
        var folder = Path.Combine(Core.Settings.SettingsStore.DefaultDataFolder, "impression");
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder, "*.pdf"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-7)) File.Delete(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Encore ouvert dans le lecteur PDF : il sera effacé une prochaine fois.
            }
        }
        return folder;
    }
}
