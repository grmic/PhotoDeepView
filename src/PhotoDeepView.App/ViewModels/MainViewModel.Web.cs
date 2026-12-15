using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;
using PhotoDeepView.Core.Web;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// Indexation des sites web (2.0) : lecture du site (robots.txt respecté), téléchargement des images dans le cache,
/// indexation comme des photos (description par l'IA…), puis recherche de l'original de chaque image dans la bibliothèque.
/// </summary>
public partial class MainViewModel
{
    public IReadOnlyList<WebSite> GetWebSites()
    {
        if (!File.Exists(DatabasePath)) return [];
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetWebSites();
    }

    /// <summary>Photos de la bibliothèque sans signature visuelle : leur original ne peut pas être retrouvé par l'image.</summary>
    public int CountPhotosWithoutSignature()
    {
        if (!File.Exists(DatabasePath)) return 0;
        using var db = new PhotoDatabase(DatabasePath);
        return db.CountWithoutVisualSignature();
    }

    public bool VerifyWebOriginalsWithAi => Settings.VerifyWebOriginalsWithAi;

    public void SetVerifyWebOriginalsWithAi(bool value)
    {
        if (Settings.VerifyWebOriginalsWithAi != value) SaveSettings(Settings with { VerifyWebOriginalsWithAi = value });
    }

    /// <summary>Ajoute un site et l'indexe, ou met à jour un site déjà indexé. Renvoie un message d'erreur, ou null.</summary>
    public string? StartWebSiteIndexing(string address, int pageLimit)
    {
        if (IsRunning) return L.T("Une tâche est déjà en cours : attendez la fin ou arrêtez-la.");
        if (WebCrawler.NormalizeStart(address) is not { } start) return L.T("Adresse invalide : tapez par exemple https://www.mon-site.ch");
        _ = IndexWebSiteAsync(start, Math.Clamp(pageLimit, 1, WebCrawlOptions.MaxPagesLimit));
        return null;
    }

    private async Task IndexWebSiteAsync(Uri start, int pageLimit)
    {
        var databasePath = DatabasePath;
        var cache = WebSiteIndexer.SiteCacheFolder(databasePath, start);
        long siteId;
        using (var db = new PhotoDatabase(databasePath))
        {
            // Site déjà connu (même adresse) : on garde son dossier de cache.
            var existing = db.GetWebSiteByUrl(start.AbsoluteUri);
            if (existing is not null) cache = existing.CacheFolder;
            siteId = db.SaveWebSite(start.AbsoluteUri, start.Host, cache, pageLimit);
        }
        RefreshLocations();

        var title = L.F("Site web {0}", start.Host);
        var token = BeginTask(title, 0);
        var options = new WebCrawlOptions { MaxPages = pageLimit };
        IReadOnlyList<DownloadedImage> downloaded = [];
        WebFetchResult? fetched = null;
        var indexingStarted = false;
        try
        {
            using var http = WebHttp.Create(start.Host, TimeSpan.FromSeconds(60));
            var crawlProgress = new Progress<WebCrawlProgress>(p =>
            {
                TaskDetail = L.F("Lecture des pages : {0} page(s), {1} image(s) trouvée(s) — {2}", p.PagesRead, p.ImagesFound, p.Current);
            });
            var downloadProgress = new Progress<(int Done, int Total, string Current)>(p =>
            {
                TaskTitle = L.F("{0} : téléchargement des images", title);
                TaskTotal = p.Total;
                TaskDone = p.Done;
                TaskDetail = p.Current;
            });
            fetched = await Task.Run(() => WebSiteIndexer.FetchAsync(http, options, start, cache, crawlProgress, downloadProgress, token, _pause), token);
            downloaded = fetched.Downloaded;

            TaskTotal = downloaded.Count;
            TaskDone = 0;
            indexingStarted = true;
            var (errors, _) = await IndexPathsAsync(L.F("{0} : indexation des images", title), downloaded.Select(d => d.Path), (0, 0), token);

            // Descriptions des nouvelles images prêtes pour la comparaison du sens (si la recherche en langage naturel est réglée).
            await PrepareSemanticSearchCoreAsync(string.Empty, token);
            TaskDetail = L.T("Recherche des originaux dans la bibliothèque…");
            var embeddingModel = Settings.Embedding.Enabled ? Settings.EffectiveEmbedding.Model : null;
            var record = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(databasePath);
                return WebSiteIndexer.Record(db, siteId, cache, downloaded, fetched.Crawl.Complete, fetched.Crawl.PagesRead, token, embeddingModel);
            }, token);
            var confirmed = await VerifyWebOriginalsAsync(title, siteId, null, token);

