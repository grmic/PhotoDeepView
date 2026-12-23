using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Mots-clés hiérarchiques et disques externes (v1.6).</summary>
public partial class MainViewModel
{
    private bool _fileBadgesScheduled;
    private readonly List<PhotoItemViewModel> _badgeQueue = [];

    /// <summary>
    /// 2.11 : une ligne vient d'apparaître à l'écran (appelé par la fenêtre). Son fichier est vérifié à ce moment-là :
    /// avec toute la base dans la liste, vérifier chaque fichier (70 000, sur un partage réseau) prendrait des heures.
    /// </summary>
    public void OnRowShown(PhotoItemViewModel item)
    {
        if (item.FileChecked) return;
        _badgeQueue.Add(item);
        ScheduleFileBadges();
    }

    /// <summary>Repère « Hors ligne » / « Introuvable » sur les lignes affichées, vérifié en arrière-plan.</summary>
    private void ScheduleFileBadges()
    {
        if (_fileBadgesScheduled) return;
        _fileBadgesScheduled = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            _fileBadgesScheduled = false;
            var items = _badgeQueue.Where(r => !r.FileChecked && r.IsOnScreen).Distinct().ToList();
            _badgeQueue.Clear();
            if (items.Count == 0) return;
            foreach (var item in items) item.FileChecked = true;
            var paths = items.Select(i => i.Photo.Path).ToList();
            var states = await Task.Run(() => paths.Select(p => p.Length == 0 ? FileState.Online : FileChecker.StateOf(p)).ToList());
            for (var i = 0; i < items.Count; i++)
            {
                items[i].FileBadge = states[i] switch
                {
                    FileState.Offline or FileState.Missing => FileStates.Label(states[i]),
                    _ => null,
                };
            }
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private readonly HashSet<long> _previewAttempted = [];

    /// <summary>Au-delà, la préparation des aperçus hors ligne est proposée au lieu d'être lancée.</summary>
    public const int AutomaticPreviewLimit = 200;

    private bool _previewsSuggested;
    private IReadOnlyList<long> _pendingPreviews = [];

    /// <summary>Beaucoup d'aperçus hors ligne manquent : la fenêtre demande quoi faire (le nombre est donné).</summary>
    public event EventHandler<int>? OfflinePreviewsSuggested;

    /// <summary>Réponse « Préparer maintenant » à la question des aperçus hors ligne.</summary>
    public Task ComputePendingPreviewsAsync() => ComputeOfflinePreviewsAsync(_pendingPreviews);
    private bool _afterTaskRunning;

    /// <summary>Après chaque tâche de fond : mots-clés à jour, puis aperçus hors ligne s'il en manque.</summary>
    private async Task AfterTaskAsync()
    {
        if (_afterTaskRunning || IsRunning || _shuttingDown || !File.Exists(DatabasePath)) return;
        _afterTaskRunning = true;
        try
        {
            await SyncKeywordsAsync();
            if (!Settings.OfflinePreviews) return;
            var path = DatabasePath;
            var missing = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                return db.GetFileRows()
                    .Where(r => !_previewAttempted.Contains(r.Id) && VolumeInfo.ExternalRootOf(r.Path) is not null)
                    .Where(r => File.Exists(r.Path) && !File.Exists(OfflineImages.Previews.PathFor(new Core.Models.PhotoRecord { Path = r.Path, Sha256 = r.Sha256 })))
                    .Select(r => r.Id).ToList();
            });
            if (missing.Count == 0 || IsRunning) return;
            // 2.10.2 : un petit nombre (photos qui viennent d'être indexées) se prépare tout seul ; un gros lot lit des
            // milliers de fichiers et n'est jamais lancé sans accord (une question par session).
            if (missing.Count <= AutomaticPreviewLimit) await ComputeOfflinePreviewsAsync(missing);
            else if (!_previewsSuggested)
            {
                _previewsSuggested = true;
                _pendingPreviews = missing;
                OfflinePreviewsSuggested?.Invoke(this, missing.Count);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
        }
        finally
        {
            _afterTaskRunning = false;
        }
    }

