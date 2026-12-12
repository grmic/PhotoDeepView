using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private CancellationTokenSource? _cts;

    public static string DatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoDeepView", "photodeepview.db");

    public IReadOnlyList<VisionProvider> Providers { get; } = Enum.GetValues<VisionProvider>();

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string PhotoFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LightroomFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial VisionProvider Provider { get; set; } = VisionProvider.Ollama;

    [ObservableProperty]
    public partial string Endpoint { get; set; } = "http://localhost:11434";

    [ObservableProperty]
    public partial string Model { get; set; } = "qwen2.5vl:7b";

    [ObservableProperty]
    public partial string Language { get; set; } = "fr";

    [ObservableProperty]
    public partial bool DescribeWithAi { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(CancelCommand))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "Prêt.";

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    public ObservableCollection<PhotoRecord> Results { get; } = [];

    partial void OnProviderChanged(VisionProvider value) =>
        Endpoint = value == VisionProvider.Ollama ? "http://localhost:11434" : "http://localhost:1234";

    private bool CanStart() => !IsRunning && Directory.Exists(PhotoFolder);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        IsRunning = true;
        _cts = new CancellationTokenSource();
        var errors = 0;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
            var settings = new VisionSettings
            {
                Provider = Provider,
                Endpoint = new Uri(Endpoint),
                Model = Model,
                Language = string.IsNullOrWhiteSpace(Language) ? "fr" : Language,
            };
            using var http = new HttpClient { Timeout = settings.Timeout };
            var lightroom = await LoadLightroomAsync();

            using var db = new PhotoDatabase(DatabasePath);
            var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(),
                new PassthroughImagePreparer(), DescribeWithAi ? VisionClientFactory.Create(http, settings) : null,
                settings, lightroom);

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
        if (!Directory.Exists(LightroomFolder))
        {
            return null;
        }

        Status = "Lecture des catalogues Lightroom…";
        var folder = LightroomFolder;
        return await Task.Run(() =>
        {
            var index = new LightroomIndex(new PathNormalizer());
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
        Results.Clear();
        if (!File.Exists(DatabasePath))
        {
            return;
        }

        using var db = new PhotoDatabase(DatabasePath);
        foreach (var photo in db.Search(SearchText))
        {
            Results.Add(photo);
        }
    }
}