            var problems = fetched.Crawl.Errors.Count == 0 ? string.Empty
                : " " + L.F("{0} problème(s), dont : {1}", fetched.Crawl.Errors.Count, fetched.Crawl.Errors[0]);
            var limit = fetched.Crawl.Complete || fetched.Crawl.Errors.Count > 0 ? string.Empty
                : " " + L.F("Limite de {0} pages atteinte : augmentez-la pour lire tout le site.", pageLimit);
            var blocked = fetched.Crawl.PagesBlockedByRobots == 0 ? string.Empty
                : " " + L.F("{0} page(s) non lue(s) à la demande du site (robots.txt).", fetched.Crawl.PagesBlockedByRobots);
            Status = L.F("Site {0} : {1} page(s) lue(s), {2} image(s) indexée(s), {3} original(aux) sûr(s), {4} lien(s) probable(s), {5} confirmé(s) par l'IA, {6} image(s) retirée(s), {7} erreur(s).",
                    start.Host, fetched.Crawl.PagesRead, record.Recorded, record.Matched, record.Probable, confirmed, record.Removed, errors)
                + limit + blocked + problems;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Arrêt pendant l'indexation : les images déjà indexées sont enregistrées avec leur adresse.
            if (indexingStarted && fetched is not null) RecordQuietly(databasePath, siteId, cache, downloaded, fetched.Crawl.PagesRead);
            Status = L.F("Arrêté. Relancez la mise à jour du site {0} pour continuer : les images déjà téléchargées ne le sont pas une seconde fois.", start.Host);
        }
        catch (Exception ex)
        {
            Status = L.F("Erreur : {0}", ex.Message);
        }
        finally
        {
            EndTask();
        }
    }

    private static void RecordQuietly(string databasePath, long siteId, string cache, IReadOnlyList<DownloadedImage> downloaded, int pages)
    {
        try
        {
            using var db = new PhotoDatabase(databasePath);
            WebSiteIndexer.Record(db, siteId, cache, downloaded, crawlComplete: false, pages);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            // Rien de grave : la prochaine mise à jour enregistrera ces images.
        }
    }

    /// <summary>Retire un site : ses images quittent la base et le cache ; les photos de la bibliothèque ne sont pas touchées.</summary>
    public string RemoveWebSite(WebSite site)
    {
        if (IsRunning) return L.T("Une tâche est déjà en cours : attendez la fin ou arrêtez-la.");
        int removed;
        using (var db = new PhotoDatabase(DatabasePath)) removed = WebSiteIndexer.RemoveSite(db, site.Id);
        RefreshLocations();
        ShowKeywordResults();
        return Status = L.F("Site {0} retiré : {1} image(s) retirée(s) de la base et du cache. Vos photos n'ont pas été touchées.", site.Url, removed);
    }

    /// <summary>Affiche les images d'un site (toutes, ou seulement celles dont l'original n'a pas été retrouvé).</summary>
    public void ShowWebSiteImages(WebSite site, bool withoutOriginalOnly)
    {
        using var db = new PhotoDatabase(DatabasePath);
        var ids = db.WebPhotoIds(site.Id)
            .Where(id => !withoutOriginalOnly || db.GetWebImage(id)?.OriginalId is null)
            .OrderDescending().ToList();
        ShowPhotos(ids, withoutOriginalOnly ? L.F("images de {0} sans original retrouvé", site.Url) : L.F("images de {0}", site.Url));
    }

    /// <summary>Affiche les photos de la bibliothèque publiées sur un des sites indexés.</summary>
    public void ShowPublishedOriginals()
    {
        using var db = new PhotoDatabase(DatabasePath);
        ShowPhotos(db.PublishedOriginalIds(), L.T("photos publiées sur le web"));
    }

    /// <summary>Choix de l'utilisateur sur l'original d'une image du web (fiche).</summary>
    public async Task SetWebOriginalAsync(long webPhotoId, long? originalId, bool reset = false)
    {
        if (reset)
        {
            await SearchWebOriginalAsync(webPhotoId);
            return;
        }
        using (var db = new PhotoDatabase(DatabasePath))
        {
            db.SetWebOriginalByUser(webPhotoId, originalId);
            if (originalId is { } o) db.FillWebImageFromOriginal(webPhotoId, o);
        }
        await Detail.LoadAsync(webPhotoId);
    }

    /// <summary>
    /// « Chercher l'original à nouveau » : nouvelle comparaison avec toute la bibliothèque (hors de l'interface),
    /// puis vérification par l'IA locale si elle est activée. L'avancement et le résultat s'affichent dans la fiche.
    /// </summary>
    private async Task SearchWebOriginalAsync(long webPhotoId)
    {
        var databasePath = DatabasePath;
        var embeddingModel = Settings.Embedding.Enabled ? Settings.EffectiveEmbedding.Model : null;
        var message = string.Empty;
        Detail.SetWebSearch(webPhotoId, true, L.T("Recherche de l'original dans la bibliothèque…"));
        Status = L.T("Recherche de l'original…");
        try
        {
            var missing = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(databasePath);
                db.SetWebOriginalByUser(webPhotoId, null, reset: true);
                db.ClearWebCandidateVerdicts(webPhotoId); // nouvelle demande : l'IA juge à nouveau
                WebOriginalMatcher.MatchAndSave(db, [webPhotoId], embeddingModel: embeddingModel);
                return db.CountWithoutVisualSignature();
            });
            await ReloadDetailIfShown(webPhotoId);

            var aiAvailable = Settings.VerifyWebOriginalsWithAi && !string.IsNullOrWhiteSpace(Settings.Vision.Model);
            int toCheck;
            using (var db = new PhotoDatabase(databasePath))
            {
                toCheck = WebOriginalVerifier.NeedingVerification(db, [webPhotoId]).Count == 0
                    ? 0 : Math.Min(WebOriginalVerifier.MaxChecks, db.GetWebCandidates(webPhotoId).Count);
            }
            _lastWebVerifyError = null;
            if (aiAvailable && toCheck > 0)
            {
                Detail.SetWebSearch(webPhotoId, true,
                    L.F("L'IA locale compare l'image avec {0} photo(s) ressemblante(s)… (cela peut prendre une minute)", toCheck));
                await VerifyWebOriginalsAsync(string.Empty, null, webPhotoId, CancellationToken.None, interactive: true);
            }
            message = DescribeWebSearchResult(databasePath, webPhotoId, missing, ranAi: aiAvailable && toCheck > 0);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            message = L.F("Erreur : {0}", ex.Message);
        }
        finally
        {
            Detail.SetWebSearch(webPhotoId, false, message);
            Status = message;
        }
        await ReloadDetailIfShown(webPhotoId);
    }

    private Task ReloadDetailIfShown(long photoId) =>
        SelectedItem?.Photo.Id == photoId || Detail.PhotoId == photoId ? Detail.LoadAsync(photoId) : Task.CompletedTask;

    /// <summary>Dernière erreur du modèle pendant la vérification interactive (null : pas d'erreur).</summary>
    private string? _lastWebVerifyError;

    /// <summary>Résultat de la recherche d'original, en une phrase pour la fiche.</summary>
    private string DescribeWebSearchResult(string databasePath, long webPhotoId, int missingSignatures, bool ranAi)
    {
        using var db = new PhotoDatabase(databasePath);
        var info = db.GetWebImage(webPhotoId);
        if (info is null) return string.Empty;
        var candidates = db.GetWebCandidates(webPhotoId);
        var name = info.OriginalId is { } o ? db.GetFileNames([o]).GetValueOrDefault(o) ?? "?" : string.Empty;
        var error = _lastWebVerifyError is { } e ? " " + L.F("Le modèle n'a pas pu comparer les images : {0}", e) : string.Empty;
        var result = (info.MatchKind, info.OriginalId) switch
        {
            (WebMatchKind.Identical or WebMatchKind.Same, not null) => L.F("Original retrouvé : {0}.", name),
            (WebMatchKind.AiConfirmed, not null) => L.F("L'IA confirme : {0} est l'original.", name),
            (WebMatchKind.Probable, not null) => L.F("Lien probable : {0} ({1} %).", name, Math.Round((info.MatchScore ?? 0) * 100))
                + (ranAi || !string.IsNullOrEmpty(error) ? error
                    : " " + L.T("Pour le faire confirmer par l'IA locale, cochez l'option dans Fichier › Sites web."))
                ,
            _ when candidates.Count > 0 && ranAi && string.IsNullOrEmpty(error) =>
                L.F("Selon l'IA, aucune des {0} photo(s) ressemblante(s) n'est l'original.", Math.Min(candidates.Count, WebOriginalVerifier.MaxChecks)),
            _ when candidates.Count > 0 => L.F("Pas d'original sûr : {0} photo(s) ressemblante(s), la plus proche à {1} %.",
                candidates.Count, Math.Round(candidates[0].Score * 100)) + error,
            _ => L.T("Aucune photo ressemblante dans la bibliothèque."),
        };
        if (info.OriginalId is null && missingSignatures > 0)
        {
            result += " " + L.F("{0} photo(s) n'ont pas encore de signature visuelle : Fichier › Sites web › Calculer maintenant.", missingSignatures);
        }
        return result;
    }

    /// <summary>
    /// Lie une image du web à son original, choisi à la main parmi les deux photos sélectionnées
    /// (une image d'un site et une photo de la bibliothèque). Renvoie le message à afficher.
    /// </summary>
    public string LinkWebOriginal(IReadOnlyList<PhotoItemViewModel> selected)
    {
        if (selected.Count != 2) return L.T("Sélectionnez deux photos : l'image du web et son original dans la bibliothèque.");
        using var db = new PhotoDatabase(DatabasePath);
        var web = selected.Where(s => db.GetWebImage(s.Photo.Id) is not null).ToList();
        if (web.Count != 1) return L.T("Sélectionnez deux photos : l'image du web et son original dans la bibliothèque.");
        var original = selected.Single(s => !ReferenceEquals(s, web[0]));
        db.SetWebOriginalByUser(web[0].Photo.Id, original.Photo.Id);
        db.FillWebImageFromOriginal(web[0].Photo.Id, original.Photo.Id);
        _ = Detail.LoadAsync(SelectedItem?.Photo.Id);
        return L.F("{0} est maintenant l'original de l'image du web {1}.", original.FileName, web[0].FileName);
    }

    /// <summary>
    /// Fait confirmer par le modèle d'IA local les liens probables d'un site (ou d'une seule image) : les deux images
    /// côte à côte. Renvoie le nombre d'originaux confirmés. Sans effet si l'option est décochée ou sans modèle.
    /// </summary>
    private async Task<int> VerifyWebOriginalsAsync(string title, long? siteId, long? webPhotoId, CancellationToken token, bool interactive = false)
    {
        if (!Settings.VerifyWebOriginalsWithAi || string.IsNullOrWhiteSpace(Settings.Vision.Model)) return 0;
        var databasePath = DatabasePath;
        IReadOnlyList<long> ids;
        using (var db = new PhotoDatabase(databasePath))
        {
            ids = WebOriginalVerifier.NeedingVerification(db, webPhotoId is { } one ? [one] : db.WebPhotoIds(siteId));
        }
        if (ids.Count == 0) return 0;
        var vision = Settings.Vision;
        using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
        var client = interactive ? VisionClientFactory.CreateInteractive(http, vision) : VisionClientFactory.CreateBackground(http, vision);
        if (!interactive)
        {
            TaskTitle = L.F("{0} : vérification des liens probables par l'IA", title);
            TaskTotal = ids.Count;
            TaskDone = 0;
        }
        var confirmed = 0;
        for (var i = 0; i < ids.Count; i++)
        {
            if (!interactive) await _pause.WaitIfPausedAsync(token);
            token.ThrowIfCancellationRequested();
            var id = ids[i];
            try
            {
                var ok = await Task.Run(async () =>
                {
                    using var db = new PhotoDatabase(databasePath);
                    return await WebOriginalVerifier.VerifyAsync(db, client, id, token);
                }, token);
                if (ok) confirmed++;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException
                                           || (ex is TaskCanceledException && !token.IsCancellationRequested))
            {
                // Modèle injoignable ou réponse illisible : le lien reste « probable », à vérifier soi-même.
                _lastWebVerifyError = ex.Message;
                if (!interactive) TaskDetail = L.F("Le modèle n'a pas pu comparer les images : {0}", ex.Message);
            }
            if (!interactive)
            {
                TaskDone = i + 1;
                TaskDetail = L.F("{0} original(aux) confirmé(s) par l'IA", confirmed);
            }
        }
        return confirmed;
    }

    /// <summary>Recherche à nouveau les originaux de toutes les images d'un site (après avoir indexé d'autres photos, par exemple).</summary>
    public string? RematchWebSite(WebSite site)
    {
        if (IsRunning) return L.T("Une tâche est déjà en cours : attendez la fin ou arrêtez-la.");
        _ = RematchWebSiteAsync(site);
        return null;
    }

    private async Task RematchWebSiteAsync(WebSite site)
    {
        var title = L.F("Originaux de {0}", site.Host);
        var token = BeginTask(title, 0);
        var databasePath = DatabasePath;
        try
        {
            TaskDetail = L.T("Recherche des originaux dans la bibliothèque…");
            var embeddingModel = Settings.Embedding.Enabled ? Settings.EffectiveEmbedding.Model : null;
            var matches = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(databasePath);
                return WebOriginalMatcher.MatchAndSave(db, db.WebPhotoIds(site.Id), token, embeddingModel);
            }, token);
            var confirmed = await VerifyWebOriginalsAsync(title, site.Id, null, token);
            Status = L.F("Site {0} : {1} original(aux) sûr(s), {2} lien(s) probable(s), {3} confirmé(s) par l'IA.", site.Host,
                matches.Count(m => m.Kind is WebMatchKind.Identical or WebMatchKind.Same), matches.Count(m => m.Kind == WebMatchKind.Probable), confirmed);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Arrêté.");
        }
        catch (Exception ex)
        {
            Status = L.F("Erreur : {0}", ex.Message);
        }
        finally
        {
            EndTask();
        }
    }

    /// <summary>Affiche les originaux possibles d'une image du web, avec leur probabilité (et l'avis de l'IA).</summary>
    public void ShowWebCandidates(long webPhotoId)
    {
        IReadOnlyList<WebCandidate> candidates;
        using (var db = new PhotoDatabase(DatabasePath)) candidates = db.GetWebCandidates(webPhotoId);
        ShowPhotos(candidates.Select(c => c.CandidateId).ToList(), L.T("originaux possibles de l'image du web"),
            candidates.ToDictionary(c => c.CandidateId, c => CandidateBadge(c)));
    }

    internal static string CandidateBadge(WebCandidate c) =>
        $"{Math.Round(c.Score * 100):0} %" + c.AiVerdict switch
        {
            true => " · " + L.F("IA : oui {0} %", Math.Round((c.AiScore ?? 0) * 100)),
            false => " · " + L.T("IA : non"),
            _ => string.Empty,
        };
}
