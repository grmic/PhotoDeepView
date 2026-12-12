using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private CancellationTokenSource? _cts;
    private CancellationTokenSource _thumbnailsCts = new();

    public static string DataFolder => SettingsStore.DefaultDataFolder;
    public static string DefaultDatabasePath { get; } = Path.Combine(DataFolder, "photodeepview.db");

    /// <summary>Base d'indexation ouverte.</summary>
    public string DatabasePath => string.IsNullOrWhiteSpace(Settings.DatabasePath) ? DefaultDatabasePath : Settings.DatabasePath;

    public string WindowTitle => $"PhotoDeepView — {Path.GetFileName(DatabasePath)}";

    public SettingsStore SettingsStore { get; } = new(Path.Combine(DataFolder, "settings.json"));
    public ThumbnailCache Thumbnails { get; } = new(Path.Combine(DataFolder, "thumbnails"));

    public MainViewModel()
    {
        Settings = SettingsStore.Load();
        if (!string.IsNullOrWhiteSpace(Settings.DatabasePath) && !File.Exists(Settings.DatabasePath))
        {
            // Base déplacée ou disque débranché : on revient à la base par défaut sans perdre la liste des récentes.
            Status = $"Base introuvable : {Settings.DatabasePath}. Base par défaut utilisée.";
            Settings = Settings with { DatabasePath = string.Empty };
        }
        PhotoFolder = Settings.PhotoFolder;
        DescribeWithAi = Settings.DescribeWithAi;
        Detail = new PhotoDetailViewModel(() => DatabasePath);
        Chat = new ChatViewModel(() => DatabasePath, () => Settings.Vision, SelectPhotoAsync, () => Detail.ReloadAnnotations());
        Search(); // affiche les photos déjà indexées
    }

    public PhotoDetailViewModel Detail { get; }
    public ChatViewModel Chat { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModelSummary), nameof(ShowThumbnails), nameof(ThumbnailSize), nameof(DatabasePath), nameof(WindowTitle))]
    public partial AppSettings Settings { get; private set; }

    public bool ShowThumbnails => Settings.ShowThumbnails;
    public double ThumbnailSize => Settings.ThumbnailSize;

    public string ModelSummary =>
        $"Modèle : {Settings.Vision.Model} ({Settings.Vision.Provider}, {Settings.Vision.Endpoint.Authority}), descriptions en « {Settings.Vision.Language} »";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string PhotoFolder { get; set; }

    [ObservableProperty]
    public partial bool DescribeWithAi { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Prêt.";


    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public ObservableCollection<PhotoItemViewModel> Results { get; } = [];

    [ObservableProperty]
    public partial PhotoItemViewModel? SelectedItem { get; set; }

    async partial void OnSelectedItemChanged(PhotoItemViewModel? value)
    {
        Chat.SetPhoto(value?.Photo);
        await Detail.LoadAsync(value?.Photo.Id);
    }

    partial void OnPhotoFolderChanged(string value) => SaveSettings(Settings with { PhotoFolder = value });
    partial void OnDescribeWithAiChanged(bool value) => SaveSettings(Settings with { DescribeWithAi = value });

    /// <summary>Applique et enregistre de nouveaux réglages (fenêtre « Paramètres »).</summary>
    public void ApplySettings(AppSettings settings)
    {
        var thumbnailsChanged = settings.ShowThumbnails != Settings.ShowThumbnails;
        SaveSettings(settings);
        if (thumbnailsChanged && settings.ShowThumbnails)
        {
            LoadThumbnails();
        }
        Status = "Paramètres enregistrés.";
    }

    /// <summary>
    /// Ouvre (ou crée, si le fichier n'existe pas encore) une base d'indexation et la retient dans les bases récentes.
    /// Renvoie un message d'erreur, ou null si tout s'est bien passé.
    /// </summary>
    public string? OpenDatabase(string path, bool create)
    {
        if (IsRunning)
        {
            return "Arrêtez l'indexation avant de changer de base.";
        }
        if (create && File.Exists(path))
        {
            return "Ce fichier existe déjà. Pour l'utiliser, passez par « Ouvrir une base ».";
        }
        if (!create && !PhotoDatabase.IsPhotoDeepViewDatabase(path))
        {
            return File.Exists(path) ? "Ce fichier n'est pas une base PhotoDeepView." : "Fichier introuvable.";
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            using (new PhotoDatabase(path)) { } // crée le schéma, ou met à jour une base plus ancienne
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return $"Impossible d'ouvrir la base : {ex.Message}";
        }

        SaveSettings(Settings.WithDatabase(path));
        SelectedItem = null;
        SearchText = string.Empty;
        Search();
        Status = create ? $"Nouvelle base créée : {path}" : $"Base ouverte : {path} ({Results.Count} photo(s) affichée(s))";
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
            Status = $"Impossible d'enregistrer les paramètres : {ex.Message}";
        }
    }

    /// <summary>Sélectionne une photo par son identifiant (utilisé par le chat quand un nom de fichier est cité).</summary>
    private Task SelectPhotoAsync(long id)
    {
        var item = Results.FirstOrDefault(p => p.Photo.Id == id);
        if (item is null)
        {
            using var db = new PhotoDatabase(DatabasePath);
            var photo = db.GetById(id);
            if (photo is null) return Task.CompletedTask;
            item = new PhotoItemViewModel(photo);
            Results.Insert(0, item);
            if (ShowThumbnails) _ = item.LoadThumbnailAsync(Thumbnails, _thumbnailsCts.Token);
        }
        SelectedItem = item;
        return Task.CompletedTask;
    }

    private bool CanStart() => !IsRunning && Directory.Exists(PhotoFolder);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        IsRunning = true;
        _cts = new CancellationTokenSource();
        var errors = 0;
        try
        {
            Directory.CreateDirectory(DataFolder);
            var settings = Settings.Vision;
            using var http = new HttpClient { Timeout = settings.Timeout };
            var lightroom = await LoadLightroomAsync();

            using var db = new PhotoDatabase(DatabasePath);
            var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(),
                new MagickImagePreparer(), DescribeWithAi ? VisionClientFactory.Create(http, settings) : null,
                settings, lightroom, new ColorAnalyzer());

            var progress = new Progress<IndexingProgress>(p =>
            {
                if (p.Error is not null) errors++;
                Status = $"{p.Processed} photo(s) traitée(s), {errors} erreur(s) — {Path.GetFileName(p.CurrentPath)}";
            });
            var folder = PhotoFolder;
            await Task.Run(() => pipeline.RunAsync(folder, progress, _cts.Token));
            Status = $"Terminé. {errors} erreur(s). Base : {DatabasePath}";
        }
        catch (OperationCanceledException)
        {
            Status = "Arrêté. Relancez pour reprendre là où le traitement s'est arrêté.";
        }
        catch (Exception ex)
        {
            Status = $"Erreur : {ex.Message}";
        }
        finally
        {
            IsRunning = false;
            _cts.Dispose();
            _cts = null;
            Search();
        }
    }

    private async Task<LightroomIndex?> LoadLightroomAsync()
    {
        var folder = Settings.LightroomFolder;
        if (!Directory.Exists(folder))
        {
            return null;
        }

        Status = "Lecture des catalogues Lightroom…";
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

    private bool CanCancel() => IsRunning;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void Search()
    {
        _thumbnailsCts.Cancel();
        _thumbnailsCts = new CancellationTokenSource();
        Results.Clear();
        if (!File.Exists(DatabasePath))
        {
            return;
        }

        using (var db = new PhotoDatabase(DatabasePath))
        {
            foreach (var photo in db.Search(SearchText))
            {
                Results.Add(new PhotoItemViewModel(photo));
            }
        }
        if (ShowThumbnails)
        {
            LoadThumbnails();
        }
    }

    private void LoadThumbnails()
    {
        var token = _thumbnailsCts.Token;
        foreach (var item in Results.ToList())
        {
            _ = item.LoadThumbnailAsync(Thumbnails, token);
        }
    }
}
