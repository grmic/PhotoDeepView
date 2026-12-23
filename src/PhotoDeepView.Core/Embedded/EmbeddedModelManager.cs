using System.Collections.Concurrent;
using PhotoDeepView.Core.Diagnostics;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.Core.Embedded;

public enum EmbeddedModelStatus
{
    NotInstalled,
    Downloading,
    Verifying,
    Installed,
}

/// <summary>État d'un modèle, pour l'interface.</summary>
/// <param name="Error">Dernier échec du téléchargement (vide sinon).</param>
/// <param name="HasPartial">Un téléchargement interrompu peut reprendre.</param>
public sealed record EmbeddedModelState(EmbeddedModel Model, EmbeddedModelStatus Status, DownloadProgress? Progress, string Error, bool HasPartial);

/// <summary>
/// Modèles intégrés installés sur cet ordinateur. Les téléchargements appartiennent à l'application et non à la fenêtre qui les a
/// lancés : ils continuent quand elle se ferme. Rien n'est jamais téléchargé sans une demande de l'utilisateur.
/// </summary>
public sealed class EmbeddedModelManager
{
    private readonly Func<ModelDownloader> _downloader;
    private readonly ConcurrentDictionary<string, Running> _running = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _errors = new(StringComparer.Ordinal);
    private string _folder;

    public EmbeddedModelManager(string folder, Func<ModelDownloader>? downloader = null)
    {
        _folder = folder;
        // Pas de délai global (plusieurs gigaoctets) : c'est l'absence de données qui interrompt la connexion.
        _downloader = downloader ?? (() => new ModelDownloader(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }));
    }

    public static EmbeddedModelManager Shared { get; } = new(DefaultFolder);

    public static string DefaultFolder => Path.Combine(SettingsStore.DefaultDataFolder, "modeles");

    /// <summary>Changement d'état d'un modèle (appelé hors du fil de l'interface).</summary>
    public event Action<EmbeddedModelState>? Changed;

    /// <summary>Dossier des modèles, un sous-dossier par modèle.</summary>
    public string Folder
    {
        get => _folder;
        set => _folder = string.IsNullOrWhiteSpace(value) ? DefaultFolder : value;
    }

    public string FolderOf(EmbeddedModel model) => Path.Combine(_folder, model.Id);

    public string PathOf(EmbeddedModel model, EmbeddedModelFile file) => Path.Combine(FolderOf(model), file.Name);

    public bool IsInstalled(EmbeddedModel model) => model.Files.All(f => ModelDownloader.IsComplete(FolderOf(model), f));

    public IReadOnlyList<EmbeddedModel> Installed(EmbeddedModelKind kind) =>
        EmbeddedModelCatalog.All.Where(m => m.Kind == kind && IsInstalled(m)).ToList();

    public bool IsDownloading => !_running.IsEmpty;

    public EmbeddedModelState StateOf(EmbeddedModel model)
    {
        if (_running.TryGetValue(model.Id, out var running))
        {
            var progress = running.Progress;
            return new EmbeddedModelState(model, progress?.Verifying == true ? EmbeddedModelStatus.Verifying : EmbeddedModelStatus.Downloading,
                progress, string.Empty, true);
        }
        var installed = IsInstalled(model);
        var folder = FolderOf(model);
        return new EmbeddedModelState(model, installed ? EmbeddedModelStatus.Installed : EmbeddedModelStatus.NotInstalled, null,
            _errors.GetValueOrDefault(model.Id, string.Empty),
            !installed && model.Files.Any(f => File.Exists(ModelDownloader.PartialPath(folder, f)) || ModelDownloader.IsComplete(folder, f)));
    }

    /// <summary>Télécharge le modèle (ou reprend un téléchargement interrompu). Renvoie vrai s'il est installé à la fin.</summary>
    public async Task<bool> InstallAsync(EmbeddedModel model)
    {
        var running = new Running();
        if (!_running.TryAdd(model.Id, running)) return false; // déjà en cours
        _errors.TryRemove(model.Id, out _);
        Notify(model);
        try
        {
            var progress = new Relay(p =>
            {
                running.Progress = p;
                Notify(model);
            });
            await Task.Run(() => _downloader().DownloadAsync(model, FolderOf(model), progress, running.Cancellation.Token)).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (running.Cancellation.IsCancellationRequested)
        {
            // Arrêt demandé : la partie reçue est gardée pour reprendre.
        }
        catch (Exception ex) when (ex is ModelDownloadException or IOException or UnauthorizedAccessException or HttpRequestException)
        {
            _errors[model.Id] = ErrorLog.Report(L.T("Téléchargement du modèle"), ex, model.Name);
        }
        finally
        {
            _running.TryRemove(model.Id, out _);
            running.Cancellation.Dispose();
        }
        Notify(model);
        return IsInstalled(model);
    }

    /// <summary>Arrête le téléchargement ; ce qui est reçu est gardé.</summary>
    public void Cancel(EmbeddedModel model)
    {
        if (!_running.TryGetValue(model.Id, out var running)) return;
        try
        {
            running.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Terminé entre-temps.
        }
    }

    public void CancelAll()
    {
        foreach (var model in EmbeddedModelCatalog.All) Cancel(model);
    }

    /// <summary>
    /// Efface les fichiers du modèle, y compris un téléchargement inachevé. Seuls les fichiers que PhotoDeepView a créés sont
    /// effacés : le dossier n'est retiré que s'il est vide ensuite.
    /// </summary>
    public void Delete(EmbeddedModel model)
    {
        if (_running.ContainsKey(model.Id)) return;
        var folder = FolderOf(model);
        foreach (var file in model.Files)
        {
            File.Delete(Path.Combine(folder, file.Name));
            File.Delete(ModelDownloader.PartialPath(folder, file));
        }
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        _errors.TryRemove(model.Id, out _);
        Notify(model);
    }

    private void Notify(EmbeddedModel model) => Changed?.Invoke(StateOf(model));

    private sealed class Running
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public DownloadProgress? Progress { get; set; }
    }

    /// <summary>Contrairement à <see cref="Progress{T}"/>, garde l'ordre des étapes.</summary>
    private sealed class Relay(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }
}
