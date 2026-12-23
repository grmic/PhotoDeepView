using PhotoDeepView.Core.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private CancellationTokenSource? _cts;
    private readonly PauseController _pause = new();
    private CancellationTokenSource _thumbnailsCts = new();

    public static string DataFolder => SettingsStore.DefaultDataFolder;
    public static string DefaultDatabasePath { get; } = Path.Combine(DataFolder, "photodeepview.db");

    /// <summary>Base d'indexation ouverte.</summary>
    public string DatabasePath => string.IsNullOrWhiteSpace(Settings.DatabasePath) ? DefaultDatabasePath : Settings.DatabasePath;

    public string WindowTitle => $"PhotoDeepView — {Path.GetFileName(DatabasePath)}";

    public SettingsStore SettingsStore { get; } = new(Path.Combine(DataFolder, "settings.json"));
    public ThumbnailCache Thumbnails { get; } = new(Path.Combine(DataFolder, "thumbnails"));

    /// <summary>Vignettes plus fines pour la grille agrandie (au-delà de la taille des vignettes ordinaires).</summary>
    public ThumbnailCache LargeThumbnails { get; } = new(Path.Combine(DataFolder, "thumbnails"), 512);

    // ---------- Liste ou grille (zoom) ----------

    public const double MinGridSize = 80;
    public const double MaxGridSize = 480;

    /// <summary>Liste des photos en grille de vignettes (mémorisé).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    public partial bool IsGridView { get; set; }

    public bool IsListView => !IsGridView;

    /// <summary>Taille des vignettes en grille, réglée par le curseur de zoom (mémorisée).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GridItemWidth), nameof(GridItemHeight))]
    public partial double GridSize { get; set; } = 160;

    public double GridItemWidth => GridSize + 16;
    public double GridItemHeight => GridSize + 44;

    /// <summary>Cache de vignettes adapté à l'affichage : les grandes au-delà de la taille ordinaire.</summary>
    private ThumbnailCache CurrentThumbnails => IsGridView && GridSize > Thumbnails.Size ? LargeThumbnails : Thumbnails;

    private bool ThumbnailsWanted => ShowThumbnails || IsGridView;

    partial void OnIsGridViewChanged(bool value)
    {
        if (Settings.ResultsAsGrid != value) SaveSettings(Settings with { ResultsAsGrid = value });
        if (ThumbnailsWanted) LoadThumbnails();
    }

    partial void OnGridSizeChanged(double value)
    {
        var size = (int)Math.Round(Math.Clamp(value, MinGridSize, MaxGridSize));
        if (Settings.GridThumbnailSize != size) SaveSettings(Settings with { GridThumbnailSize = size });
        if (IsGridView && size > Thumbnails.Size) LoadThumbnails(); // vignettes plus fines si le zoom dépasse
    }

    public MainViewModel()
    {
        PhotoItemViewModel.OnDemand = () => ThumbnailsWanted ? (CurrentThumbnails, _thumbnailsCts.Token) : null;
        IsFirstLaunch = !File.Exists(SettingsStore.FilePath);
        Settings = SettingsStore.Load();
        if (SettingsStore.LastBackup is { } unreadable)
        {
            Status = L.F("Paramètres illisibles, valeurs par défaut utilisées. L'ancien fichier est conservé : {0}", unreadable);
            Core.Diagnostics.ErrorLog.Note("ERREUR", L.T("Paramètres"), unreadable, Status);
        }
        if (!string.IsNullOrWhiteSpace(Settings.DatabasePath) && !File.Exists(Settings.DatabasePath))
        {
            // Base déplacée ou disque débranché : on revient à la base par défaut sans perdre la liste des récentes.
            Status = L.F("Base introuvable : {0}. Base par défaut utilisée.", Settings.DatabasePath);
            Settings = Settings with { DatabasePath = string.Empty };
        }
        foreach (var f in Settings.EffectivePhotoFolders) PhotoFolders.Add(new PhotoFolderItem(f, SavePhotoFolders));
        PhotoFolders.CollectionChanged += (_, _) => SavePhotoFolders();
        DescribeWithAi = Settings.DescribeWithAi;
        ModelGate.Shared.InteractiveChanged += OnInteractiveChanged;
        WatchServerHealth();
        TaskBannerCollapsed = Settings.TaskBannerCollapsed;
        PhotoFoldersCollapsed = Settings.PhotoFoldersCollapsed;
        FreezeResults = Settings.FreezeResultsDuringIndexing;
        PhotoFolders.CollectionChanged += (_, _) => OnPropertyChanged(nameof(PhotoFoldersSummary));
        string? databaseError = null;
        try
        {
            LoadCollections();
            LoadSavedQueries();
        }
        catch (Exception ex) when (ex is InvalidDataException or NewerDatabaseException)
        {
            // Base d'une version plus récente (ou fichier étranger) : on le dit au lieu de planter au démarrage.
            databaseError = ex.Message;
        }
        WatchFolders = Settings.WatchFolders;
        UpdateWatcher();
        Detail = new PhotoDetailViewModel(() => DatabasePath)
        {
            PublishLanguage = () => PublishLanguage,
            ModelName = () => Settings.Vision.Model,
        };
        Detail.WritePublishTexts = (id, ct) => WritePublishTextsAsync(id, PublishLanguage, Settings.PublishInstructions, ct);
        Detail.TranslateDescription = TranslateDescriptionAsync;
        Chat = new ChatViewModel(() => DatabasePath, () => Settings.Vision, SelectPhotoAsync, () => Detail.ReloadAnnotations());
        GridSize = Math.Clamp(Settings.GridThumbnailSize, MinGridSize, MaxGridSize);
        IsGridView = Settings.ResultsAsGrid;
        NaturalLanguageSearch = Settings.NaturalLanguageSearch;
        SearchPrecisionLevel = (int)Settings.SearchPrecision;
        if (databaseError is null)
        {
            RefreshLocations();
            ShowKeywordResults(); // affiche les photos déjà indexées
            StartHousekeeping();
        }
        else
        {
            Status = databaseError;
        }
    }

    public PhotoDetailViewModel Detail { get; }
    public ChatViewModel Chat { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelSummary), nameof(SemanticSearchAvailable), nameof(SearchPlaceholder), nameof(ShowPrecision), nameof(ShowThumbnails), nameof(ThumbnailSize), nameof(DatabasePath), nameof(WindowTitle))]
    public partial AppSettings Settings { get; private set; }

    public bool ShowThumbnails => Settings.ShowThumbnails;
    public double ThumbnailSize => Settings.ThumbnailSize;

    public string ModelSummary =>
        L.F("Modèle : {0} ({1}, {2}), descriptions en « {3} »", Settings.Vision.Model, ProviderLabels.Of(Settings.Vision.Provider), Settings.Vision.ServerName, Settings.Vision.Language);

    /// <summary>Dossiers de photos à indexer, chacun avec son option « sous-dossiers ».</summary>
    public ObservableCollection<PhotoFolderItem> PhotoFolders { get; } = [];

    public bool HasNoPhotoFolder => PhotoFolders.Count == 0;

    private void SavePhotoFolders()
    {
        SaveSettings(Settings with { PhotoFolders = PhotoFolders.Select(f => f.ToSetting()).ToList(), PhotoFolder = string.Empty });
        UpdateWatcher();
        RefreshLocations();
        OnPropertyChanged(nameof(HasNoPhotoFolder));
        StartCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Ajoute un dossier à la liste (sans doublon).</summary>
    public void AddPhotoFolder(string path)
    {
        if (PhotoFolders.Any(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))) return;
        PhotoFolders.Add(new PhotoFolderItem(new PhotoFolderSetting(path), SavePhotoFolders));
    }

    /// <summary>Retire un dossier de la liste : ses photos restent dans la base.</summary>
    [RelayCommand]
    private void RemovePhotoFolder(PhotoFolderItem? item)
    {
        if (item is not null) PhotoFolders.Remove(item);
    }

    [ObservableProperty]
    public partial bool DescribeWithAi { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(CancelCommand), nameof(TogglePauseCommand), nameof(DescribeMissingCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PauseLabel))]
    public partial bool IsPaused { get; set; }

    public string PauseLabel => IsPaused ? Resources.Strings.Resume : Resources.Strings.Pause;

    partial void OnIsPausedChanged(bool value)
    {
        OnPropertyChanged(nameof(TaskHeader));
        PauseMonitoring(value);
    }

    // Bandeau de la tâche de fond (indexation, analyse détaillée, nouvelle description) : toujours visible pendant
    // qu'elle tourne, quoi que fasse l'utilisateur (recherche, fiche, chat), avec Pause et Arrêter.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskHeader))]
    public partial string TaskTitle { get; private set; } = string.Empty;

    [ObservableProperty] public partial string TaskDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskCounter), nameof(TaskIndeterminate))]
    public partial int TaskTotal { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskCounter))]
    public partial int TaskDone { get; private set; }

    public bool TaskIndeterminate => TaskTotal <= 0;

    public string TaskHeader =>
        IsPaused ? L.F("{0} — en pause (la photo en cours se termine)", TaskTitle)
        : WaitingForUser ? L.F("{0} — en attente : votre recherche ou le chat passe d'abord, reprise automatique", TaskTitle)
        : L.F("{0} — en cours", TaskTitle);

    /// <summary>Une recherche ou une question au chat est en cours : les tâches de fond attendent puis reprennent seules.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TaskHeader))]
    public partial bool WaitingForUser { get; private set; }

    private void OnInteractiveChanged(bool active) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => WaitingForUser = active);

    public string TaskCounter => TaskTotal > 0 ? $"{TaskDone} / {TaskTotal}" : L.F("{0} photo(s)", TaskDone);

    /// <summary>Démarre une tâche de fond : un seul jeton d'arrêt, celui des boutons Pause et Arrêter.</summary>
    private CancellationToken BeginTask(string title, int total)
    {
        IsRunning = true;
        _pause.Resume();
        IsPaused = false;
        _cts = new CancellationTokenSource();
        TaskTitle = title;
        TaskTotal = total;
        TaskDone = 0;
        TaskDetail = string.Empty;
        BlockSleep(title);
        return _cts.Token;
    }

    private void EndTask()
    {
        AllowSleep();
        IsRunning = false;
        _pause.Resume();
        IsPaused = false;
        _cts?.Dispose();
        _cts = null;
        TaskTitle = TaskDetail = string.Empty;
        TaskTotal = TaskDone = 0;
        RefreshLocations(); // nombre de photos par emplacement
        // Photos signalées par la surveillance pendant la tâche : indexées maintenant.
        Avalonia.Threading.Dispatcher.UIThread.Post(StartWatchedIndexing, Avalonia.Threading.DispatcherPriority.Background);
        // Mots-clés des descriptions nouvelles ou corrigées, puis aperçus hors ligne des photos de disques externes.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = AfterTaskAsync(), Avalonia.Threading.DispatcherPriority.Background);
    }

    // --- Collections intelligentes : recherches enregistrées, refaites à chaque ouverture ---

    public ObservableCollection<SmartCollection> Collections { get; } = [];

    public bool HasCollections => Collections.Count > 0;

    [ObservableProperty]
    public partial SmartCollection? SelectedCollection { get; set; }

    private void LoadCollections()
    {
        Collections.Clear();
        if (File.Exists(DatabasePath))
        {
            using var db = new PhotoDatabase(DatabasePath);
            foreach (var c in db.GetCollections()) Collections.Add(c);
        }
        OnPropertyChanged(nameof(HasCollections));
    }

    /// <summary>Ouvrir une collection : sa recherche est refaite, avec les photos indexées depuis.</summary>
    async partial void OnSelectedCollectionChanged(SmartCollection? value)
    {
        if (value is null) return;
        _typingCts?.Cancel();
        _suppressLiveSearch = true;
        NaturalLanguageSearch = value.NaturalLanguage;
        SearchPrecisionLevel = value.Precision;
        SearchText = FilterQuery.Localize(value.Query); // 2.7 : requête de filtres réécrite dans la langue de l'interface
        // Filtre « Emplacements » de la collection ; sans filtre enregistré, tous les emplacements.
        RefreshLocations(value.Locations ?? new Core.Locations.LocationFilter(Locations.Select(l => l.Root).ToList(), true));
        AdvancedFilter = value.Technical ?? TechnicalFilter.None; // 2.6 : critères techniques de la collection
        _suppressLiveSearch = false;
        await SearchAsync();
        Status = L.F("Collection « {0} » : {1} photo(s), recherche refaite avec les photos actuelles.", value.Name, Results.Count);
    }

    /// <summary>La recherche affichée peut être enregistrée comme collection.</summary>
    public bool CanSaveCollection => !string.IsNullOrWhiteSpace(SearchText) || ActiveAdvancedFilter is not null;

    /// <summary>Enregistre la recherche affichée sous un nom (remplace une collection du même nom).</summary>
    public void SaveCurrentSearchAsCollection(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || !CanSaveCollection) return;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            db.SaveCollection(name, SearchText, IsNaturalLanguageMode, SearchPrecisionLevel, CurrentLocationFilter, ActiveAdvancedFilter);
        }
        LoadCollections();
        Status = L.F("Collection « {0} » enregistrée. Elle se met à jour à chaque ouverture.", name.Trim());
    }

    /// <summary>Supprime la collection choisie (la recherche enregistrée, pas les photos).</summary>
    public void DeleteCollection(SmartCollection collection)
    {
        using (var db = new PhotoDatabase(DatabasePath)) db.DeleteCollection(collection.Id);
        if (SelectedCollection?.Id == collection.Id) SelectedCollection = null;
        LoadCollections();
        Status = L.F("Collection « {0} » supprimée. Les photos ne sont pas touchées.", collection.Name);
    }

    // --- Surveillance des dossiers (Paramètres › Général, désactivée par défaut) ---

    private FolderWatcher? _watcher;
    private readonly HashSet<string> _watchQueue = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Case « Surveiller les dossiers » sous la liste des dossiers (désactivée par défaut).</summary>
    [ObservableProperty]
    public partial bool WatchFolders { get; set; }

    partial void OnWatchFoldersChanged(bool value)
    {
        if (Settings.WatchFolders == value) return;
        SaveSettings(Settings with { WatchFolders = value });
        UpdateWatcher();
    }

    /// <summary>Texte sous la liste des dossiers quand la surveillance est active.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWatchStatus))]
    public partial string WatchStatus { get; private set; } = string.Empty;

    public bool HasWatchStatus => WatchStatus.Length > 0;

    /// <summary>(Re)crée la surveillance selon les réglages et la liste des dossiers.</summary>
    private void UpdateWatcher()
    {
        _watcher?.Dispose();
        _watcher = null;
        WatchStatus = string.Empty;
        if (!Settings.WatchFolders || PhotoFolders.Count == 0) return;
        _watcher = new FolderWatcher(PhotoFolders.Select(f => f.ToSetting()));
        _watcher.PhotosChanged += paths => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            foreach (var p in paths) _watchQueue.Add(p);
            StartWatchedIndexing();
        });
        _watcher.Error += _ => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            WatchStatus = L.T("Surveillance : trop de changements d'un coup, certains ont pu être manqués. Lancez une indexation complète."));
        WatchStatus = _watcher.Folders.Count == 0 ? L.T("Surveillance activée, mais aucun dossier n'est accessible.")
            : L.F("Surveillance active : {0} dossier(s). Les nouvelles photos sont indexées automatiquement.", _watcher.Folders.Count);
    }

    /// <summary>Indexe les photos signalées par la surveillance, dès qu'aucune autre tâche ne tourne.</summary>
    private bool _shuttingDown;

    /// <summary>Annulé à la fermeture : arrête les travaux d'entretien (classement de la nature…) en cours.</summary>
    private readonly CancellationTokenSource _shutdownCts = new();

    /// <summary>
    /// Fermeture de l'application : surveillance coupée, tâche de fond arrêtée (la photo en cours est abandonnée,
    /// tout ce qui est fini est déjà enregistré), puis base refermée proprement (journal WAL vidé).
    /// </summary>
    public async Task ShutdownAsync(TimeSpan timeout)
    {
        _shuttingDown = true;
        _shutdownCts.Cancel();
        _watcher?.Dispose();
        _watcher = null;
        _watchQueue.Clear();
        _cts?.Cancel();
        _exportCts?.Cancel();
        Core.Embedded.EmbeddedModelManager.Shared.CancelAll(); // la partie reçue est gardée
        _pause.Resume();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while ((IsRunning || IsExporting) && clock.Elapsed < timeout) await Task.Delay(100);
        _housekeepingTimer?.Stop();
        if (Settings.HumanWorkAutoBackup)
        {
            // 2.6 : dernier état du travail humain. 2.10.3 : avec une grande base, l'écriture peut être longue ;
            // on ne la laisse pas bloquer la fermeture (la sauvegarde de l'heure précédente reste valable).
            var backup = BackupHumanWorkAsync(automatic: true);
            var left = timeout - clock.Elapsed;
            await Task.WhenAny(backup, Task.Delay(left > TimeSpan.FromSeconds(10) ? left : TimeSpan.FromSeconds(10)));
        }
        // 2.10.7 : le point de contrôle final peut prendre du temps avec un gros journal WAL ; 5 s le coupaient.
        await Task.WhenAny(Task.Run(() => PhotoDatabase.CloseAll(DatabasePath)), Task.Delay(TimeSpan.FromSeconds(30)));
    }

    private void StartWatchedIndexing()
    {
        if (_shuttingDown || IsRunning || _watchQueue.Count == 0) return;
        var batch = _watchQueue.ToList();
        _watchQueue.Clear();
        _ = RunIndexingAsync(L.F("Surveillance : {0} photo(s) nouvelle(s) ou modifiée(s)", batch.Count), _ => batch, []);
    }


    [ObservableProperty]
    public partial string Status { get; set; } = L.T("Prêt.");


    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public PhotoList Results { get; } = new();

    [ObservableProperty]
    public partial PhotoItemViewModel? SelectedItem { get; set; }

    async partial void OnSelectedItemChanged(PhotoItemViewModel? value)
    {
        if (_keepDetailWhileRefreshing) return; // 2.10.14 : liste rafraîchie pendant l'indexation, fiche inchangée
        Chat.SetPhoto(value?.Photo);
        await Detail.LoadAsync(value?.Photo.Id);
    }

    partial void OnDescribeWithAiChanged(bool value) => SaveSettings(Settings with { DescribeWithAi = value });

    /// <summary>La saisie est une description en langage naturel (sinon : mots-clés exacts).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SearchPlaceholder), nameof(ShowPrecision))]
    public partial bool NaturalLanguageSearch { get; set; }

    public string SearchPlaceholder => NaturalLanguageSearch && SemanticSearchAvailable
        ? Resources.Strings.SearchPlaceholderNatural
        : Resources.Strings.SearchPlaceholder;

    /// <summary>Un modèle d'embeddings est choisi dans les paramètres.</summary>
    public bool SemanticSearchAvailable => Settings.Embedding.Enabled;

    /// <summary>Le curseur de précision ne sert qu'à la recherche en langage naturel.</summary>
    public bool ShowPrecision => NaturalLanguageSearch && SemanticSearchAvailable;

    partial void OnNaturalLanguageSearchChanged(bool value)
    {
        if (Settings.NaturalLanguageSearch != value) SaveSettings(Settings with { NaturalLanguageSearch = value });
        // Retour à la recherche classique : la liste suit tout de suite le texte saisi.
        if (!IsNaturalLanguageMode) ShowKeywordResults();
    }

    /// <summary>La recherche se fait en langage naturel (lancée par Entrée ou le bouton, car elle coûte plus cher).</summary>
    private bool IsNaturalLanguageMode => NaturalLanguageSearch && SemanticSearchAvailable;

    private CancellationTokenSource? _typingCts;

    /// <summary>Délai après la dernière frappe avant de filtrer la liste.</summary>
    private static readonly TimeSpan TypingDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Recherche classique en temps réel : la liste se met à jour 250 ms après la dernière frappe.
    /// En langage naturel, seul un champ vidé réaffiche toute la base ; la recherche part avec Entrée ou le bouton.
    /// </summary>
    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(CanSaveCollection));
        OnPropertyChanged(nameof(IsFilterQuery));
        _typingCts?.Cancel();
        ValidateFilterWhileTyping(value);
        // 2.7 : une requête de filtres ne s'exécute qu'avec Entrée (ou « Rechercher »).
        if (_suppressLiveSearch || FilterQuery.IsFilter(value) || (IsNaturalLanguageMode && !string.IsNullOrWhiteSpace(value))) return;
        var cts = _typingCts = new CancellationTokenSource();
        _ = FilterAfterTypingAsync(cts.Token);
    }

    private bool _suppressLiveSearch;

    private async Task FilterAfterTypingAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(TypingDelay, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!token.IsCancellationRequested) ShowKeywordResults();
    }

    /// <summary>Résumé sous le champ de recherche classique : nombre de photos trouvées.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchSummary))]
    public partial string SearchSummary { get; private set; } = string.Empty;

    public bool HasSearchSummary => SearchSummary.Length > 0;

    /// <summary>Bouton ✕ du champ de recherche : vide le champ et réaffiche toute la base.</summary>
    [RelayCommand]
    private void ClearSearch()
    {
        _typingCts?.Cancel();
        _suppressLiveSearch = true;
        SearchText = string.Empty;
        _suppressLiveSearch = false;
        ShowKeywordResults();
    }

    /// <summary>Applique et enregistre de nouveaux réglages (fenêtre « Paramètres »).</summary>
    public void ApplySettings(AppSettings settings)
    {
        var thumbnailsChanged = settings.ShowThumbnails != Settings.ShowThumbnails;
        var watchChanged = settings.WatchFolders != Settings.WatchFolders;
        var languageChanged = L.Resolve(settings.UiLanguage) != L.Language;
        SaveSettings(settings);
        if (watchChanged) UpdateWatcher();
        if (thumbnailsChanged && settings.ShowThumbnails)
        {
            LoadThumbnails();
        }
        Status = languageChanged
            ? L.T("Paramètres enregistrés. Redémarrez PhotoDeepView pour changer la langue de l'interface.")
            : L.T("Paramètres enregistrés.");
    }

    /// <summary>
    /// Ouvre (ou crée, si le fichier n'existe pas encore) une base d'indexation et la retient dans les bases récentes.
    /// Renvoie un message d'erreur, ou null si tout s'est bien passé.
    /// </summary>
    public string? OpenDatabase(string path, bool create)
    {
        if (IsRunning)
        {
            return L.T("Arrêtez l'indexation avant de changer de base.");
        }
        if (create && File.Exists(path))
        {
            return L.T("Ce fichier existe déjà. Pour l'utiliser, passez par « Ouvrir une base ».");
        }
        if (!create && !PhotoDatabase.IsPhotoDeepViewDatabase(path))
        {
            return File.Exists(path) ? L.T("Ce fichier n'est pas une base PhotoDeepView.") : L.T("Fichier introuvable.");
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using (new PhotoDatabase(path)) { } // crée le schéma, ou met à jour une base plus ancienne
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return L.F("Impossible d'ouvrir la base : {0}", ex.Message);
        }

        if (Settings.HumanWorkAutoBackup) _ = BackupHumanWorkAsync(automatic: true, databasePath: DatabasePath); // base qu'on quitte
        SaveSettings(Settings.WithDatabase(path));
        StartHousekeeping();
        LoadCollections();
        LoadSavedQueries();
        RefreshLocations();
        SelectedItem = null;
        SearchText = string.Empty;
        ShowKeywordResults();
        Status = create ? L.F("Nouvelle base créée : {0}", path) : L.F("Base ouverte : {0} ({1} photo(s) affichée(s))", path, Results.Count);
        return null;
    }

    private void SaveSettings(AppSettings settings)
    {
        if (Settings is null) return; // pendant la construction
        Settings = settings;
        try
        {
            SettingsStore.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = L.F("Impossible d'enregistrer les paramètres : {0}", ex.Message);
        }
    }

    /// <summary>Sélectionne une photo par son identifiant (utilisé par le chat quand un nom de fichier est cité).</summary>
    private Task SelectPhotoAsync(long id)
    {
        var item = Results.FirstOrDefault(p => p.PhotoId == id);
        if (item is null)
        {
            using var db = new PhotoDatabase(DatabasePath);
            var photo = db.GetById(id);
            if (photo is null) return Task.CompletedTask;
            item = new PhotoItemViewModel(photo);
            Results.Insert(0, item);
            if (ThumbnailsWanted) _ = item.LoadThumbnailAsync(CurrentThumbnails, _thumbnailsCts.Token, onlyWhenShown: true);
        }
        SelectedItem = item;
        return Task.CompletedTask;
    }

    private bool CanStart() => !IsRunning && PhotoFolders.Any(f => !f.Missing);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task StartAsync()
    {
        var folders = PhotoFolders.Select(f => f.ToSetting()).ToList();
        var missing = PhotoFolders.Where(f => f.Missing).Select(f => f.Path).ToList();
        return RunIndexingAsync(L.F("Indexation de {0} dossier(s)", folders.Count), token => PhotoScanner.ScanAll(folders, token, Settings.ScanRules), missing);
    }

    /// <summary>Indexe des photos (un dossier entier, ou les photos signalées par la surveillance des dossiers).</summary>
    private async Task RunIndexingAsync(string title, Func<CancellationToken, IEnumerable<string>> paths, IReadOnlyList<string> missing)
    {
        var token = BeginTask(title, 0);
        _skippedByRules = 0;
        var counts = (Errors: 0, Done: 0);
        try
        {
            if (DescribeWithAi && Settings.IndexingMode != Core.Settings.IndexingMode.OnePass)
            {
                // 2.4 : passe rapide sans IA sur toutes les photos, puis l'IA (ou plus tard, au choix).
                var seen = new List<string>();
                IEnumerable<string> Remember(IEnumerable<string> source)
                {
                    foreach (var path in source)
                    {
                        lock (seen) seen.Add(path);
                        yield return path;
                    }
                }
                counts = await IndexPathsAsync(L.F("Passe rapide (sans IA) : {0}", title), Remember(paths(token)), counts, token, describe: false,
                    errorPhase: L.T("Passe rapide"));
                var queue = Settings.IndexingMode == Core.Settings.IndexingMode.QuickOnly
                    ? Core.Background.PriorityQueue.None : Settings.EffectiveDescriptionPriority;
                var (pending, plan) = await Task.Run(() =>
                {
                    using var db = new PhotoDatabase(DatabasePath);
                    var waiting = db.GetPathsWithoutDescription().ToHashSet(StringComparer.Ordinal);
                    var found = seen.Where(waiting.Contains).ToList();
                    if (queue.IsEmpty) return ((IReadOnlyList<string>)found, (Core.Background.PriorityPlan?)null);
                    // 2.6 : file de priorités de la description par l'IA.
                    var plan = DescriptionPriority_Order(db, found, queue);
                    return (plan.Paths, plan);
                }, token);
                if (plan is not null && PlanNote(plan) is { Length: > 0 } planNote) Status = planNote;
                if (Settings.IndexingMode == Core.Settings.IndexingMode.QuickOnly || pending.Count == 0)
                {
                    Status = pending.Count == 0 && plan is { Others: > 0 }
                        ? L.F("Passe rapide terminée ({0} erreur(s)). Aucune photo ne répond aux priorités de l'IA ; {1} autre(s) photo(s) attendent leur description.", counts.Errors, plan.Others)
                        : pending.Count == 0
                        ? L.F("Terminé. {0} erreur(s). Toutes les photos sont déjà décrites.", counts.Errors)
                        : L.F("Passe rapide terminée ({0} erreur(s)) : {1} photo(s) attendent leur description. Lancez l'IA avec Fichier › Décrire les photos sans description.", counts.Errors, pending.Count);
                    return;
                }
                TaskTotal = pending.Count;
                TaskDone = 0;
                counts = await IndexPathsAsync(DescriptionTitle(pending.Count, plan), pending, counts, token, describe: true);
            }
            else
            {
                counts = await IndexPathsAsync(title, paths(token), counts, token);
            }
            var note = missing.Count == 0 ? string.Empty : L.F(" Dossier(s) introuvable(s), ignoré(s) : {0}.", string.Join(", ", missing));
            if (_skippedByRules > 0) note += L.F(" {0} image(s) trop petite(s) ignorée(s) (Paramètres › Exclusions).", _skippedByRules);
            Status = L.F("Terminé. {0} erreur(s).{1} Base : {2}", counts.Errors, note, DatabasePath);
            await PrepareSemanticSearchCoreAsync(L.F("Terminé. {0} erreur(s).{1} ", counts.Errors, note), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.F("Arrêté. Les {0} photo(s) déjà traitée(s) sont enregistrées ; relancez pour continuer là où vous vous êtes arrêté.", _indexedSoFar);
        }
        catch (Core.Vision.ServerUnavailableException ex)
        {
            Status = ServerGaveUpMessage(ex, _indexedSoFar);
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            EndTask();
            // Pas de nouvelle recherche ici : la liste a été mise à jour au fil de l'eau,
            // et la relancer ferait perdre la photo sélectionnée.
        }
    }

    /// <summary>Photos traitées par l'indexation en cours (pour le message d'arrêt).</summary>
    private int _indexedSoFar;

    /// <summary>2.11 : images écartées par les règles pendant l'indexation en cours (trop petites).</summary>
    private int _skippedByRules;

    /// <summary>
    /// Cœur de l'indexation, dans une tâche de fond déjà commencée : un pipeline par serveur d'IA, la liste mise à jour
    /// au fil de l'eau. Renvoie le nombre d'erreurs et de photos traitées.
    /// </summary>
    private async Task<(int Errors, int Done)> IndexPathsAsync(string title, IEnumerable<string> paths, (int Errors, int Done) counts,
        CancellationToken token, bool? describe = null, string? errorPhase = null)
    {
        var ai = describe ?? DescribeWithAi;
        var errors = 0;
        var done = 0;
        _indexedSoFar = 0;
        var databases = new List<PhotoDatabase>();
        try
        {
            Directory.CreateDirectory(DataFolder);
            var lightroom = await LoadLightroomAsync();

            // Un pipeline par serveur d'IA (chacun sa connexion à la base) ; sans IA, un seul suffit.
            using var servers = new VisionWorkerSet(ai ? Settings.BackgroundVisionServers : [Settings.Vision]);
            var workers = new List<IndexingPipeline>();
            // 2.11 : dossiers ignorés et images trop petites (Paramètres › Exclusions), un vérificateur pour tous les pipelines.
            var rules = Settings.ScanRules;
            var ruleChecker = rules.CheckerFor(PhotoFolderPaths);
            // Sans IA (passe rapide), plusieurs photos à la fois sur cet ordinateur (2.5) : un pipeline par photo
            // traitée en même temps, chacun avec sa connexion à la base. Avec IA, un pipeline par serveur.
            var slots = ai ? servers.Servers : Enumerable.Repeat(servers.Servers[0], Settings.EffectiveQuickPassThreads).ToList();
            foreach (var (settings, client) in slots)
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                workers.Add(new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(),
                    new MagickImagePreparer(settings.EffectiveImageMaxSide), ai ? client : null,
                    settings, lightroom, new ColorAnalyzer())
                {
                    AnalyzeContent = ai && Settings.AnalyzeContentDuringIndexing,
                    Fingerprinter = new Core.Duplicates.VisualFingerprinter(),
                    FaceDetector = Settings.DetectFacesDuringIndexing ? Core.Faces.FaceAnalyzer.Shared : null,
                    Rules = rules,
                    RuleChecker = ruleChecker,
                });
            }
            TaskTitle = title + (ai ? servers.Summary : workers.Count > 1 ? L.F(" — {0} photos à la fois", workers.Count) : string.Empty);

            var progress = new Progress<IndexingProgress>(p =>
            {
                done = Math.Max(done, p.Processed);
                _indexedSoFar = done;
                TaskDone = done;
                if (p.Error is not null)
                {
                    errors++;
                    // La photo en cours est affichée par serveur ; ici, seulement les erreurs (chemin complet).
                    // 2.10.3 : les erreurs de la passe rapide restent affichées pendant la description par l'IA ;
                    // la phase est nommée pour ne pas les croire faites par l'IA sur des photos hors priorités.
                    TaskDetail = errorPhase is null
                        ? L.F("{0} erreur(s). Dernière : {1} : {2}", errors, p.CurrentPath, p.Error)
                        : L.F("{0} : {1} erreur(s). Dernière : {2} : {3}", errorPhase, errors, p.CurrentPath, p.Error);
                }
                if (p.PhotoId is { } id) ShowIndexedPhoto(id);
            });
            var activity = StartMonitoring(workers.Select(w => w.ServerName));
            try
            {
                await IndexingPipeline.RunParallelAsync(workers, paths, progress, token, _pause, activity);
            }
            finally
            {
                _skippedByRules += workers.Sum(w => w.SkippedByRules);
            }
            return (counts.Errors + errors, counts.Done + done);
        }
        finally
        {
            StopMonitoring();
            foreach (var db in databases) db.Dispose();
        }
    }

    private async Task<LightroomIndex?> LoadLightroomAsync()
    {
        var folder = Settings.LightroomFolder;
        if (!Directory.Exists(folder))
        {
            return null;
        }

        Status = L.T("Lecture des catalogues Lightroom…");
        var mappings = Settings.LightroomPathMappings;
        return await Task.Run(() =>
        {
            var index = new LightroomIndex(new PathNormalizer(mappings));
            var reader = new LightroomCatalogReader();
            foreach (var catalog in LightroomCatalogReader.FindCatalogs(folder))
            {
                index.Add(reader.ReadAll(catalog));
            }
            return index;
        });
    }

    /// <summary>
    /// Affiche dans la liste une photo qui vient d'être indexée, sans attendre la fin de l'indexation.
    /// La photo sélectionnée n'est pas remplacée, pour ne pas perdre une modification en cours dans sa fiche.
    /// </summary>
    private readonly List<long> _indexedToShow = [];

    /// <summary>Au-delà, les nouvelles photos d'un groupe sont annoncées (« N nouvelles images ») au lieu d'être insérées.</summary>
    private const int MaxInsertedPerBatch = 50;
    private bool _indexedFlushScheduled;

    /// <summary>
    /// Photo qui vient d'être indexée : ajoutée en tête de liste si elle répond à la recherche affichée.
    /// 2.10.3 : regroupées toutes les 0,4 s et lues dans la base hors du fil de l'interface ; avec plusieurs photos
    /// traitées à la fois, une lecture par photo sur ce fil faisait « mouliner » la fenêtre.
    /// </summary>
    internal void ShowIndexedPhoto(long id)
    {
        if (HoldIndexedPhoto(id)) return; // liste figée : « N nouvelles images »
        _indexedToShow.Add(id);
        if (_indexedFlushScheduled) return;
        _indexedFlushScheduled = true;
        Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = FlushIndexedPhotosAsync(), TimeSpan.FromMilliseconds(400));
    }

    internal async Task FlushIndexedPhotosAsync()
    {
        var ids = _indexedToShow.Distinct().ToList();
        _indexedToShow.Clear();
        try
        {
            if (FilterQuery.IsFilter(SearchText)) return; // 2.7 : résultats d'une requête de filtres : refaire la recherche
            // Recherche en langage naturel affichée : son classement ne doit pas être bousculé.
            if (NaturalLanguageSearch && !string.IsNullOrWhiteSpace(SearchText)) return;
            var (path, search, scope, tech) = (DatabasePath, SearchText, CurrentLocationScope, ActiveAdvancedFilter);
            var photos = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var found = new List<PhotoRecord>();
                foreach (var id in ids)
                {
                    if (db.GetById(id) is { } photo && db.Matches(id, search, scope, tech)) found.Add(photo);
                }
                return found;
            });
            if (path != DatabasePath || search != SearchText) return; // recherche changée entre-temps
            // 2.10.4 : positions calculées une seule fois. Les insertions en tête décalent toutes les lignes du même
            // nombre : on garde ce décalage au lieu de recalculer les positions après chaque photo (avec 94 000 photos
            // affichées, ce recalcul bloquait la fenêtre et, avec elle, l'indexation).
            var wanted = photos.Select(p => p.Id).ToHashSet();
            var positions = new Dictionary<long, int>(wanted.Count);
            for (var i = 0; i < Results.Count && positions.Count < wanted.Count; i++)
            {
                if (wanted.Contains(Results[i].PhotoId)) positions.TryAdd(Results[i].PhotoId, i);
            }
            // 2.10.5 : un gros groupe de nouvelles photos n'est pas inséré une à une en tête d'une liste de 100 000
            // lignes (chaque insertion décale toute la liste et redessine) : il passe par « N nouvelles images ».
            var fresh = photos.Count(p => !positions.ContainsKey(p.Id));
            // 2.11 : liste triée autrement que par date d'indexation : une nouvelle photo n'a pas sa place en tête, la liste
            // est refaite (au plus toutes les 10 s) pour la mettre à sa place.
            if (fresh > MaxInsertedPerBatch || (fresh > 0 && ResultsOrder != ResultsOrder.IndexedDesc))
            {
                foreach (var photo in photos.Where(p => !positions.ContainsKey(p.Id))) _pendingNew.Add(photo.Id);
                photos = photos.Where(p => positions.ContainsKey(p.Id)).ToList();
                // 2.10.14 : « Figer la vue » décochée, la liste est refaite d'un coup, au plus toutes les 10 s, au lieu
                // d'attendre un clic sur « N nouvelles images » (la liste semblait figée sur les premières photos).
                if (FreezeResults) PendingNewCount = _pendingNew.Count;
                else ScheduleLiveRefresh();
            }
            var inserted = 0;
            foreach (var photo in photos)
            {
                var item = new PhotoItemViewModel(photo);
                if (positions.TryGetValue(photo.Id, out var index) && index + inserted < Results.Count
                    && Results[index + inserted].PhotoId == photo.Id)
                {
                    if (ReferenceEquals(Results[index + inserted], SelectedItem)) continue;
                    Results[index + inserted] = item;
                }
                else
                {
                    Results.Insert(0, item);
                    inserted++;
                }
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Base momentanément occupée : les photos apparaîtront à la prochaine recherche.
        }
        finally
        {
            _indexedFlushScheduled = false;
            if (_indexedToShow.Count > 0)
            {
                _indexedFlushScheduled = true;
                Avalonia.Threading.DispatcherTimer.RunOnce(() => _ = FlushIndexedPhotosAsync(), TimeSpan.FromMilliseconds(400));
            }
        }
    }

    /// <summary>Nombre de photos parmi <paramref name="items"/> dont la fiche a été modifiée à la main.</summary>
    public int CountUserEdited(IReadOnlyList<PhotoItemViewModel> items)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return items.Count(i => db.GetById(i.Photo.Id)?.UserEdited == true);
    }

    /// <summary>
    /// Refait la description des photos choisies avec le prompt actuel (Paramètres › Prompts).
    /// Les fiches modifiées à la main ne sont remplacées que si <paramref name="overwriteUserEdited"/> est vrai.
    /// Le bouton « Arrêter » interrompt l'opération ; les photos déjà traitées gardent leur nouvelle description.
    /// </summary>
    public async Task RedescribeAsync(IReadOnlyList<PhotoItemViewModel> items, bool overwriteUserEdited)
    {
        if (items.Count == 0 || IsRunning) return;
        var token = BeginTask(L.T("Nouvelle description"), items.Count);
        int done = 0, skipped = 0, failed = 0;
        var databases = new List<PhotoDatabase>();
        try
        {
            using var servers = new VisionWorkerSet(Settings.BackgroundVisionServers);
            TaskTitle += servers.Summary;
            var selectedId = SelectedItem?.Photo.Id;
            var names = items.ToDictionary(i => i.Photo.Id, i => i.FileName);
            // Un travailleur par serveur d'IA, chacun avec sa connexion à la base.
            var workers = servers.Servers.Select(server =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                var redescriber = new PhotoRedescriber(db, server.Client,
                    new MagickImagePreparer(server.Settings.EffectiveImageMaxSide), server.Settings);
                return (Func<long, CancellationToken, Task<RedescribeOutcome>>)(async (id, ct) =>
                {
                    var outcome = await redescriber.RedescribeAsync(id, overwriteUserEdited, ct);
                    if (outcome == RedescribeOutcome.Described)
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => RefreshItem(id, selectedId));
                    }
                    return outcome;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(names.Keys.ToList(), workers,
                _pause, new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token,
                isFailure: o => o is not (RedescribeOutcome.Described or RedescribeOutcome.SkippedUserEdited)));
            done = result.Outcomes.Values.Count(o => o == RedescribeOutcome.Described);
            skipped = result.Outcomes.Values.Count(o => o == RedescribeOutcome.SkippedUserEdited);
            failed = items.Count - done - skipped;
            Status = RedescribeSummary(done, skipped, failed);
            await PrepareSemanticSearchCoreAsync(Status + " ", token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Arrêté. Les photos déjà traitées gardent leur nouvelle description.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
        }
    }

    /// <summary>Avancement d'une tâche de fond dans le bandeau ; une attente (serveur occupé) y est expliquée.</summary>
    private void ShowBatchProgress(BatchProgress p, IReadOnlyDictionary<long, string> names)
    {
        TaskDone = p.Done;
        if (p.Done >= p.Total)
        {
            TaskDetail = p.Failed > 0 ? L.F("Terminé, {0} échec(s).", p.Failed) : L.T("Terminé.");
            return;
        }
        var name = names.TryGetValue(p.CurrentId, out var n) ? n : string.Empty;
        var parts = new List<string> { L.F("Photo {0} sur {1} : {2}", p.Done + 1, p.Total, name) };
        if (p.Attempt > 1 || p.Waiting is not null) parts.Add(L.F("essai {0}/{1}", p.Attempt, BatchRunner.Attempts));
        if (p.Failed > 0) parts.Add(L.F("{0} échec(s)", p.Failed));
        TaskDetail = string.Join(" — ", parts) + (p.Waiting is null ? string.Empty : $". {p.Waiting}");
    }

    private static string RedescribeSummary(int done, int skipped, int failed) =>
        L.F("{0} photo(s) décrite(s) à nouveau avec le prompt actuel", done)
        + (skipped > 0 ? L.F(", {0} fiche(s) modifiée(s) à la main laissée(s) telle(s) quelle(s)", skipped) : "")
        + (failed > 0 ? L.F(", {0} impossible(s) (fichier introuvable, format non pris en charge ou erreur du modèle)", failed) : "")
        + ".";

    /// <summary>Nombre de photos dont l'inventaire des éléments visibles a été corrigé à la main.</summary>
    public int CountUserEditedElements(IReadOnlyList<long> ids)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return ids.Count(id => db.GetElements(id).UserEdited);
    }

    /// <summary>Photos de la base pas encore analysées en détail (« Analyser le contenu de toute la base »).</summary>
    public IReadOnlyList<long> IdsWithoutElements()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.IdsWithoutElements();
    }

    /// <summary>
    /// Analyse détaillée du contenu : le modèle vision dresse l'inventaire des éléments visibles de chaque photo.
    /// En tâche de fond, avec Pause (après la photo en cours) et Arrêter ; les photos déjà analysées restent enregistrées.
    /// Les inventaires corrigés à la main ne sont remplacés que si <paramref name="overwriteUserEdited"/> est vrai.
    /// </summary>
    public async Task AnalyzeContentAsync(IReadOnlyList<long> ids, bool overwriteUserEdited)
    {
        if (ids.Count == 0 || IsRunning) return;
        var token = BeginTask(L.T("Analyse détaillée du contenu"), ids.Count);
        var databases = new List<PhotoDatabase>();
        try
        {
            using var servers = new VisionWorkerSet(Settings.BackgroundVisionServers);
            TaskTitle += servers.Summary;
            IReadOnlyDictionary<long, string> names;
            using (var db = new PhotoDatabase(DatabasePath)) names = db.GetFileNames(ids);
            // Un travailleur par serveur d'IA, chacun avec sa connexion à la base.
            var workers = servers.Servers.Select(server =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                var analyzer = new ContentAnalyzer(db, server.Client,
                    new MagickImagePreparer(server.Settings.EffectiveImageMaxSide), server.Settings);
                return (Func<long, CancellationToken, Task<AnalysisOutcome>>)(async (id, ct) =>
                {
                    var outcome = await analyzer.AnalyzeAsync(id, overwriteUserEdited, ct);
                    if (outcome == AnalysisOutcome.Analyzed)
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (SelectedItem?.Photo.Id == id) _ = Detail.LoadAsync(id);
                        });
                    }
                    return outcome;
                });
            }).ToList();
            var model = Settings.Vision.Model;
            var path = DatabasePath;
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers,
                _pause, new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token,
                // Au bout des essais : photo marquée « échec d'analyse » (raison dans la fiche), puis la suivante.
                onGiveUp: (id, ex) =>
                {
                    using var db = new PhotoDatabase(path);
                    db.SetElementsError(id, BatchRunner.Describe(ex), model);
                },
                isFailure: o => o is not (AnalysisOutcome.Analyzed or AnalysisOutcome.SkippedUserEdited)));
            var done = result.Outcomes.Values.Count(o => o == AnalysisOutcome.Analyzed);
            var skipped = result.Outcomes.Values.Count(o => o == AnalysisOutcome.SkippedUserEdited);
            Status = AnalysisSummary(done, skipped, ids.Count - done - skipped);
            await PrepareSemanticSearchCoreAsync(Status + " ", token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Analyse arrêtée. Les photos déjà analysées sont enregistrées ; ")
                + L.T("« Analyser le contenu de toute la base » reprend là où vous vous êtes arrêté.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
        }
    }

    private static string AnalysisSummary(int done, int skipped, int failed) =>
        L.F("Contenu analysé en détail pour {0} photo(s)", done)
        + (skipped > 0 ? L.F(", {0} inventaire(s) corrigé(s) à la main laissé(s) tel(s) quel(s)", skipped) : "")
        + (failed > 0 ? L.F(", {0} impossible(s) (fichier introuvable, format non pris en charge, réponse illisible ou erreur du modèle)", failed) : "")
        + ".";

    /// <summary>Met à jour une photo dans la liste après sa nouvelle description, et sa fiche si elle est affichée.</summary>
    private void RefreshItem(long id, long? selectedId)
    {
        // Connexion propre : la tâche de fond utilise la sienne sur un autre fil.
        PhotoRecord? photo;
        using (var db = new PhotoDatabase(DatabasePath)) photo = db.GetById(id);
        var index = Results.ToList().FindIndex(i => i.PhotoId == id);
        if (photo is null || index < 0) return;
        if (id == selectedId)
        {
            // Fiche affichée : on la recharge sans changer la sélection.
            _ = Detail.LoadAsync(id);
            return;
        }
        var item = new PhotoItemViewModel(photo);
        Results[index] = item;
        if (ThumbnailsWanted) _ = item.LoadThumbnailAsync(CurrentThumbnails, _thumbnailsCts.Token, onlyWhenShown: true);
    }

    /// <summary>Affiche dans la liste principale les photos choisies (un groupe de doublons…).</summary>
    public void ShowPhotos(IReadOnlyList<long> ids, string note, IReadOnlyDictionary<long, string>? scores = null)
    {
        _lastSearch = null;
        ShownSeries = null;
        LeaveSimilarMode();
        _shownIds = (ids, note, scores);
        OnPropertyChanged(nameof(PrecisionLabel));
        SearchWarning = string.Empty;
        ResetResults();
        var scope = CurrentLocationScope;
        var hidden = 0;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            foreach (var id in ids)
            {
                if (db.GetById(id) is not { } photo) continue;
                if (scope?.Accepts(photo.Path) == false)
                {
                    hidden++;
                    continue;
                }
                Results.Add(new PhotoItemViewModel(photo) { Score = scores?.GetValueOrDefault(id) });
            }
        }
        if (ThumbnailsWanted) LoadThumbnails();
        SearchSummary = L.F("{0} photo(s) : {1}", Results.Count, note)
            + (hidden > 0 ? L.F(" ({0} masquée(s) par le filtre « Emplacements »)", hidden) : string.Empty);
        if (Results.Count > 0) SelectedItem = Results[0];
    }

    /// <summary>
    /// Retire de l'index des photos par leur identifiant et les exclut des prochaines indexations.
    /// La base seulement : les fichiers ne sont jamais touchés.
    /// </summary>
    public int RemoveFromIndex(IReadOnlyList<long> ids, bool exclude = true)
    {
        using var db = new PhotoDatabase(DatabasePath);
        if (!exclude)
        {
            // 2.10.13 : fiche en double d'un fichier indexé sous un chemin écrit autrement. L'exclure exclurait aussi
            // l'autre fiche (les exclusions ignorent la casse) : on la met seulement à la corbeille.
            var removed = TrashPhotos(db, ids, L.T("Fiche en double du même fichier"));
            Status = L.F("{0} fiche(s) en double mise(s) à la corbeille. Chaque fichier reste indexé une fois ; les fichiers n'ont pas été touchés.", removed);
            return removed;
        }
        var paths = ids.Select(id => db.GetById(id)?.Path).Where(p => p is not null).Select(p => p!).ToList();
        db.AddExclusions(paths);
        var deleted = TrashPhotos(db, ids, L.T("Retirée et exclue"));
        Status = L.F("{0} photo(s) mise(s) à la corbeille et exclue(s) des prochaines indexations. Les fichiers n'ont pas été touchés.", deleted);
        return deleted;
    }

    // ---------- Export (v0.6) ----------
    // L'export est local (fichiers et base, sans modèle d'IA) : il a son propre bandeau et son propre bouton Arrêter,
    // et tourne en même temps qu'une indexation ou une analyse, sans attendre ni la bloquer.

    private CancellationTokenSource? _exportCts;

    [ObservableProperty] public partial bool IsExporting { get; private set; }
    [ObservableProperty] public partial string ExportTitle { get; private set; } = string.Empty;
    [ObservableProperty] public partial string ExportDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportCounter))]
    public partial int ExportDone { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportCounter))]
    public partial int ExportTotal { get; private set; }

    public string ExportCounter => $"{ExportDone} / {ExportTotal}";

    [RelayCommand]
    private void CancelExport() => _exportCts?.Cancel();

    private CancellationToken? BeginExport(string title, int total)
    {
        if (IsExporting)
        {
            Status = L.T("Un export est déjà en cours : attendez qu'il se termine ou arrêtez-le.");
            return null;
        }
        _exportCts = new CancellationTokenSource();
        IsExporting = true;
        ExportTitle = title;
        ExportTotal = total;
        ExportDone = 0;
        ExportDetail = string.Empty;
        return _exportCts.Token;
    }

    private void EndExport()
    {
        IsExporting = false;
        _exportCts?.Dispose();
        _exportCts = null;
        ExportTitle = ExportDetail = string.Empty;
        ExportDone = ExportTotal = 0;
    }

    private IReadOnlyList<Core.Export.ExportItem> CollectExport(IReadOnlyList<long> ids, string? collection = null)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return Core.Export.ExportItem.Collect(db, ids, collection);
    }

    /// <summary>Mémorise les attributs choisis (communs à tous les exports) et le mode des textes longs de la planche-contact.</summary>
    public void RememberExportChoice(IReadOnlyList<string> fields, int longText)
    {
        if (Settings.ExportFields.SequenceEqual(fields) && Settings.ContactSheetLongText == longText) return;
        SaveSettings(Settings with { ExportFields = [.. fields], ContactSheetLongText = longText });
    }

    /// <summary>Mémorise la durée choisie dans la visionneuse pour le prochain diaporama.</summary>
    public void RememberSlideshowSeconds(int seconds)
    {
        if (Settings.SlideshowSeconds != seconds) SaveSettings(Settings with { SlideshowSeconds = seconds });
    }

    /// <summary>Tableau CSV des fiches (rapide : pas de tâche de fond).</summary>
    public async Task ExportCsvAsync(IReadOnlyList<long> ids, string path, IReadOnlyList<string>? fields = null, string? collection = null)
    {
        try
        {
            var items = await Task.Run(() => CollectExport(ids, collection));
            await Task.Run(() => Core.Export.CsvExporter.Write(path, items, fields,
                Core.Export.CsvExporter.SystemSeparator(System.Globalization.CultureInfo.CurrentCulture)));
            Status = L.F("Tableau CSV enregistré : {0} photo(s) dans {1}", items.Count, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = L.F("Export CSV impossible : {0}", ex.Message);
        }
    }

    /// <summary>Planche-contact PDF, en tâche de fond (les vignettes sont recalculées depuis les fichiers).</summary>
    public async Task ExportContactSheetAsync(IReadOnlyList<long> ids, string path, Core.Export.ContactSheetOptions options, string? collection = null,
        bool print = false)
    {
        if (BeginExport(L.T("Planche-contact PDF"), ids.Count) is not { } token) return;
        try
        {
            var items = await Task.Run(() => CollectExport(ids, collection));
            // Créé ici, sur le fil de l'interface, pour que l'avancement y soit rapporté.
            var progress = new Progress<int>(n => { ExportDone = n; ExportDetail = n <= items.Count && n > 0 ? items[n - 1].FileName : string.Empty; });
            await Task.Run(() => Core.Export.ContactSheet.CreateAsync(path, items, options, progress, token));
            if (print)
            {
                // 2.2 « Imprimer » : le PDF s'ouvre dans le lecteur du système, qui offre l'impression
                // avec le choix de l'imprimante, du papier et des marges.
                Status = Core.Platform.FileLauncher.OpenDocument(path)
                         ?? L.F("Planche-contact ouverte pour l'impression ({0} photo(s)) : imprimez-la depuis le lecteur PDF.", items.Count);
            }
            else Status = L.F("Planche-contact enregistrée : {0} photo(s) dans {1}", items.Count, path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Planche-contact annulée.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status = L.F("Planche-contact impossible : {0}", ex.Message);
        }
        finally
        {
            EndExport();
        }
    }

    /// <summary>Mini-site HTML hors ligne, en tâche de fond (vignettes et images réduites recalculées depuis les fichiers).</summary>
    public async Task ExportHtmlAsync(IReadOnlyList<long> ids, string parentFolder, Core.Export.HtmlExportOptions options, string? collection = null)
    {
        if (BeginExport(L.T("Mini-site HTML"), ids.Count) is not { } token) return;
        try
        {
            var items = await Task.Run(() => CollectExport(ids, collection));
            var progress = new Progress<int>(n => { ExportDone = n; ExportDetail = n <= items.Count && n > 0 ? items[n - 1].FileName : string.Empty; });
            var index = await Task.Run(() => Core.Export.HtmlExporter.CreateAsync(parentFolder, items, options, progress, token));
            Status = L.F("Mini-site HTML créé : {0} photo(s). Ouvrez {1} dans un navigateur.", items.Count, index);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Mini-site HTML arrêté. Le dossier commencé peut être supprimé.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = L.F("Mini-site HTML impossible : {0}", ex.Message);
        }
        finally
        {
            EndExport();
        }
    }

    /// <summary>Copie les fichiers des photos dans un dossier : jamais d'écrasement, jamais de déplacement ni de suppression.</summary>
    public async Task CopyPhotosAsync(IReadOnlyList<long> ids, string folder, bool includeSidecars)
    {
        if (BeginExport(L.T("Copie des photos"), ids.Count) is not { } token) return;
        try
        {
            var items = await Task.Run(() => CollectExport(ids));
            var progress = new Progress<int>(n => ExportDone = n);
            var result = await Task.Run(() => Core.Export.PhotoCopier.CopyAsync(items.Select(i => i.Photo.Path).ToList(), folder,
                includeSidecars, progress, token));
            var parts = new List<string> { L.F("{0} photo(s) copiée(s) dans {1}", result.Copied, folder) };
            if (result.Renamed > 0) parts.Add(L.F("{0} renommée(s) pour ne rien écraser", result.Renamed));
            if (result.Sidecars > 0) parts.Add(L.F("{0} fichier(s) annexe(s)", result.Sidecars));
            if (result.Missing > 0) parts.Add(L.F("{0} introuvable(s)", result.Missing));
            if (result.Errors.Count > 0) parts.Add(L.F("{0} erreur(s) : {1}", result.Errors.Count, result.Errors[0]));
            Status = string.Join(", ", parts) + ".";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Copie arrêtée. Les photos déjà copiées restent dans le dossier.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = L.F("Copie impossible : {0}", ex.Message);
        }
        finally
        {
            EndExport();
        }
    }

    /// <summary>Cherche en local (sans IA) les visages des photos qui n'ont pas encore été analysées, en tâche de fond.</summary>
    public async Task DetectMissingFacesAsync()
    {
        if (IsRunning)
        {
            Status = L.T("L'indexation en cours calcule déjà les visages : relancez après la fin si certaines manquent encore.");
            return;
        }
        if (Core.Faces.FaceAnalyzer.Shared is not { } analyzer)
        {
            Status = L.F("Reconnaissance des visages indisponible sur cet ordinateur : {0}", Core.Faces.FaceAnalyzer.UnavailableReason);
            return;
        }
        IReadOnlyList<long> ids;
        IReadOnlyDictionary<long, string> names;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            ids = db.IdsWithoutFaceAnalysis();
            names = db.GetFileNames(ids);
        }
        if (ids.Count == 0) return;
        var token = BeginTask(L.T("Recherche des visages (Personnes)"), ids.Count);
        var databases = new List<PhotoDatabase>();
        try
        {
            // Deux travailleurs : l'un prépare l'image pendant que l'autre fait tourner les modèles (qui utilisent déjà plusieurs cœurs).
            var workers = Enumerable.Range(0, 2).Select(_ =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                return (Func<long, CancellationToken, Task<bool>>)(async (id, ct) =>
                {
                    if (db.GetById(id) is not { } photo || !File.Exists(photo.Path) || !analyzer.CanAnalyze(photo.Path)) return false;
                    db.ReplaceFaces(id, await analyzer.AnalyzeAsync(photo.Path, ct));
                    return true;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers, _pause,
                new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token,
                delay: (_, _) => Task.CompletedTask, isFailure: ok => !ok));
            Status = L.F("Visages cherchés sur {0} photo(s)", result.Outcomes.Values.Count(ok => ok))
                + (result.Failed > 0 ? L.F(", {0} impossible(s) (fichier introuvable ou illisible).", result.Failed) : ".");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Recherche des visages arrêtée. Relancez-la pour continuer.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
        }
    }

    /// <summary>Calcule en local (sans IA) les empreintes visuelles manquantes, en tâche de fond.</summary>
    public async Task ComputeFingerprintsAsync()
    {
        if (IsRunning)
        {
            Status = L.T("L'indexation en cours calcule déjà les empreintes : relancez après la fin si certaines manquent encore.");
            return;
        }
        IReadOnlyList<long> ids;
        IReadOnlyDictionary<long, string> names;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            ids = db.IdsWithoutFingerprint();
            names = db.GetFileNames(ids);
        }
        if (ids.Count == 0) return;
        var token = BeginTask(L.T("Empreintes visuelles (doublons et photos semblables)"), ids.Count);
        var databases = new List<PhotoDatabase>();
        try
        {
            // Calcul local : un travailleur par moitié de cœur, chacun avec sa connexion à la base.
            var workers = Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount / 2, 1, 6)).Select(_ =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                var fingerprinter = new Core.Duplicates.VisualFingerprinter();
                return (Func<long, CancellationToken, Task<bool>>)(async (id, ct) =>
                {
                    if (db.GetById(id) is not { } photo || !File.Exists(photo.Path) || !fingerprinter.CanCompute(photo.Path)) return false;
                    db.SetFingerprint(id, await fingerprinter.ComputeAsync(photo.Path, ct));
                    return true;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers, _pause,
                new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token,
                delay: (_, _) => Task.CompletedTask, isFailure: ok => !ok));
            Status = L.F("Empreintes visuelles calculées pour {0} photo(s)", result.Outcomes.Values.Count(ok => ok))
                + (result.Failed > 0 ? L.F(", {0} impossible(s) (fichier introuvable ou illisible).", result.Failed) : ".");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Calcul des empreintes arrêté. Relancez-le pour continuer.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
        }
    }

    /// <summary>Supprime des photos de l'index (base seulement : les fichiers ne sont pas touchés).</summary>
    public void DeleteFromIndex(IReadOnlyList<PhotoItemViewModel> items, bool exclude)
    {
        if (items.Count == 0) return;
        try
        {
            int deleted;
            using (var db = new PhotoDatabase(DatabasePath))
            {
                if (exclude)
                {
                    db.AddExclusions(items.Select(i => i.Photo.Path));
                }
                // 2.6 : à la corbeille, restaurable pendant le délai choisi.
                deleted = db.MoveToTrash(items.Select(i => i.Photo.Id), exclude ? L.T("Retirée et exclue") : L.T("Retirée de l'index"));
            }
            if (SelectedItem is not null && items.Contains(SelectedItem))
            {
                SelectedItem = null;
            }
            foreach (var item in items)
            {
                Results.Remove(item);
            }
            Status = exclude
                ? L.F("{0} photo(s) mise(s) à la corbeille et exclue(s) des prochaines indexations. Les fichiers n'ont pas été touchés.", deleted)
                : L.F("{0} photo(s) mise(s) à la corbeille (Fichier › Corbeille pour les restaurer). Les fichiers n'ont pas été touchés.", deleted);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Status = L.F("Suppression impossible : {0}", ex.Message);
        }
    }

    /// <summary>Liste « ne plus indexer » de la base ouverte.</summary>
    public IReadOnlyList<string> GetExclusions()
    {
        if (!File.Exists(DatabasePath)) return [];
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetExclusions();
    }

    /// <summary>Applique les changements faits dans Paramètres › Exclusions.</summary>
    public void UpdateExclusions(IReadOnlyCollection<string> added, IReadOnlyCollection<string> removed)
    {
        if (added.Count == 0 && removed.Count == 0) return;
        using var db = new PhotoDatabase(DatabasePath);
        db.AddExclusions(added);
        db.RemoveExclusions(removed);
    }

    private bool CanCancel() => IsRunning;

    /// <summary>Arrête l'indexation. Ce qui est déjà traité reste dans la base.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cts?.Cancel();

    /// <summary>Pause (après la photo en cours) ou reprise de l'indexation.</summary>
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void TogglePause()
    {
        if (IsPaused)
        {
            _pause.Resume();
            IsPaused = false;
        }
        else
        {
            _pause.Pause();
            IsPaused = true;
        }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (FilterQuery.IsFilter(SearchText))
        {
            await FilterSearchAsync();
        }
        else if (NaturalLanguageSearch && SemanticSearchAvailable && !string.IsNullOrWhiteSpace(SearchText))
        {
            await NaturalLanguageSearchAsync(SearchText.Trim());
        }
        else
        {
            ShowKeywordResults();
        }
    }

    /// <summary>
    /// Recherche classique : toutes les photos qui contiennent tous les mots saisis (champ vide : toute la base).
    /// 2.11 : plus de limite à 2000 photos. Les identifiants de toutes les photos sont lus d'un coup (rapide), dans
    /// l'ordre choisi ; les fiches ne sont lues que pour les lignes affichées, par paquets de 200.
    /// </summary>
    private void ShowKeywordResults()
    {
        _lastSearch = null; // le curseur de précision ne concerne plus ces résultats
        _shownIds = null;
        LeaveSimilarMode();
        ShownSeries = null;
        OnPropertyChanged(nameof(PrecisionLabel));
        SearchWarning = string.Empty;
        SearchSummary = string.Empty;
        ResetResults();
        if (!File.Exists(DatabasePath))
        {
            return;
        }

        var scope = CurrentLocationScope;
        IReadOnlyList<long> ids;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            ids = db.SearchIds(SearchText, ResultsOrder, scope, ActiveAdvancedFilter);
        }
        Results.ReplaceAll(PhotoBatch.CreateItems(ids, DatabasePath));
        var total = ids.Count;
        var empty = string.IsNullOrWhiteSpace(SearchText);
        SearchSummary = total == 0
            ? (scope is not null ? L.T("Aucune photo dans les emplacements cochés.")
                : empty ? L.T("La base est vide : lancez une indexation.") : L.T("Aucune photo ne correspond."))
            : empty ? (scope is null ? L.F("{0} photo(s) dans la base.", total) : L.F("{0} photo(s) dans les emplacements cochés.", total))
            : L.F("{0} photo(s) trouvée(s).", total);
        if (ThumbnailsWanted)
        {
            LoadThumbnails();
        }
    }

    private void ResetResults()
    {
        _thumbnailsCts.Cancel();
        _thumbnailsCts = new CancellationTokenSource();
        Results.Clear();
    }

    private bool _searching;

    /// <summary>Avertissement visible sous le champ de recherche (ex. recherche par le sens inactive).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchWarning))]
    public partial string SearchWarning { get; private set; } = string.Empty;

    public bool HasSearchWarning => SearchWarning.Length > 0;

    /// <summary>
    /// Recherche en langage naturel : met d'abord à jour les embeddings manquants, puis classe
    /// les photos par ressemblance avec la description saisie (sens et mots-clés).
    /// </summary>
    private async Task NaturalLanguageSearchAsync(string query, IReadOnlySet<long>? restrict = null)
    {
        // Toute la recherche (embeddings compris) passe avant les tâches de fond, qui reprennent ensuite seules.
        using var priority = ModelGate.Shared.BeginInteractive();
        LeaveSimilarMode();
        ShownSeries = null;
        _shownIds = null;
        SearchSummary = string.Empty; // le nombre de résultats est sous le curseur de précision
        if (_searching || !File.Exists(DatabasePath))
        {
            return;
        }
        _searching = true;
        try
        {
            // Personnes nommées dans la phrase (« Marie à la plage ») : seules leurs photos sont gardées.
            HashSet<long>? onlyPhotos = restrict is null ? null : [.. restrict]; // 2.7 : photos d'une requête de filtres
            using (var db = new PhotoDatabase(DatabasePath))
            {
                var persons = Core.Faces.PersonQuery.Find(query, db.GetPersons());
                if (persons.Persons.Count > 0)
                {
                    foreach (var person in persons.Persons)
                    {
                        var ids = db.PhotoIdsOfPerson(person.Id);
                        if (onlyPhotos is null) onlyPhotos = [.. ids];
                        else onlyPhotos.IntersectWith(ids);
                    }
                    var names = string.Join(L.T(" et "), persons.Persons.Select(p => p.Name));
                    if (persons.OnlyNames)
                    {
                        _searching = false;
                        ShowPhotos([.. onlyPhotos!.OrderDescending()], names);
                        Status = L.F("{0} photo(s) où apparaît {1}.", onlyPhotos!.Count, names);
                        return;
                    }
                    query = persons.Remaining;
                }

                // 2.6 : critères techniques du panneau et de la phrase (« au 85 mm », « f/1.8 », « ISO 3200 »).
                var (inline, rest) = TechnicalFilter.Extract(query);
                var technical = (ActiveAdvancedFilter ?? TechnicalFilter.None).Merge(inline);
                if (!technical.IsEmpty)
                {
                    var ids = db.IdsMatching(technical);
                    if (onlyPhotos is null) onlyPhotos = [.. ids];
                    else onlyPhotos.IntersectWith(ids);
                    if (string.IsNullOrWhiteSpace(rest))
                    {
                        _searching = false;
                        ShowPhotos([.. onlyPhotos.OrderDescending()], technical.Describe());
                        Status = L.F("{0} photo(s) : {1}.", onlyPhotos.Count, technical.Describe());
                        return;
                    }
                    query = rest;
                }
            }

            var embedding = Settings.EffectiveEmbedding;
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(embedding.Timeout);
            var client = EmbeddingClient.Create(http, embedding);
            string? warning = null;
            if (!await PrepareSemanticSearchCoreAsync(string.Empty, CancellationToken.None))
            {
                warning = Status;
                client = null; // serveur ou modèle indisponible : mots-clés seulement
            }

            // Le modèle d'IA analyse d'abord la demande ; en cas d'échec, les règles de l'application prennent le relais.
            QueryPlan? plan = null;
            string? planNote = null;
            if (Settings.InterpretQueryWithAi)
            {
                Status = L.F("Le modèle {0} analyse la demande…", Settings.Vision.Model);
                (plan, planNote) = await InterpretQueryAsync(query);
            }

            Status = L.T("Recherche…");
            var path = DatabasePath;
            var (all, photos) = await Task.Run(async () =>
            {
                using var db = new PhotoDatabase(path);
                IReadOnlyList<SearchHit> found;
                try
                {
                    found = await SemanticSearch.SearchAllAsync(db, client, query, plan: plan);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
                {
                    found = await SemanticSearch.SearchAllAsync(db, null, query, plan: plan);
                }
                if (onlyPhotos is not null) found = [.. found.Where(h => onlyPhotos.Contains(h.PhotoId))];
                var records = found.Where(h => h.MaxPrecision is not null)
                    .Select(h => db.GetById(h.PhotoId)).OfType<PhotoRecord>().ToDictionary(r => r.Id);
                return (found, records);
            });
            _lastSearch = new LastSearch(query, all, photos);

            // Les options de l'IA travaillent sur les résultats de la précision choisie ; leur avis est gardé
            // pour que le curseur puisse ensuite filtrer sans rien recalculer.
            var items = Visible(SemanticSearch.Filter(InScope(all), SearchPrecisionValue, 50, null));
            string? rerankNote = null;
            if (Settings.RerankWithAi && items.Count > 1)
            {
                Status = L.F("Le modèle {0} affine le classement…", Settings.Vision.Model);
                (items, rerankNote) = await RerankAsync(query, items);
                _lastSearch.RememberVerdicts(items);
            }
            if (Settings.RerankVisually && items.Count > 0)
            {
                (items, rerankNote) = await RerankVisuallyAsync(query, plan, items);
                _lastSearch.RememberVerdicts(items);
            }

            SearchWarning = warning is null ? string.Empty
                : L.T("⚠ Recherche par le sens inactive : résultats par mots-clés seulement. Vérifiez le modèle dans Paramètres › Recherche (bouton « Tester »).");
            var count = ShowLastSearch();
            if (SearchPrecisionValue == SearchPrecision.AiVerified)
            {
                _searching = false;
                await VerifyAllWithAiAsync();
                return;
            }
            var summary = rerankNote ?? (count == 0
                ? L.T("Aucune photo à ce niveau de précision. Essayez une précision plus large avec le curseur.")
                : L.F("{0} photo(s), de la plus ressemblante à la moins ressemblante.", count));
            Status = warning ?? (planNote is null ? summary : $"{planNote} {summary}");
        }
        finally
        {
            _searching = false;
        }
    }

    /// <summary>Dernière recherche en langage naturel : tous les candidats et l'avis de l'IA, pour le curseur de précision.</summary>
    private sealed class LastSearch(string query, IReadOnlyList<SearchHit> all, IReadOnlyDictionary<long, PhotoRecord> photos)
    {
        public string Query { get; } = query;

        /// <summary>Photos de « Précise » validées par le modèle après relecture de toutes ; null tant qu'il ne les a pas relues.</summary>
        public HashSet<long>? AiConfirmed { get; set; }

        public IReadOnlyList<SearchHit> All { get; } = all;
        public IReadOnlyDictionary<long, PhotoRecord> Photos { get; } = photos;

        /// <summary>Étiquette (✓ IA, ✓ image, ✗ image) et rang donnés par l'IA ; vide si elle n'a rien relu.</summary>
        public Dictionary<long, (string Badge, int Rank)> Verdicts { get; } = [];
        public bool Reviewed { get; private set; }

        public void RememberVerdicts(IReadOnlyList<(PhotoRecord Photo, SearchHit Hit, string? Badge)> items)
        {
            Reviewed = true;
            Verdicts.Clear();
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Badge is { } badge) Verdicts[items[i].Photo.Id] = (badge, i);
            }
        }

        /// <summary>
        /// Photos validées pour « Validée par l'IA » : celles que le modèle a retenues en relisant toutes les photos de « Précise »,
        /// sans celles qu'il a écartées en regardant l'image. Null tant que la relecture n'a pas eu lieu.
        /// </summary>
        public IReadOnlySet<long>? Confirmed =>
            AiConfirmed?.Where(id => !(Verdicts.TryGetValue(id, out var v) && v.Badge.StartsWith('✗'))).ToHashSet();
    }

    private LastSearch? _lastSearch;

    /// <summary>Candidats de la dernière recherche situés dans les emplacements cochés.</summary>
    private IReadOnlyList<SearchHit> InScope(IReadOnlyList<SearchHit> all)
    {
        var scope = CurrentLocationScope;
        if (scope is null || _lastSearch is null) return all;
        return all.Where(h => _lastSearch.Photos.TryGetValue(h.PhotoId, out var p) && scope.Accepts(p.Path)).ToList();
    }

    private List<(PhotoRecord Photo, SearchHit Hit, string? Badge)> Visible(IReadOnlyList<SearchHit> hits) =>
        hits.Where(h => _lastSearch!.Photos.TryGetValue(h.PhotoId, out var p) && CurrentLocationScope?.Accepts(p.Path) != false)
            .Select(h => (_lastSearch!.Photos[h.PhotoId], h, (string?)null))
            .ToList();

    /// <summary>
    /// Affiche la dernière recherche à la précision choisie, sans rien recalculer : les photos validées par l'IA
    /// en tête, dans son ordre, puis les autres par pertinence, et celles écartées par l'image en fin de liste.
    /// </summary>
    private int ShowLastSearch()
    {
        if (_lastSearch is null) return 0;
        var hits = SemanticSearch.Filter(InScope(_lastSearch.All), SearchPrecisionValue, 50, _lastSearch.Confirmed);
        var items = Visible(hits)
            .Select((i, position) => (Item: i, Position: position,
                Verdict: _lastSearch.Verdicts.TryGetValue(i.Photo.Id, out var v) ? v : ((string Badge, int Rank)?)null))
            .OrderBy(x => x.Verdict is null ? 1 : x.Verdict.Value.Badge.StartsWith('✓') ? 0 : 2)
            .ThenBy(x => x.Verdict?.Badge.StartsWith('✓') == true ? x.Verdict.Value.Rank : x.Position)
            .ToList();
        ResetResults();
        foreach (var x in items)
        {
            Results.Add(new PhotoItemViewModel(x.Item.Photo) { Score = x.Verdict?.Badge ?? ScoreLabel(x.Item.Hit) });
        }
        if (ThumbnailsWanted) LoadThumbnails();
        ResultCount = items.Count;
        return items.Count;
    }

    /// <summary>Précision de la recherche en langage naturel : 0 Large, 1 Équilibrée, 2 Précise, 3 Très précise, 4 Validée par l'IA.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrecisionLabel))]
    public partial int SearchPrecisionLevel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrecisionLabel))]
    public partial int ResultCount { get; set; }

    private SearchPrecision SearchPrecisionValue => (SearchPrecision)Math.Clamp(SearchPrecisionLevel, 0, 4);

    public string PrecisionLabel =>
        L.F("Précision : {0}", PrecisionName(SearchPrecisionValue)) + (_lastSearch is null ? "" : L.F(" · {0} photo(s)", ResultCount));

    private static string PrecisionName(SearchPrecision p) => p switch
    {
        SearchPrecision.Large => "large",
        SearchPrecision.Precise => L.T("précise"),
        SearchPrecision.VeryPrecise => L.T("très précise"),
        SearchPrecision.AiVerified => L.T("validée par l'IA"),
        _ => L.T("équilibrée"),
    };

    partial void OnSearchPrecisionLevelChanged(int value)
    {
        if (Settings.SearchPrecision != SearchPrecisionValue) SaveSettings(Settings with { SearchPrecision = SearchPrecisionValue });
        if (_lastSearch is null || _searching) return;
        if (SearchPrecisionValue == SearchPrecision.AiVerified && _lastSearch.AiConfirmed is null)
        {
            _ = VerifyAllWithAiAsync();
            return;
        }
        var count = ShowLastSearch();
        Status = L.F("{0} photo(s) en précision {1}.", count, PrecisionName(SearchPrecisionValue));
    }

    private bool _verifying;

    /// <summary>
    /// « Validée par l'IA » : le modèle relit toutes les photos de « Précise », par lots de 25, et seules celles
    /// qu'il valide restent. L'avis est gardé : revenir à ce cran ne relance rien.
    /// </summary>
    private async Task VerifyAllWithAiAsync()
    {
        var search = _lastSearch;
        if (search is null || _verifying) return;
        _verifying = true;
        try
        {
            var candidates = SemanticSearch.Filter(InScope(search.All), SearchPrecision.Precise, 100)
                .Where(h => search.Photos.ContainsKey(h.PhotoId))
                .Select(h => (Id: h.PhotoId, Text: search.Photos[h.PhotoId].Description ?? search.Photos[h.PhotoId].FileName))
                .ToList();
            var vision = Settings.Vision;
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
            var client = VisionClientFactory.CreateInteractive(http, vision);
            var confirmed = new HashSet<long>();
            var batches = candidates.Chunk(AiReranker.MaxCandidates).ToList();
            for (var i = 0; i < batches.Count; i++)
            {
                Status = L.F("Le modèle {0} relit les {1} photo(s) de « précise » (lot {2}/{3})…", vision.Model, candidates.Count, i + 1, batches.Count);
                var batch = batches[i];
                confirmed.UnionWith(await Task.Run(() => AiReranker.RerankAsync(client, search.Query, batch)));
            }
            if (!ReferenceEquals(search, _lastSearch)) return; // une autre recherche a été lancée entre-temps
            search.AiConfirmed = confirmed;
            foreach (var id in confirmed.Where(id => !search.Verdicts.ContainsKey(id)))
            {
                search.Verdicts[id] = ("✓ IA", int.MaxValue / 2);
            }
            if (SearchPrecisionValue != SearchPrecision.AiVerified) return;
            var count = ShowLastSearch();
            Status = L.F("{0} photo(s) validée(s) par le modèle {1} sur les {2} de « précise ».", count, vision.Model, candidates.Count);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Status = L.F("Relecture par l'IA impossible ({0}). Liste « précise » affichée.", ex.Message);
            ShowLastSearch();
        }
        finally
        {
            _verifying = false;
        }
    }

    private readonly Dictionary<string, QueryPlan> _plans = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Demande au modèle d'IA de transformer la phrase en critères (sujet, critères, exclusions, cadrage).
    /// Renvoie null et une explication si le modèle ne répond pas ou pas lisiblement. Les plans sont gardés pendant la session.
    /// </summary>
    private async Task<(QueryPlan? Plan, string? Note)> InterpretQueryAsync(string query)
    {
        var vision = Settings.Vision;
        var key = vision.Model + "\n" + query.Trim();
        if (_plans.TryGetValue(key, out var cached))
        {
            return (cached, Describe(cached));
        }
        try
        {
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var client = VisionClientFactory.CreateInteractive(http, vision);
            var plan = await Task.Run(() => QueryInterpreter.InterpretAsync(client, query, cts.Token));
            if (plan is null)
            {
                return (null, L.T("Demande analysée par les règles (réponse du modèle illisible)."));
            }
            _plans[key] = plan;
            return (plan, Describe(plan));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException)
        {
            return (null, L.T("Demande analysée par les règles (modèle d'IA indisponible)."));
        }

        static string Describe(QueryPlan p) =>
            L.T("Compris : ") + (p.Subject is null ? "" : L.F("sujet « {0} »", p.Subject))
            + (p.Criteria.Count > 0 ? (p.Subject is null ? "" : ", ") + L.T("critères « ") + string.Join(L.T(" », « "), p.Criteria) + L.T(" »") : "")
            + (p.Framing is null ? "" : L.F(", cadrage « {0} »", p.Framing))
            + (p.Exclusions.Count > 0 ? L.T(", sans « ") + string.Join(L.T(" », « "), p.Exclusions) + L.T(" »") : "")
            + ".";
    }

    /// <summary>Le modèle d'IA relit les meilleurs résultats ; ceux qu'il retient passent en tête, dans son ordre.</summary>
    private async Task<(List<(PhotoRecord Photo, SearchHit Hit, string? Badge)> Items, string Note)> RerankAsync(
        string query, List<(PhotoRecord Photo, SearchHit Hit, string? Badge)> items)
    {
        var top = items.Take(AiReranker.MaxCandidates).ToList();
        try
        {
            var vision = Settings.Vision;
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
            var client = VisionClientFactory.CreateInteractive(http, vision);
            var candidates = top.Select(i => (i.Photo.Id, i.Photo.Description ?? i.Photo.FileName)).ToList();
            var relevant = await Task.Run(() => AiReranker.RerankAsync(client, query, candidates));
            var byId = items.ToDictionary(i => i.Photo.Id);
            var ordered = relevant.Select(id => byId[id] with { Badge = "✓ IA" }).ToList();
            ordered.AddRange(items.Where(i => !relevant.Contains(i.Photo.Id)));
            return (ordered, relevant.Count == 0
                ? L.F("Le modèle {0} n'a trouvé aucune photo qui corresponde vraiment ; voici les plus proches.", vision.Model)
                : L.F("{0} photo(s) retenue(s) par le modèle {1} (✓ IA), puis les autres résultats, par pertinence.", relevant.Count, vision.Model));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return (items, L.F("Classement non affiné ({0}). Résultats de la recherche en langage naturel seule.", ex.Message));
        }
    }

    /// <summary>
    /// Le modèle vision regarde les meilleures photos : celles qu'il valide passent en tête (✓ image),
    /// celles qu'il écarte en fin de liste (✗ image) ; les autres gardent leur place.
    /// </summary>
    private async Task<(List<(PhotoRecord Photo, SearchHit Hit, string? Badge)> Items, string Note)> RerankVisuallyAsync(
        string query, QueryPlan? plan, List<(PhotoRecord Photo, SearchHit Hit, string? Badge)> items)
    {
        var vision = Settings.Vision;
        var top = items.Take(VisualReranker.MaxCandidates).ToList();
        try
        {
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
            var client = VisionClientFactory.CreateInteractive(http, vision);
            var progress = new Progress<int>(n => Status = L.F("Le modèle {0} regarde les photos ({1}/{2})…", vision.Model, n, top.Count));
            Status = L.F("Le modèle {0} regarde les photos (0/{1})…", vision.Model, top.Count);
            var verdicts = await Task.Run(() => VisualReranker.CheckAsync(client, new MagickImagePreparer(vision.EffectiveImageMaxSide), query, plan,
                top.Select(i => (i.Photo.Id, i.Photo.Path)).ToList(), progress));
            var byId = verdicts.ToDictionary(v => v.Id, v => v.Match);
            var yes = items.Where(i => byId.GetValueOrDefault(i.Photo.Id) == true).Select(i => i with { Badge = "✓ image" }).ToList();
            var no = items.Where(i => byId.GetValueOrDefault(i.Photo.Id) == false).Select(i => i with { Badge = "✗ image" }).ToList();
            var rest = items.Where(i => byId.GetValueOrDefault(i.Photo.Id) is null).ToList();
            return ([.. yes, .. rest, .. no], yes.Count == 0
                ? L.F("Le modèle {0} n'a validé aucune des {1} premières photos en les regardant ; voici les plus proches.", vision.Model, top.Count)
                : L.F("{0} photo(s) validée(s) par le modèle {1} en regardant l'image (✓ image), ", yes.Count, vision.Model)
                  + L.F("{0} écartée(s) en fin de liste (✗ image).", no.Count));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (items, L.F("Vérification par l'image impossible ({0}). Résultats sans vérification.", ex.Message));
        }
    }

    /// <summary>Pertinence relative au meilleur résultat (100 %), donc toujours dans l'ordre de la liste.</summary>
    private static string ScoreLabel(SearchHit hit) => hit.Similarity is null && !hit.PhraseMatch
        ? L.F("mots-clés · {0} %", hit.Relevance)
        : $"{hit.Relevance} %";

    [RelayCommand]
    private async Task PrepareSemanticSearchAsync()
    {
        if (await PrepareSemanticSearchCoreAsync(string.Empty, CancellationToken.None) && Status.Length == 0)
        {
            Status = L.T("La recherche en langage naturel est à jour.");
        }
    }

    /// <summary>
    /// Calcule les embeddings des fiches nouvelles ou modifiées. Renvoie faux (avec un message dans
    /// <see cref="Status"/>) si le serveur ou le modèle d'embeddings ne répond pas.
    /// </summary>
    private async Task<bool> PrepareSemanticSearchCoreAsync(string statusPrefix, CancellationToken cancellationToken)
    {
        var embedding = Settings.EffectiveEmbedding;
        if (!embedding.Enabled || !File.Exists(DatabasePath))
        {
            return false;
        }

        var path = DatabasePath;
        try
        {
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(embedding.Timeout);
            var client = EmbeddingClient.Create(http, embedding)!;
            var progress = new Progress<(int Done, int Total)>(p =>
            {
                if (p.Total > 0) Status = L.F("{0}Préparation de la recherche en langage naturel : {1} / {2} fiche(s)…", statusPrefix, p.Done, p.Total);
            });
            var count = await Task.Run(async () =>
            {
                using var db = new PhotoDatabase(path);
                return await EmbeddingIndexer.UpdateAsync(db, client, progress, cancellationToken);
            }, cancellationToken);
            Status = count > 0 ? L.F("{0}Recherche en langage naturel prête ({1} fiche(s) mises à jour).", statusPrefix, count) : statusPrefix.TrimEnd();
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Status = L.F("{0}Recherche en langage naturel indisponible : le modèle « {1} » ", statusPrefix, embedding.Model)
                   + L.F("sur {0} ne répond pas ({1}). Vérifiez-le dans Paramètres › Recherche ", embedding.ServerName, ex.Message)
                   + L.T("(bouton « Tester »). Recherche par mots-clés seulement.");
            return false;
        }
    }

    /// <summary>
    /// 2.10.6 : les vignettes ne sont plus chargées pour toute la liste (100 000 images en mémoire), mais à la demande,
    /// quand une ligne s'affiche (<see cref="PhotoItemViewModel.OnDemand"/>). Ici, seules les lignes déjà à l'écran
    /// sont rechargées, par exemple à une taille plus grande.
    /// </summary>
    private void LoadThumbnails()
    {
        var token = _thumbnailsCts.Token;
        PhotoItemViewModel.OnDemand = () => ThumbnailsWanted ? (CurrentThumbnails, _thumbnailsCts.Token) : null;
        foreach (var item in Results.ToList())
        {
            if (item.HasThumbnail) _ = item.LoadThumbnailAsync(CurrentThumbnails, token, onlyWhenShown: true);
            else item.RequestThumbnail();
        }
    }
}