    /// <summary>Met à jour le thésaurus à partir des descriptions et des métadonnées (en arrière-plan).</summary>
    public async Task SyncKeywordsAsync()
    {
        if (!File.Exists(DatabasePath)) return;
        var path = DatabasePath;
        await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            db.SyncKeywords();
        });
    }

    /// <summary>Lit les mots-clés (et leur hiérarchie) dans les catalogues Lightroom des photos, en lecture seule.</summary>
    public async Task<string> ImportLightroomKeywordsAsync()
    {
        var path = DatabasePath;
        var message = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            var refs = db.GetLightroomFileIds();
            if (refs.Count == 0) return L.T("Aucune photo n'est rattachée à un catalogue Lightroom : lancez d'abord une indexation avec la recherche des catalogues.");
            var reader = new LightroomCatalogReader();
            var byPhoto = new Dictionary<long, IReadOnlyList<string[]>>();
            int catalogs = 0, unreadable = 0;
            foreach (var group in refs.GroupBy(r => r.Catalog, StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(group.Key))
                {
                    unreadable++;
                    continue;
                }
                try
                {
                    var keywords = reader.ReadKeywords(group.Key, group.Select(r => r.FileId));
                    foreach (var r in group)
                    {
                        if (!keywords.TryGetValue(r.FileId, out var paths)) continue;
                        byPhoto[r.PhotoId] = byPhoto.TryGetValue(r.PhotoId, out var existing) ? [.. existing, .. paths] : paths;
                    }
                    catalogs++;
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
                {
                    unreadable++;
                }
            }
            var links = db.SetLightroomKeywords(byPhoto);
            return L.F("Mots-clés de Lightroom : {0} photo(s), {1} lien(s), lus dans {2} catalogue(s).", byPhoto.Count, links, catalogs)
                + (unreadable > 0 ? " " + L.F("{0} catalogue(s) introuvable(s) ou illisible(s).", unreadable) : string.Empty);
        });
        Status = message;
        return message;
    }

    /// <summary>Prépare des aperçus de 1600 px pour consulter ces photos quand leur disque sera débranché.</summary>
    public async Task ComputeOfflinePreviewsAsync(IReadOnlyList<long> ids)
    {
        if (IsRunning || ids.Count == 0) return;
        IReadOnlyDictionary<long, string> names;
        using (var db = new PhotoDatabase(DatabasePath)) names = db.GetFileNames(ids);
        foreach (var id in ids) _previewAttempted.Add(id);
        var token = BeginTask(L.T("Aperçus pour la consultation hors ligne"), ids.Count);
        var databases = new List<PhotoDatabase>();
        try
        {
            var workers = Enumerable.Range(0, Math.Clamp(Environment.ProcessorCount / 2, 1, 4)).Select(_ =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                return (Func<long, CancellationToken, Task<bool>>)(async (id, ct) =>
                {
                    if (db.GetById(id) is not { } photo || !File.Exists(photo.Path)) return false;
                    await OfflineImages.Previews.GetOrCreateAsync(photo, ct);
                    return true;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers, _pause,
                new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token,
                delay: (_, _) => Task.CompletedTask, isFailure: ok => !ok));
            Status = L.F("Aperçus hors ligne prêts pour {0} photo(s).", result.Outcomes.Values.Count(ok => ok));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Préparation des aperçus arrêtée.");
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

    /// <summary>Vérifie les fichiers de toutes les photos de la base.</summary>
    public async Task<(FileCheckReport Report, IReadOnlyList<MovedFile> Moved)> CheckFilesAsync()
    {
        var path = DatabasePath;
        return await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            var report = FileChecker.Check(db.GetFileRows());
            // 2.6 : les fichiers déjà retrouvés ailleurs restent « Déplacée » tant que leur nouveau chemin existe.
            var moved = db.GetMovedProposals()
                .Where(m => report.States.GetValueOrDefault(m.PhotoId) == FileState.Missing && File.Exists(m.NewPath)).ToList();
            db.SaveFileStates(report, moved);
            return (report, (IReadOnlyList<MovedFile>)moved);
        });
    }

    /// <summary>Enregistre les fichiers retrouvés : leurs photos passent à « Déplacée » en attendant d'être reliées.</summary>
    public void MarkMoved(IReadOnlyList<MovedFile> moved)
    {
        using var db = new PhotoDatabase(DatabasePath);
        db.MarkMoved(moved);
    }

    /// <summary>Cherche, dans ces dossiers, les fichiers des photos introuvables (2.7 : nom, taille et date ; image ; contenu).</summary>
    public async Task<IReadOnlyList<MovedFile>> FindMovedFilesAsync(IReadOnlyList<long> missingIds, IReadOnlyList<string> folders,
        IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var path = DatabasePath;
        return await Task.Run(async () =>
        {
            IReadOnlyList<FileRow> rows;
            IReadOnlySet<string> indexed;
            using (var db = new PhotoDatabase(path))
            {
                var wanted = missingIds.ToHashSet();
                rows = db.GetFileRows().Where(r => wanted.Contains(r.Id)).ToList();
                indexed = db.GetAllPaths().ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            // 2.7 : nom + taille + date, puis même image (empreinte visuelle), puis contenu (SHA-256).
            var printer = new Core.Duplicates.VisualFingerprinter();
            return await FileChecker.FindMovedAsync(rows, folders, indexed, progress, cancellationToken, async (file, token) =>
            {
                if (!printer.CanCompute(file)) return null;
                try
                {
                    return (await printer.ComputeAsync(file, token)).Hash;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ImageMagick.MagickException)
                {
                    return null;
                }
            });
        }, cancellationToken);
    }

    /// <summary>Relie les photos retrouvées à leur nouveau chemin (base seulement). Renvoie le nombre de photos reliées.</summary>
    public int RelinkMoved(IReadOnlyList<MovedFile> moved)
    {
        using var db = new PhotoDatabase(DatabasePath);
        var done = moved.Count(m => db.RelinkPhoto(m.PhotoId, m.NewPath));
        Status = L.F("{0} photo(s) reliée(s) à leur nouvel emplacement. Leurs fiches sont gardées ; aucun fichier n'a été déplacé.", done);
        foreach (var item in Results.Where(r => moved.Any(m => m.PhotoId == r.PhotoId)).ToList())
        {
            if (db.GetById(item.Photo.Id) is { } photo) Results[Results.IndexOf(item)] = new PhotoItemViewModel(photo);
        }
        return done;
    }

    /// <summary>Retire des photos de l'index sans les exclure (fichiers disparus). Les fichiers ne sont pas touchés.</summary>
    public int ForgetPhotos(IReadOnlyList<long> ids)
    {
        using var db = new PhotoDatabase(DatabasePath);
        var deleted = TrashPhotos(db, ids, L.T("Introuvable"));
        Status = L.F("{0} photo(s) mise(s) à la corbeille. Les fichiers n'ont pas été touchés.", deleted);
        return deleted;
    }

    public void SetOfflinePreviews(bool value)
    {
        if (Settings.OfflinePreviews != value) SaveSettings(Settings with { OfflinePreviews = value });
    }
}
