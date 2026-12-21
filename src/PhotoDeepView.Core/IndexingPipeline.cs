using System.Collections.Concurrent;
using PhotoDeepView.Core.Diagnostics;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Hashing;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core;

/// <summary>Avancement transmis à l'interface.</summary>
/// <param name="PhotoId">Identifiant de la photo enregistrée, pour l'afficher tout de suite (null en cas d'erreur avant l'enregistrement).</param>
public sealed record IndexingProgress(int Processed, string CurrentPath, string? Error = null, long? PhotoId = null);

/// <summary>
/// Enchaîne les étapes pour chaque photo : empreinte → métadonnées → description IA → lien Lightroom.
/// Une photo déjà décrite et inchangée est sautée, ce qui permet de reprendre un traitement interrompu.
/// </summary>
public sealed class IndexingPipeline(
    PhotoDatabase database,
    PhotoScanner scanner,
    PhotoMetadataReader metadataReader,
    IImagePreparer imagePreparer,
    IVisionClient? visionClient,
    VisionSettings visionSettings,
    LightroomIndex? lightroomIndex,
    IColorAnalyzer? colorAnalyzer = null)
{
    /// <summary>
    /// Analyse détaillée du contenu pendant l'indexation (Paramètres) : après la description, le modèle fait l'inventaire
    /// des éléments visibles des photos qui n'en ont pas encore, avec la même image.
    /// </summary>
    public bool AnalyzeContent { get; init; }

    /// <summary>
    /// 2.11 : règles d'exclusion (dossiers ignorés, images trop petites). Null : tout est indexé. Les chemins venus d'ailleurs
    /// que le parcours (surveillance des dossiers, liste donnée) passent aussi par <see cref="RuleChecker"/>.
    /// </summary>
    public ScanRules? Rules { get; init; }

    /// <summary>Vérificateur de dossiers ignorés, partagé par les pipelines d'une même indexation.</summary>
    public ScanRuleChecker? RuleChecker { get; init; }

    /// <summary>Fichiers écartés par les règles pendant cette indexation (dossier ignoré ou image trop petite).</summary>
    public int SkippedByRules => _skippedByRules;
    private int _skippedByRules;

    private PhotoDatabase Database => database;

    /// <summary>Le serveur d'IA de ce pipeline est en panne et le client attend son retour.</summary>
    internal bool IsWaitingForServer => visionClient is IServerAware aware && aware.IsWaitingForServer;

    /// <summary>Adresse du serveur d'IA (journal des erreurs, vitesse par serveur) ; « local » sans IA.</summary>
    public string ServerName => visionClient is null ? LocalServer : visionSettings.Endpoint.Authority;

    /// <summary>Nom du « serveur » quand l'indexation se fait sans IA.</summary>
    public const string LocalServer = "local";

    /// <summary>Durée d'une réponse du modèle, pour la fenêtre Performances des modèles. Une mesure perdue n'est pas grave.</summary>
    private void RecordTiming(string task, TimeSpan elapsed, bool ok)
    {
        LastPhotoCounted = true;
        try
        {
            database.AddModelTiming(ServerName, visionSettings.Model, task, elapsed.TotalSeconds, ok);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Base occupée : la mesure est simplement perdue.
        }
    }

    /// <summary>Empreinte visuelle (doublons et photos semblables), calculée en local pendant l'indexation.</summary>
    public Duplicates.VisualFingerprinter? Fingerprinter { get; init; }

    /// <summary>Recherche des visages (Personnes), en local, pendant l'indexation.</summary>
    public Faces.FaceAnalyzer? FaceDetector { get; init; }

    /// <summary>Calcule l'empreinte visuelle ; un format illisible ne bloque pas l'indexation.</summary>
    private async Task FingerprintAsync(long id, string path, bool onlyIfMissing, CancellationToken cancellationToken)
    {
        if (Fingerprinter is null || !Fingerprinter.CanCompute(path) || (onlyIfMissing && database.HasFingerprint(id))) return;
        try
        {
            database.SetFingerprint(id, await Fingerprinter.ComputeAsync(path, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is ImageMagick.MagickException or NotSupportedException or IOException or ArgumentException)
        {
            // Empreinte manquante : la photo n'apparaîtra simplement pas dans les doublons.
        }
    }

    /// <summary>Cherche les visages ; un format illisible ne bloque pas l'indexation.</summary>
    private async Task DetectFacesAsync(long id, string path, bool onlyIfMissing, CancellationToken cancellationToken)
    {
        if (FaceDetector is null || !FaceDetector.CanAnalyze(path) || (onlyIfMissing && database.HasFaceAnalysis(id))) return;
        try
        {
            database.ReplaceFaces(id, await FaceDetector.AnalyzeAsync(path, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is ImageMagick.MagickException or NotSupportedException or IOException or ArgumentException
            or SixLabors.ImageSharp.ImageFormatException or Microsoft.ML.OnnxRuntime.OnnxRuntimeException)
        {
            // Visages non cherchés : la photo n'apparaîtra simplement pas dans Personnes.
        }
    }

    /// <summary>
    /// Traite toutes les photos du dossier. Chaque photo est enregistrée dès qu'elle est terminée :
    /// un arrêt (annulation) ne fait perdre que la photo en cours, reprise au prochain lancement.
    /// </summary>
    public async Task RunAsync(string rootFolder, IProgress<IndexingProgress>? progress = null,
        CancellationToken cancellationToken = default, PauseController? pause = null)
    {
        var processed = 0;
        var excluded = new HashSet<string>(database.GetExclusions(), StringComparer.OrdinalIgnoreCase);
        var damaged = DamagedFiles.Index(database);
        foreach (var path in scanner.Scan(rootFolder, cancellationToken))
        {
            if (excluded.Contains(path) || DamagedFiles.StillDamaged(damaged, path) || RuleChecker?.Excludes(path) == true)
            {
                continue; // l'utilisateur a demandé à ne plus indexer ce fichier, ou fichier abîmé qui n'a pas changé
            }
            if (pause is not null)
            {
                await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            }
            try
            {
                var id = await ProcessAsync(path, cancellationToken).ConfigureAwait(false);
                progress?.Report(new IndexingProgress(++processed, path, PhotoId: id > 0 ? id : null));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw; // Arrêt demandé par l'utilisateur
            }
            catch (ServerUnavailableException)
            {
                throw; // serveur d'IA absent trop longtemps : la photo sera reprise à la prochaine indexation
            }
            catch (Exception ex)
            {
                // Un délai dépassé (le client HTTP lève alors une OperationCanceledException) ou un serveur occupé
                // n'arrête pas l'indexation : la photo est comptée en erreur et reprise à la prochaine indexation.
                var message = ErrorLog.Report(L.T("Indexation"), ex, path);
                progress?.Report(new IndexingProgress(++processed, path, message, database.FindByPath(path, PhotoDatabase.CaseInsensitiveFileSystem)?.Id));
            }
        }
    }

    /// <summary>
    /// Indexe des photos avec plusieurs pipelines en parallèle, une photo à la fois chacun : en général un par serveur
    /// d'IA (chacun avec sa propre connexion à la base et son propre client). Les chemins sont distribués au fil de l'eau ;
    /// une erreur sur une photo n'arrête rien, seul le jeton d'arrêt interrompt l'indexation.
    /// Un serveur en panne garde sa photo pendant qu'il attend son retour ; quand il n'y a plus rien à distribuer,
    /// un autre serveur la reprend. Un serveur absent trop longtemps rend sa photo et s'arrête ; si tous le sont,
    /// <see cref="ServerUnavailableException"/> remonte (les photos restantes seront traitées à la prochaine indexation).
    /// </summary>
    public static async Task RunParallelAsync(IReadOnlyList<IndexingPipeline> workers, IEnumerable<string> paths,
        IProgress<IndexingProgress>? progress = null, CancellationToken cancellationToken = default, PauseController? pause = null,
        IProgress<Background.WorkerActivity>? activity = null)
    {
        if (workers.Count == 0) throw new ArgumentException("Au moins un pipeline.", nameof(workers));
        var excluded = new HashSet<string>(workers[0].Database.GetExclusions(), StringComparer.OrdinalIgnoreCase);
        var ruleChecker = workers[0].RuleChecker;
        var damaged = DamagedFiles.Index(workers[0].Database);
        using var source = paths.GetEnumerator();
        var sourceLock = new object();
        var returned = new ConcurrentQueue<string>(); // photos rendues par un serveur en panne
        var busyRetries = new ConcurrentDictionary<string, int>(StringComparer.Ordinal); // 2.10.9 : base occupée
        var processed = 0;
        var slots = workers.Select(w => new WorkerSlot(w, cancellationToken)).ToList();
        ServerUnavailableException? lastUnavailable = null;

        bool TryNext(out string path)
        {
            if (returned.TryDequeue(out path!)) return true;
            lock (sourceLock)
            {
                while (source.MoveNext())
                {
                    if (!excluded.Contains(source.Current) && !DamagedFiles.StillDamaged(damaged, source.Current)
                        && ruleChecker?.Excludes(source.Current) != true)
                    {
                        path = source.Current;
                        return true;
                    }
                }
            }
            path = string.Empty;
            return false;
        }

        async Task Work(WorkerSlot slot)
        {
            var worker = slot.Worker;
            while (true)
            {
                if (pause is not null) await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (slot.Abandoned) return;
                if (!TryNext(out var path))
                {
                    // Plus rien à distribuer. Tant qu'un autre serveur travaille, rester disponible : s'il tombe en panne,
                    // sa photo est reprise ici au lieu d'attendre son retour.
                    var others = slots.Where(o => !ReferenceEquals(o, slot) && o.Busy && !o.Abandoned).ToList();
                    if (others.Count == 0 && returned.IsEmpty) return;
                    others.FirstOrDefault(o => o.Worker.IsWaitingForServer)?.Abandon();
                    await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                    continue;
                }
                slot.Busy = true;
                var counted = false;
                activity?.Report(new Background.WorkerActivity(worker.ServerName, path, Finished: false));
                try
                {
                    var id = await worker.ProcessAsync(path, slot.Token).ConfigureAwait(false);
                    counted = worker.LastPhotoCounted;
                    progress?.Report(new IndexingProgress(Interlocked.Increment(ref processed), path, PhotoId: id > 0 ? id : null));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception) when (slot.Abandoned)
                {
                    // Photo reprise par un autre serveur. 2.10.7 : quelle que soit l'exception : l'abandon peut tomber juste
                    // quand le serveur en panne renvoie son erreur de connexion, qui sort alors à la place de l'annulation
                    // (la photo était comptée en erreur, par intermittence).
                    returned.Enqueue(path);
                    return;
                }
                catch (ServerUnavailableException ex)
                {
                    lastUnavailable = ex;
                    returned.Enqueue(path);
                    slot.Abandon();
                    return;
                }
                catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode is 5 or 6
                    && busyRetries.AddOrUpdate(path, 1, (_, n) => n + 1) <= MaxBusyRetries)
                {
                    // 2.10.9 : base momentanément occupée (« database is locked ») : la photo est reprise un peu plus tard
                    // au lieu d'être comptée en erreur.
                    // 2.10.11 : attente croissante (0,5 s, 1 s, 2 s… 10 s au plus) et plus de reprises, pour laisser passer
                    // une écriture longue au lieu de compter des rafales d'erreurs.
                    var attempt = busyRetries.GetValueOrDefault(path, 1);
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(10_000, 500 * (1 << Math.Min(attempt - 1, 5)))), cancellationToken)
                        .ConfigureAwait(false);
                    returned.Enqueue(path);
                }
                catch (Exception ex)
                {
                    counted = worker.LastPhotoCounted; // réponse du modèle reçue, puis erreur : le temps a bien été passé
                    var message = ErrorLog.Report(L.T("Indexation"), ex, $"{path} ({worker.ServerName})");
                    progress?.Report(new IndexingProgress(Interlocked.Increment(ref processed), path, message,
                        worker.Database.FindByPath(path, PhotoDatabase.CaseInsensitiveFileSystem)?.Id));
                }
                finally
                {
                    slot.Busy = false;
                    activity?.Report(new Background.WorkerActivity(worker.ServerName, path, Finished: true, Counted: counted));
                }
            }
        }

        try
        {
            // Chaque pipeline sur son propre fil : la lecture des métadonnées et la préparation des images avancent aussi en parallèle.
            await Task.WhenAll(slots.Select(s => Task.Run(() => Work(s), cancellationToken))).ConfigureAwait(false);
        }
        finally
        {
            foreach (var slot in slots) slot.Dispose();
        }
        // Tous les serveurs ont abandonné : des photos restent pour la prochaine indexation.
        if (!returned.IsEmpty && lastUnavailable is not null) throw lastUnavailable;
    }

    /// <summary>Reprises d'une photo quand la base est occupée, avant de la compter en erreur.</summary>
    public const int MaxBusyRetries = 8;

    /// <summary>Un pipeline de <see cref="RunParallelAsync"/> et son propre jeton, pour lui reprendre sa photo.</summary>
    private sealed class WorkerSlot(IndexingPipeline worker, CancellationToken cancellationToken) : IDisposable
    {
        private readonly CancellationTokenSource _abandon = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        private volatile bool _busy;
        private volatile bool _abandoned;

        public IndexingPipeline Worker { get; } = worker;
        public CancellationToken Token => _abandon.Token;
        public bool Busy { get => _busy; set => _busy = value; }
        public bool Abandoned => _abandoned;

        public void Abandon()
        {
            _abandoned = true;
            try
            {
                _abandon.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Indexation déjà terminée.
            }
        }

        public void Dispose() => _abandon.Dispose();
    }

    /// <summary>
    /// La dernière photo traitée compte dans la vitesse d'indexation : décrite ou analysée par le modèle (avec IA),
    /// ou indexée (sans IA). Une photo déjà décrite et inchangée, simplement sautée, ne compte pas.
    /// </summary>
    internal bool LastPhotoCounted { get; private set; }

    internal async Task<long> ProcessAsync(string path, CancellationToken cancellationToken)
    {
        LastPhotoCounted = false;
        var existing = database.FindByPath(path, PhotoDatabase.CaseInsensitiveFileSystem);
        // 2.10.13 : même fichier, chemin écrit autrement (casse) : on garde l'orthographe déjà connue, une seule fiche.
        if (existing is not null && !string.Equals(existing.Path, path, StringComparison.Ordinal)) path = existing.Path;
        var info = new FileInfo(path);
        var modified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);

        var unchanged = existing is not null && existing.SizeBytes == info.Length && existing.ModifiedUtc == modified
                        && existing.Status != PhotoStatus.Discovered;
        // Déjà décrite, ou déjà indexée et l'IA n'est pas demandée (passe rapide, 2.4) : rien à refaire.
        if (unchanged && (existing!.Status == PhotoStatus.Described || visionClient is null))
        {
            // Photo indexée avant l'arrivée de l'analyse couleur : on la complète.
            if (existing.ColorMode == ColorMode.Unknown && colorAnalyzer is not null)
            {
                database.SetColorMode(existing.Id, (await AnalyzeColorAsync(path, cancellationToken).ConfigureAwait(false)).Mode);
            }
            await ClassifyNatureIfMissingAsync(existing.Id, path, cancellationToken).ConfigureAwait(false);
            await FingerprintAsync(existing.Id, path, onlyIfMissing: true, cancellationToken).ConfigureAwait(false);
            await DetectFacesAsync(existing.Id, path, onlyIfMissing: true, cancellationToken).ConfigureAwait(false);
            LinkLightroom(existing.Id, path, existing.TakenAt, existing.CameraModel);
            return existing.Id;
        }

        // Indexée par la passe rapide, pas encore décrite (2.4) : l'empreinte, les métadonnées et la couleur sont déjà
        // là, seule l'IA reste à faire.
        if (unchanged && !string.IsNullOrEmpty(existing!.Sha256) && visionClient is not null)
        {
            if (database.FindDescribedBySha256(existing.Sha256) is { } copy)
            {
                // Même contenu déjà décrit ailleurs (copie ou déplacement) : on réutilise la description.
                database.UpsertPhoto(existing with
                {
                    Description = copy.Description,
                    DescriptionLanguage = copy.DescriptionLanguage,
                    DescriptionModel = copy.DescriptionModel,
                    DescriptionPrompt = copy.DescriptionPrompt,
                    DescribedUtc = copy.DescribedUtc,
                    Status = PhotoStatus.Described,
                });
            }
            else
            {
                await DescribeOrAnalyzeAsync(existing.Id, path, describe: true, cancellationToken).ConfigureAwait(false);
            }
            await ClassifyNatureIfMissingAsync(existing.Id, path, cancellationToken).ConfigureAwait(false);
            await FingerprintAsync(existing.Id, path, onlyIfMissing: true, cancellationToken).ConfigureAwait(false);
            await DetectFacesAsync(existing.Id, path, onlyIfMissing: true, cancellationToken).ConfigureAwait(false);
            LinkLightroom(existing.Id, path, existing.TakenAt, existing.CameraModel);
            return existing.Id;
        }

        // 2.10.8 : fichier vide ou dont le début n'est que des zéros (copie interrompue, disque abîmé) : noté, pour ne plus
        // le relire à chaque indexation tant que sa taille et sa date ne changent pas. Le fichier n'est pas touché.
        if (DamagedFiles.Inspect(path, info.Length) is { } damage)
        {
            database.MarkDamaged(path, info.Length, modified, damage);
            throw new DamagedFileException(DamagedFiles.Message(damage));
        }
        database.ClearDamaged(path);

        var metadata = metadataReader.Read(path);
        // 2.11 : icône, bouton, fond d'interface (moins de 300 pixels de côté par défaut) : pas une photo, pas indexée.
        // Une fiche déjà existante n'est pas touchée ici (Paramètres › Indexation › Retirer de la liste… s'en charge).
        if (existing is null && Rules?.IsTooSmall(path, metadata.Entries) == true)
        {
            Interlocked.Increment(ref _skippedByRules);
            return 0;
        }

        var sha = await FileHasher.Sha256Async(path, cancellationToken).ConfigureAwait(false);
        var (colorMode, look) = colorAnalyzer is null ? (ColorMode.Unknown, null) : await AnalyzeColorAsync(path, cancellationToken).ConfigureAwait(false);

        var record = new PhotoRecord
        {
            Path = path,
            Sha256 = sha,
            SizeBytes = info.Length,
            ModifiedUtc = modified,
            TakenAt = metadata.TakenAt,
            CameraModel = metadata.CameraModel,
            Latitude = metadata.Latitude,
            Longitude = metadata.Longitude,
            Status = PhotoStatus.MetadataExtracted,
            ColorMode = colorMode,
        };

        // Fiche modifiée à la main : on garde les changements de l'utilisateur.
        if (existing is { UserEdited: true })
        {
            record = record with
            {
                TakenAt = existing.TakenAt,
                CameraModel = existing.CameraModel,
                Latitude = existing.Latitude,
                Longitude = existing.Longitude,
                Description = existing.Description,
                DescriptionLanguage = existing.DescriptionLanguage,
                DescriptionModel = existing.DescriptionModel,
                DescriptionPrompt = existing.DescriptionPrompt,
                DescribedUtc = existing.DescribedUtc,
                Status = string.IsNullOrEmpty(existing.Description) ? record.Status : PhotoStatus.Described,
                ColorMode = existing.ColorMode == ColorMode.Unknown ? record.ColorMode : existing.ColorMode,
                UserEdited = true,
            };
        }

        // Même contenu déjà décrit ailleurs (copie ou déplacement) : on réutilise la description.
        var twin = record.Status == PhotoStatus.Described ? null : database.FindDescribedBySha256(sha);
        if (twin is not null)
        {
            record = record with
            {
                Description = twin.Description,
                DescriptionLanguage = twin.DescriptionLanguage,
                DescriptionModel = twin.DescriptionModel,
                DescriptionPrompt = twin.DescriptionPrompt,
                DescribedUtc = twin.DescribedUtc,
                Status = PhotoStatus.Described,
            };
        }

        var id = database.UpsertPhoto(record);
        database.ReplaceMetadata(id, metadata.Entries);
        database.SetNatureClues(id, NatureFromFile(path, metadata.Entries), look); // avant l'IA, qui peut compléter
        if (visionClient is null) LastPhotoCounted = true;

        await DescribeOrAnalyzeAsync(id, path, describe: record.Status != PhotoStatus.Described, cancellationToken).ConfigureAwait(false);

        // Photo nouvelle ou modifiée : empreinte (re)calculée.
        await FingerprintAsync(id, path, onlyIfMissing: false, cancellationToken).ConfigureAwait(false);
        await DetectFacesAsync(id, path, onlyIfMissing: false, cancellationToken).ConfigureAwait(false);
        LinkLightroom(id, path, record.TakenAt, record.CameraModel);
        return id;
    }

    /// <summary>Description par l'IA (si <paramref name="describe"/>), puis analyse détaillée si elle est demandée.</summary>
    private async Task DescribeOrAnalyzeAsync(long id, string path, bool describe, CancellationToken cancellationToken)
    {
        if (describe && visionClient is not null && imagePreparer.CanPrepare(path))
        {
            var stamp = database.GetUpdatedStamp(id);
            var image = await imagePreparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
            var prompt = PromptBuilder.Build(visionSettings.Language, visionSettings.DescriptionPrompt);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            string description;
            try
            {
                description = await visionClient.DescribeAsync(image, prompt, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                RecordTiming(PhotoDatabase.TimingDescription, watch.Elapsed, ok: false);
                throw;
            }
            RecordTiming(PhotoDatabase.TimingDescription, watch.Elapsed, ok: true);
            // La fiche est consultable pendant l'indexation : si l'utilisateur la modifie pendant la réponse du modèle,
            // sa modification l'emporte. Seuls les champs de description sont écrits.
            database.SetAiDescription(id, description, visionSettings.Language, visionSettings.Model, prompt, stamp);
            await AnalyzeContentAsync(id, image, cancellationToken).ConfigureAwait(false);
        }
        else if (AnalyzeContent && visionClient is not null && imagePreparer.CanPrepare(path) && NeedsElements(id))
        {
            var image = await imagePreparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
            await AnalyzeContentAsync(id, image, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool NeedsElements(long id)
    {
        var elements = database.GetElements(id);
        return elements.AnalyzedUtc is null && !elements.UserEdited;
    }

    private async Task AnalyzeContentAsync(long id, Imaging.PreparedImage image, CancellationToken cancellationToken)
    {
        if (!AnalyzeContent || visionClient is null || !NeedsElements(id))
        {
            return;
        }
        var stamp = database.GetElements(id).Stamp;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await new Content.ContentAnalyzer(database, visionClient, imagePreparer, visionSettings)
            .AnalyzeImageAsync(id, image, stamp, overwriteUserEdited: false, cancellationToken).ConfigureAwait(false);
        RecordTiming(PhotoDatabase.TimingElements, watch.Elapsed, ok: database.GetElements(id).Error is null);
    }

    /// <summary>
    /// Un format illisible ne doit pas bloquer l'indexation : la couleur reste « non analysée » et l'analyse locale
    /// de la nature ne donne pas d'indice.
    /// </summary>
    private async Task<(ColorMode Mode, Nature.NatureClue? Look)> AnalyzeColorAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            return await colorAnalyzer!.AnalyzeWithLookAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ImageMagick.MagickException or NotSupportedException or IOException)
        {
            return (ColorMode.Unknown, null);
        }
    }

    /// <summary>Indice des métadonnées et du fichier (signature C2PA cherchée dans les formats autres que RAW).</summary>
    private static Nature.NatureClue? NatureFromFile(string path, IReadOnlyList<MetadataEntry> entries)
    {
        var raw = SupportedFormats.IsRaw(path);
        return Nature.NatureFromMetadata.Classify(path, entries, raw ? null : Nature.C2paProbe.Scan(path));
    }

    /// <summary>
    /// Photo indexée avant la 2.10 et pas encore classée : nature déduite des métadonnées déjà enregistrées, sans relire
    /// le fichier ni l'image (2.10.1 : relire 100 000 fichiers ressemblait à une réindexation complète).
    /// </summary>
    private Task ClassifyNatureIfMissingAsync(long id, string path, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (!database.HasNatureCheck(id)) database.SetNatureClues(id, Nature.NatureFromMetadata.Classify(path, database.GetMetadata(id)), null);
        return Task.CompletedTask;
    }

    private void LinkLightroom(long photoId, string path, DateTimeOffset? takenAt, string? cameraModel)
    {
        if (lightroomIndex is not null)
        {
            // TakenAt contient l'heure locale de l'appareil (EXIF), comme captureTime dans Lightroom.
            database.ReplaceLightroomRefs(photoId, lightroomIndex.Find(path, takenAt?.DateTime, cameraModel));
        }
    }
}
