using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Comparison;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// 2.8 : comparer les descriptions quand on change de modèle. Le modèle actuel rédige une <b>proposition</b> pour des
/// photos déjà décrites ; rien n'est remplacé tant que l'utilisateur n'a pas choisi, photo par photo ou par lot.
/// Les fiches corrigées à la main ne sont jamais remplacées par lot.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Levé quand des propositions sont ajoutées, acceptées ou rejetées (la fenêtre de comparaison se met à jour).</summary>
    public event EventHandler? ProposalsChanged;

    /// <summary>Modèle de description actuel (premier serveur).</summary>
    public string CurrentDescriptionModel => Settings.Vision.Model ?? string.Empty;

    public IReadOnlyList<(string Model, int Count)> GetDescriptionModels()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetDescriptionModels();
    }

    public IReadOnlyList<long> GetDescribedPhotoIds(string? model, string? exceptModel, bool includeUserEdited)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetDescribedPhotoIds(model, exceptModel, includeUserEdited);
    }

    /// <summary>Parmi ces photos, celles qui ont déjà une description (seules celles-là se comparent).</summary>
    public IReadOnlyList<long> KeepDescribed(IEnumerable<long> ids, bool includeUserEdited)
    {
        using var db = new PhotoDatabase(DatabasePath);
        var described = db.GetDescribedPhotoIds(null, null, includeUserEdited).ToHashSet();
        return ids.Where(described.Contains).Distinct().ToList();
    }

    public IReadOnlyList<DescriptionProposal> GetProposals()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetProposals();
    }

    public (string Batch, int Count)? GetLastAcceptedBatch()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetLastAcceptedBatch();
    }

    /// <summary>Le modèle actuel rédige une proposition pour chaque photo ; les descriptions en place ne changent pas.</summary>
    public async Task ProposeDescriptionsAsync(IReadOnlyList<long> ids)
    {
        if (ids.Count == 0 || IsRunning) return;
        if (string.IsNullOrWhiteSpace(Settings.Vision.Model))
        {
            Status = L.T("Choisissez d'abord un modèle d'IA dans les Paramètres.");
            return;
        }
        var token = BeginTask(L.F("Nouvelles descriptions à comparer ({0})", CurrentDescriptionModel), ids.Count);
        var databases = new List<PhotoDatabase>();
        try
        {
            using var servers = new VisionWorkerSet(Settings.BackgroundVisionServers);
            TaskTitle += servers.Summary;
            using var names = new PhotoDatabase(DatabasePath);
            var fileNames = ids.ToDictionary(id => id, id => Path.GetFileName(names.GetById(id)?.Path ?? string.Empty));
            var workers = servers.Servers.Select(server =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                var proposer = new DescriptionProposer(db, server.Client,
                    new MagickImagePreparer(server.Settings.EffectiveImageMaxSide), server.Settings);
                return (Func<long, CancellationToken, Task<ProposalOutcome>>)(async (id, ct) =>
                {
                    var outcome = await proposer.ProposeAsync(id, ct);
                    if (outcome == ProposalOutcome.Proposed)
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => ProposalsChanged?.Invoke(this, EventArgs.Empty));
                    }
                    return outcome;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids.ToList(), workers,
                _pause, new Progress<BatchProgress>(p => ShowBatchProgress(p, fileNames)), token,
                isFailure: o => o is not (ProposalOutcome.Proposed or ProposalOutcome.Identical)));
            var proposed = result.Outcomes.Values.Count(o => o == ProposalOutcome.Proposed);
            var identical = result.Outcomes.Values.Count(o => o == ProposalOutcome.Identical);
            var failed = ids.Count - proposed - identical;
            Status = L.F("{0} nouvelle(s) description(s) à comparer, {1} identique(s)", proposed, identical)
                + (failed > 0 ? " " + L.F("({0} photo(s) non traitée(s) : fichier absent ou format non pris en charge).", failed) : ".")
                + " " + L.T("Rien n'a été remplacé : choisissez dans Fichier › Comparer les descriptions entre modèles.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Arrêté. Les propositions déjà rédigées restent à comparer.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
            ProposalsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Prend les nouvelles descriptions. Renvoie le message à afficher.</summary>
    public string AcceptProposals(IReadOnlyList<long> ids, bool allowUserEdited)
    {
        ProposalAcceptResult result;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            result = db.AcceptProposals(ids, allowUserEdited);
        }
        var message = L.F("{0} description(s) remplacée(s) ; les anciennes sont gardées (Revenir en arrière).", result.Accepted);
        if (result.SkippedUserEdited > 0)
        {
            message += " " + L.F("{0} fiche(s) corrigée(s) à la main laissée(s) telle(s) quelle(s) : acceptez-les une par une.", result.SkippedUserEdited);
        }
        if (result.Outdated > 0)
        {
            message += " " + L.F("{0} proposition(s) dépassée(s) : la description a changé depuis, elle n'a pas été remplacée.", result.Outdated);
        }
        // Les fiches changées sont préparées de nouveau pour la recherche en langage naturel à la prochaine recherche.
        AfterDescriptionsChanged();
        Status = message;
        return message;
    }

    /// <summary>Garde les descriptions en place et oublie les propositions.</summary>
    public string RejectProposals(IReadOnlyList<long> ids)
    {
        using (var db = new PhotoDatabase(DatabasePath))
        {
            db.RejectProposals(ids);
        }
        ProposalsChanged?.Invoke(this, EventArgs.Empty);
        return L.F("{0} ancienne(s) description(s) gardée(s).", ids.Count);
    }

    /// <summary>Remet les descriptions d'avant le dernier lot accepté.</summary>
    public string RevertLastAcceptance()
    {
        int restored;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            if (db.GetLastAcceptedBatch() is not { } last) return L.T("Aucune acceptation à annuler.");
            restored = db.RevertBatch(last.Batch);
        }
        AfterDescriptionsChanged();
        Status = L.F("{0} ancienne(s) description(s) remise(s) en place.", restored);
        return Status;
    }

    /// <summary>Après un changement de modèle, indique combien de photos ont été décrites par un autre modèle.</summary>
    public void SuggestComparisonAfterModelChange(string previousModel)
    {
        var current = CurrentDescriptionModel;
        if (current.Length == 0 || string.Equals(previousModel, current, StringComparison.Ordinal)) return;
        var count = GetDescribedPhotoIds(null, current, includeUserEdited: true).Count;
        if (count == 0) return;
        Status = L.F("Nouveau modèle : {0}. {1} photo(s) ont été décrites par un autre modèle. Pour voir ce que le nouveau modèle ferait, sans rien remplacer : Fichier › Comparer les descriptions entre modèles.", current, count);
    }

    private void AfterDescriptionsChanged()
    {
        RefreshAfterExternalChange();
        ProposalsChanged?.Invoke(this, EventArgs.Empty);
    }
}
