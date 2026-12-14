using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Sales;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Translation;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Tirages et ventes ; traductions des descriptions (v1.9).</summary>
public partial class MainViewModel
{
    public IReadOnlyList<PrintRecord> GetPrintRecords(long? photoId = null)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetPrintRecords(photoId);
    }

    public long SavePrintRecord(PrintRecord record)
    {
        using var db = new PhotoDatabase(DatabasePath);
        var id = db.SavePrintRecord(record);
        RefreshDetailIf(record.PhotoId);
        return id;
    }

    public void DeletePrintRecord(PrintRecord record)
    {
        using (var db = new PhotoDatabase(DatabasePath)) db.DeletePrintRecord(record.Id);
        RefreshDetailIf(record.PhotoId);
    }

    public IReadOnlyList<string> GetPrintFieldValues(string column)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetPrintFieldValues(column);
    }

    private void RefreshDetailIf(long photoId)
    {
        if (SelectedItem?.Photo.Id == photoId) Detail.ReloadPrints();
    }

    /// <summary>Traduit la description d'une photo (sans l'enregistrer : la fiche la propose, l'utilisateur valide).</summary>
    public async Task<(string Text, string SourceHash)> TranslateDescriptionAsync(long photoId, string language, CancellationToken cancellationToken)
    {
        string description;
        using (var db = new PhotoDatabase(DatabasePath)) description = db.GetById(photoId)?.Description ?? string.Empty;
        var vision = Settings.Vision;
        using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
        var client = VisionClientFactory.CreateInteractive(http, vision);
        var text = await Task.Run(() => DescriptionTranslator.TranslateAsync(client, description, language, cancellationToken), cancellationToken);
        return (text, DescriptionTranslator.Hash(description));
    }

    public IReadOnlyList<long> PhotosToTranslate(string language, IEnumerable<long>? among, bool includeEdited)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.PhotosToTranslate(language, among, includeEdited);
    }

    /// <summary>
    /// Traduit les descriptions de ces photos en tâche de fond (Pause, Arrêter), sur tous les serveurs d'IA réglés.
    /// Les traductions sont enregistrées au fur et à mesure ; la description d'origine ne change jamais.
    /// </summary>
    public async Task TranslateDescriptionsAsync(IReadOnlyList<long> ids, string language)
    {
        if (ids.Count == 0 || IsRunning) return;
        var languageName = SettingsViewModel.TextLanguages.FirstOrDefault(l => l.Code == language)?.Name ?? language;
        var token = BeginTask(L.F("Traduction des descriptions ({0})", languageName), ids.Count);
        var databases = new List<PhotoDatabase>();
        try
        {
            using var servers = new VisionWorkerSet(Settings.BackgroundVisionServers);
            TaskTitle += servers.Summary;
            IReadOnlyDictionary<long, string> names;
            using (var db = new PhotoDatabase(DatabasePath)) names = db.GetFileNames(ids);
            var workers = servers.Servers.Select(server =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                return (Func<long, CancellationToken, Task<bool>>)(async (id, ct) =>
                {
                    if (db.GetById(id)?.Description is not { Length: > 0 } description) return false;
                    var text = await DescriptionTranslator.TranslateAsync(server.Client, description, language, ct);
                    db.SaveTranslation(id, language, text, DescriptionTranslator.Hash(description), server.Settings.Model, userEdited: false);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (SelectedItem?.Photo.Id == id) Detail.ReloadTranslation();
                    });
                    return true;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers, _pause,
                new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token, isFailure: ok => !ok));
            var done = result.Outcomes.Values.Count(ok => ok);
            Status = L.F("{0} description(s) traduite(s) en {1}.", done, languageName)
                + (ids.Count - done > 0 ? " " + L.F("{0} impossible(s) (réponse vide ou erreur du modèle).", ids.Count - done) : string.Empty);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Traduction arrêtée. Les traductions déjà faites sont enregistrées ; relancez-la pour continuer.");
        }
        catch (Exception ex)
        {
            Status = L.F("Erreur : {0}", ex.Message);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
        }
    }
}
