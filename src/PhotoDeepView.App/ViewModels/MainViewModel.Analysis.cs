using PhotoDeepView.Core;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Platform;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Ce que l'utilisateur a choisi dans la fenêtre « Analyse par l'IA ».</summary>
/// <param name="Descriptions">Photos à décrire.</param>
/// <param name="Elements">Photos dont l'inventaire des éléments visibles est à faire.</param>
/// <param name="Servers">Serveurs (et modèles) à utiliser.</param>
/// <param name="OverwriteUserEdited">Remplacer aussi ce qui a été corrigé à la main.</param>
public sealed record AnalysisRequest(IReadOnlyList<long> Descriptions, IReadOnlyList<long> Elements,
    IReadOnlyList<VisionSettings> Servers, bool OverwriteUserEdited);

/// <summary>2.13 : description et contenu détaillé par l'IA, à la demande, avec le modèle choisi.</summary>
public partial class MainViewModel
{
    public async Task<IReadOnlyList<AnalysisState>> GetAnalysisStatesAsync(IReadOnlyList<long> ids)
    {
        var path = DatabasePath;
        return await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.GetAnalysisStates(ids);
        });
    }

    /// <summary>Modèles proposés tout de suite : ceux des Paramètres et les modèles intégrés installés.</summary>
    public IReadOnlyList<AnalysisModelChoice> GetAnalysisModels(IReadOnlyList<string>? listed = null) =>
        AnalysisModelChoice.Build(Settings, EmbeddedModelManager.Shared.Installed(EmbeddedModelKind.Vision).Select(m => m.Id), listed ?? []);

    /// <summary>Autres modèles du serveur principal ; liste vide s'il ne répond pas.</summary>
    public async Task<IReadOnlyList<string>> ListServerModelsAsync(CancellationToken token)
    {
        if (Settings.Vision.Provider == VisionProvider.Embedded) return [];
        try
        {
            using var http = HttpClients.Create(TimeSpan.FromSeconds(10));
            return await VisionServerProbe.ListModelsAsync(http, Settings.Vision, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return []; // les modèles des Paramètres restent proposés
        }
    }

    /// <summary>« Analyser le contenu de toute la base » : inventaires seulement, avec tous les serveurs réglés.</summary>
    public Task AnalyzeContentAsync(IReadOnlyList<long> ids, bool overwriteUserEdited) =>
        RunAnalysisAsync(new AnalysisRequest([], ids, Settings.BackgroundVisionServers, overwriteUserEdited));

    /// <summary>
    /// Descriptions puis inventaires, en tâche de fond, avec Pause (après la photo en cours) et Arrêter. Chaque photo est
    /// enregistrée dès qu'elle est faite, et la version remplacée est gardée. Ce qui est corrigé à la main n'est remplacé
    /// que sur demande.
    /// </summary>
    public async Task RunAnalysisAsync(AnalysisRequest request)
    {
        if (request.Descriptions.Count + request.Elements.Count == 0) return;
        if (IsRunning)
        {
            Status = L.T("Une tâche de fond est déjà en cours : attendez qu'elle se termine, ou arrêtez-la, avant d'en lancer une autre.");
            return;
        }
        var both = request.Descriptions.Count > 0 && request.Elements.Count > 0;
        var token = BeginTask(L.T("Analyse par l'IA"), request.Descriptions.Count + request.Elements.Count);
        try
        {
            // Un seul lot : « Revenir à la version précédente » remet ensemble ce qui a été refait ensemble.
            var batch = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
            using var servers = new VisionWorkerSet(request.Servers);
            var done = new List<string>();
            if (request.Descriptions.Count > 0)
            {
                StartPhase((both ? "1/2 · " : "") + L.T("Description par l'IA"), request.Descriptions.Count, servers);
                done.Add(await DescribePhaseAsync(request, servers, batch, token));
            }
            if (request.Elements.Count > 0)
            {
                StartPhase((both ? "2/2 · " : "") + L.T("Analyse détaillée du contenu"), request.Elements.Count, servers);
                done.Add(await ElementsPhaseAsync(request, servers, batch, token));
            }
            Status = string.Join(" ", done);
            await PrepareSemanticSearchCoreAsync(Status + " ", token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Analyse arrêtée. Les photos déjà traitées sont enregistrées ; relancez-la pour les autres.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            EndTask();
        }
    }

    private void StartPhase(string title, int count, VisionWorkerSet servers)
    {
        TaskTitle = L.F("{0} ({1})", title, string.Join(", ", servers.Servers.Select(s => s.Settings.Model).Distinct())) + servers.Summary;
        TaskTotal = count;
        TaskDone = 0;
        TaskDetail = string.Empty;
    }

    private async Task<string> DescribePhaseAsync(AnalysisRequest request, VisionWorkerSet servers, string batch, CancellationToken token)
    {
        var outcomes = await RunPhaseAsync<RedescribeOutcome>(request.Descriptions, servers, token,
            (db, server) =>
            {
                var describer = new PhotoRedescriber(db, server.Client, new MagickImagePreparer(server.Settings.EffectiveImageMaxSide),
                    server.Settings) { HistoryBatch = batch };
                return (id, ct) => describer.RedescribeAsync(id, request.OverwriteUserEdited, ct);
            },
            changed: o => o == RedescribeOutcome.Described,
            failed: o => o is not (RedescribeOutcome.Described or RedescribeOutcome.SkippedUserEdited),
            refresh: id => RefreshItem(id, SelectedItem?.PhotoId));
        var done = outcomes.Count(o => o == RedescribeOutcome.Described);
        var skipped = outcomes.Count(o => o == RedescribeOutcome.SkippedUserEdited);
        var failed = request.Descriptions.Count - done - skipped;
        return L.F("{0} photo(s) décrite(s)", done)
            + (skipped > 0 ? L.F(", {0} fiche(s) modifiée(s) à la main laissée(s) telle(s) quelle(s)", skipped) : "")
            + (failed > 0 ? L.F(", {0} impossible(s) (fichier introuvable, format non pris en charge ou erreur du modèle)", failed) : "")
            + ".";
    }

    private async Task<string> ElementsPhaseAsync(AnalysisRequest request, VisionWorkerSet servers, string batch, CancellationToken token)
    {
        var path = DatabasePath;
        var model = request.Servers[0].Model;
        var outcomes = await RunPhaseAsync<AnalysisOutcome>(request.Elements, servers, token,
            (db, server) =>
            {
                var analyzer = new ContentAnalyzer(db, server.Client, new MagickImagePreparer(server.Settings.EffectiveImageMaxSide),
                    server.Settings) { HistoryBatch = batch };
                return (id, ct) => analyzer.AnalyzeAsync(id, request.OverwriteUserEdited, ct);
            },
            changed: o => o == AnalysisOutcome.Analyzed,
            failed: o => o is not (AnalysisOutcome.Analyzed or AnalysisOutcome.SkippedUserEdited),
            refresh: id =>
            {
                if (SelectedItem?.PhotoId == id) _ = Detail.LoadAsync(id);
            },
            // Au bout des essais : photo marquée « échec d'analyse » (raison dans la fiche), puis la suivante.
            onGiveUp: (id, ex) =>
            {
                using var db = new PhotoDatabase(path);
                db.SetElementsError(id, BatchRunner.Describe(ex), model);
            });
        var done = outcomes.Count(o => o == AnalysisOutcome.Analyzed);
        var skipped = outcomes.Count(o => o == AnalysisOutcome.SkippedUserEdited);
        var failed = request.Elements.Count - done - skipped;
        return L.F("Contenu analysé en détail pour {0} photo(s)", done)
            + (skipped > 0 ? L.F(", {0} inventaire(s) corrigé(s) à la main laissé(s) tel(s) quel(s)", skipped) : "")
            + (failed > 0 ? L.F(", {0} impossible(s) (fichier introuvable, format non pris en charge, réponse illisible ou erreur du modèle)", failed) : "")
            + ".";
    }

    /// <summary>Un travailleur par serveur d'IA, chacun avec sa connexion à la base.</summary>
    private async Task<IReadOnlyCollection<TOutcome>> RunPhaseAsync<TOutcome>(IReadOnlyList<long> ids, VisionWorkerSet servers, CancellationToken token,
        Func<PhotoDatabase, (VisionSettings Settings, IVisionClient Client), Func<long, CancellationToken, Task<TOutcome>>> create,
        Func<TOutcome, bool> changed, Func<TOutcome, bool> failed, Action<long> refresh, Action<long, Exception>? onGiveUp = null)
    {
        var databases = new List<PhotoDatabase>();
        try
        {
            IReadOnlyDictionary<long, string> names;
            using (var db = new PhotoDatabase(DatabasePath)) names = db.GetFileNames(ids);
            var workers = servers.Servers.Select(server =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                var work = create(db, server);
                return (Func<long, CancellationToken, Task<TOutcome>>)(async (id, ct) =>
                {
                    var outcome = await work(id, ct);
                    if (changed(outcome)) Avalonia.Threading.Dispatcher.UIThread.Post(() => refresh(id));
                    return outcome;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers, _pause,
                new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token, onGiveUp: onGiveUp, isFailure: failed));
            return result.Outcomes.Values.ToList();
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
        }
    }

    /// <summary>Remet la version d'avant la dernière analyse des photos choisies.</summary>
    public void RestorePreviousVersions(IReadOnlyList<long> ids)
    {
        RestoreResult result;
        using (var db = new PhotoDatabase(DatabasePath)) result = db.RestorePreviousVersions(ids);
        if (result.Descriptions + result.Elements == 0)
        {
            Status = L.T("Aucune version précédente gardée pour cette sélection.");
            return;
        }
        if (ids.Count > 200)
        {
            RefreshAfterExternalChange();
        }
        else
        {
            var selected = SelectedItem?.PhotoId;
            foreach (var id in ids) RefreshItem(id, selected);
        }
        ProposalsChanged?.Invoke(this, EventArgs.Empty);
        Status = L.F("Version précédente remise : {0} description(s), {1} contenu(s) détaillé(s).", result.Descriptions, result.Elements)
            + (result.Unchanged > 0 ? " " + L.F("{0} photo(s) sans version précédente.", result.Unchanged) : string.Empty);
    }
}
