using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Settings;

/// <summary>Réglages de l'application, enregistrés dans settings.json.</summary>
public sealed record AppSettings
{
    /// <summary>Serveur et modèle d'IA, langue des descriptions.</summary>
    public VisionSettings Vision { get; init; } = new();

    /// <summary>Langue de l'interface : « fr », « en », ou vide pour suivre la langue du système.</summary>
    public string UiLanguage { get; init; } = string.Empty;

    /// <summary>Affiche une vignette à côté du nom de fichier dans la liste.</summary>
    public bool ShowThumbnails { get; init; } = true;

    /// <summary>Taille des vignettes dans la liste, en pixels.</summary>
    public int ThumbnailSize { get; init; } = 64;

    /// <summary>Modèle d'embeddings pour la recherche en langage naturel, et son serveur.</summary>
    public EmbeddingSettings Embedding { get; init; } = new();

    /// <summary>Faire reclasser les meilleurs résultats de la recherche en langage naturel par le modèle d'IA (plus lent).</summary>
    public bool RerankWithAi { get; init; }

    /// <summary>Le modèle d'IA analyse d'abord la demande (sujet, critères, exclusions, cadrage). Repli sur les règles s'il échoue.</summary>
    public bool InterpretQueryWithAi { get; init; } = true;

    /// <summary>Le modèle vision regarde les meilleures photos pour valider les résultats (plus lent).</summary>
    public bool RerankVisually { get; init; }

    /// <summary>Pendant l'indexation, analyse détaillée du contenu (inventaire des éléments visibles) après la description.</summary>
    public bool AnalyzeContentDuringIndexing { get; init; }

    /// <summary>Pendant l'indexation, recherche des visages (Personnes), en local, sans le modèle d'IA.</summary>
    public bool DetectFacesDuringIndexing { get; init; } = true;

    /// <summary>Liste des photos affichée en grille de vignettes plutôt qu'en liste.</summary>
    public bool ResultsAsGrid { get; init; }

    /// <summary>Taille des vignettes en grille (curseur de zoom), en pixels.</summary>
    public int GridThumbnailSize { get; init; } = 160;

    /// <summary>Attributs des exports (planche-contact, CSV, HTML), dans l'ordre choisi. Vide : le choix par défaut.</summary>
    public List<string> ExportFields { get; init; } = [];

    /// <summary>Textes longs de la planche-contact : 1 = le début, 2 = en entier (valeurs de ContactSheetDescription).</summary>
    public int ContactSheetLongText { get; init; } = 2;

    /// <summary>Durée d'affichage de chaque photo du diaporama, en secondes (2 à 60).</summary>
    public int SlideshowSeconds { get; init; } = 5;

    /// <summary>Précision de la recherche en langage naturel (curseur sous le champ de recherche).</summary>
    public SearchPrecision SearchPrecision { get; init; } = SearchPrecision.Balanced;

    /// <summary>Réglages d'embeddings effectifs (serveur du modèle vision si demandé).</summary>
    public EmbeddingSettings EffectiveEmbedding => Embedding.Resolve(Vision);

    /// <summary>La recherche interprète la saisie comme une description en langage naturel.</summary>
    public bool NaturalLanguageSearch { get; init; } = true;

    /// <summary>Faire décrire les photos par l'IA pendant l'indexation.</summary>
    public bool DescribeWithAi { get; init; } = true;

    /// <summary>Indexation en une ou deux passes (2.4) ; sans effet si l'IA n'est pas demandée.</summary>
    public IndexingMode IndexingMode { get; init; } = IndexingMode.QuickThenAi;

    /// <summary>
    /// Photos traitées en même temps pendant une indexation sans IA (passe rapide, 2.5). 0 = automatique : la moitié
    /// des cœurs de l'ordinateur.
    /// </summary>
    public int QuickPassThreads { get; init; }

    /// <summary>La moitié des cœurs, au moins 1.</summary>
    public static int DefaultQuickPassThreads => Math.Max(1, Environment.ProcessorCount / 2);

    /// <summary><see cref="QuickPassThreads"/> ramené entre 1 et le nombre de cœurs.</summary>
    public int EffectiveQuickPassThreads =>
        QuickPassThreads <= 0 ? DefaultQuickPassThreads : Math.Clamp(QuickPassThreads, 1, Environment.ProcessorCount);

    /// <summary>Base d'indexation ouverte. Vide = base par défaut dans le dossier des données.</summary>
    public string DatabasePath { get; init; } = string.Empty;

    /// <summary>Bases ouvertes récemment, la plus récente en premier.</summary>
    public List<string> RecentDatabases { get; init; } = [];

    /// <summary>Renvoie des réglages où <paramref name="path"/> est la base ouverte et en tête des récentes.</summary>
    public AppSettings WithDatabase(string path, int maxRecent = 8) => this with
    {
        DatabasePath = path,
        RecentDatabases = [path, .. RecentDatabases.Where(p => !string.Equals(p, path, StringComparison.Ordinal)).Take(maxRecent - 1)],
    };

    /// <summary>Ancien réglage (un seul dossier), repris dans <see cref="EffectivePhotoFolders"/>.</summary>
    public string PhotoFolder { get; init; } = string.Empty;

    /// <summary>Ancien réglage : indexer aussi les sous-dossiers du dossier unique.</summary>
    public bool IncludeSubfolders { get; init; } = true;

    /// <summary>Surveiller les dossiers de photos et indexer automatiquement les photos ajoutées ou modifiées.</summary>
    public bool WatchFolders { get; init; }

    /// <summary>
    /// Après une indexation, garder un aperçu (1600 px) des photos de disques externes, pour les consulter
    /// quand le disque est débranché.
    /// </summary>
    public bool OfflinePreviews { get; init; } = true;

    /// <summary>Sites web : faire confirmer par le modèle d'IA local les liens probables entre une image du web et son original.</summary>
    public bool VerifyWebOriginalsWithAi { get; init; } = true;

    /// <summary>
    /// 2.10.2 : l'utilisateur ne veut pas qu'on lui propose de lire les images des photos dont la nature est inconnue
    /// (proposition faite au démarrage ; le menu Fichier › Déterminer la nature des photos reste disponible).
    /// </summary>
    public bool NatureAnalysisDeclined { get; init; }

    /// <summary>2.1 : empêcher la mise en veille de l'ordinateur pendant une tâche (indexation…). L'écran peut s'éteindre.</summary>
    public bool PreventSleepDuringTasks { get; init; } = true;

    /// <summary>2.1 : attente maximale (minutes) d'un serveur d'IA injoignable pendant une tâche, avant de le laisser de côté.</summary>
    public int ServerWaitMinutes { get; init; } = PhotoDeepView.Core.Vision.ResiliencePolicy.DefaultMaxServerWaitMinutes;

    /// <summary>2.2 : bandeau de la tâche en cours replié (une ligne).</summary>
    public bool TaskBannerCollapsed { get; init; }

    /// <summary>2.2 : zone « Dossiers de photos » repliée.</summary>
    public bool PhotoFoldersCollapsed { get; init; }

    /// <summary>2.2 : la liste n'est pas mise à jour au fil de l'indexation (bouton « N nouvelles images »).</summary>
    public bool FreezeResultsDuringIndexing { get; init; }

    /// <summary>2.11 : ordre de la liste principale (prise de vue par défaut).</summary>
    public PhotoDeepView.Core.Storage.ResultsOrder ResultsOrder { get; init; } = PhotoDeepView.Core.Storage.ResultsOrder.TakenDesc;

    /// <summary>2.11 : dossiers ignorés par l'indexation (nom seul). L'utilisateur peut vider ou compléter la liste.</summary>
    public List<string> ExcludedFolderNames { get; init; } = [.. PhotoDeepView.Core.Scanning.ScanRules.DefaultExcludedFolderNames];

    /// <summary>2.11 : ignorer les dossiers de logiciels (qui contiennent un .exe, une .dll…).</summary>
    public bool SkipSoftwareFolders { get; init; } = true;

    /// <summary>2.11 : images plus petites ignorées (côté le plus long, en pixels ; 0 : aucune limite).</summary>
    public int MinImageSide { get; init; } = PhotoDeepView.Core.Scanning.ScanRules.DefaultMinImageSide;

    /// <summary>Règles d'exclusion de l'indexation tirées de ces réglages.</summary>
    public PhotoDeepView.Core.Scanning.ScanRules ScanRules => new()
    {
        ExcludedFolderNames = ExcludedFolderNames.Select(n => n.Trim()).Where(n => n.Length > 0).ToList(),
        SkipSoftwareFolders = SkipSoftwareFolders,
        MinImageSide = Math.Clamp(MinImageSide, 0, 10_000),
    };

    /// <summary>2.6 : sauvegarde automatique du travail humain (un fichier JSON par jour, s'il a changé).</summary>
    public bool HumanWorkAutoBackup { get; init; } = true;

    /// <summary>2.6 : dossier des sauvegardes du travail humain ; vide = à côté de la base.</summary>
    public string HumanWorkBackupFolder { get; init; } = string.Empty;

    /// <summary>2.6 : jours passés dans la corbeille avant l'effacement définitif.</summary>
    public int TrashRetentionDays { get; init; } = 30;

    /// <summary>Délai de la corbeille borné entre 1 et 365 jours.</summary>
    public int EffectiveTrashRetentionDays => Math.Clamp(TrashRetentionDays, 1, 365);

    /// <summary>2.6 : file de priorités de la description par l'IA.</summary>
    public PhotoDeepView.Core.Background.PriorityQueue DescriptionPriority { get; init; } = new();

    /// <summary>2.6 : la file de priorités est appliquée (sinon : ordre habituel des dossiers).</summary>
    public bool DescriptionPriorityEnabled { get; init; } = true;

    /// <summary>2.6 : files de priorités enregistrées sous un nom.</summary>
    public List<PhotoDeepView.Core.Background.PriorityPreset> PriorityPresets { get; init; } = [];

    /// <summary>2.7 : correspondances d'emplacements déjà utilisées (ancien dossier → nouveau), proposées la fois suivante.</summary>
    public List<PhotoDeepView.Core.Backup.RootMapping> LocationMappings { get; init; } = [];

    /// <summary>File de priorités appliquée (vide si désactivée).</summary>
    public PhotoDeepView.Core.Background.PriorityQueue EffectiveDescriptionPriority =>
        DescriptionPriorityEnabled ? DescriptionPriority : PhotoDeepView.Core.Background.PriorityQueue.None;

    /// <summary>Attente bornée entre 1 minute et 24 heures.</summary>
    public TimeSpan EffectiveServerWait => TimeSpan.FromMinutes(Math.Clamp(ServerWaitMinutes, 1, 24 * 60));

    /// <summary>2.12 : dossier des modèles intégrés ; vide = dans le dossier des données de l'application.</summary>
    public string EmbeddedModelsFolder { get; init; } = string.Empty;

    /// <summary>
    /// Réglages avec ce modèle intégré, pour les photos ou pour la recherche selon son genre. Si la recherche utilisait le même
    /// serveur que le modèle vision, elle garde ce serveur quand le modèle vision change.
    /// </summary>
    public AppSettings WithEmbeddedModel(PhotoDeepView.Core.Embedded.EmbeddedModel model)
    {
        if (model.Kind == PhotoDeepView.Core.Embedded.EmbeddedModelKind.Embedding)
        {
            return this with { Embedding = Embedding with { SameServerAsVision = false, Provider = VisionProvider.Embedded, Model = model.Id } };
        }
        var embedding = Embedding.SameServerAsVision && Embedding.Enabled && Vision.Provider != VisionProvider.Embedded
            ? Embedding.Resolve(Vision) with { SameServerAsVision = false }
            : Embedding;
        return this with { Vision = Vision with { Provider = VisionProvider.Embedded, Model = model.Id }, Embedding = embedding };
    }

    /// <summary>2.12 : la proposition d'installer un modèle intégré, au premier lancement, a déjà été faite.</summary>
    public bool EmbeddedModelProposed { get; init; }

    /// <summary>Consignes données au modèle pour les textes de publication (ton, exposition, mots-dièse à inclure…).</summary>
    public string PublishInstructions { get; init; } = string.Empty;

    /// <summary>Langue des textes de publication ; vide = celle des descriptions.</summary>
    public string PublishLanguage { get; init; } = string.Empty;

    /// <summary>Consignes données au modèle pour proposer l'ordre d'une exposition.</summary>
    public string ExhibitionInstructions { get; init; } = string.Empty;

    /// <summary>Dossiers de photos à indexer, chacun avec son option « sous-dossiers ».</summary>
    public List<PhotoFolderSetting> PhotoFolders { get; init; } = [];

    /// <summary>Dossiers à indexer : la liste, ou à défaut l'ancien dossier unique.</summary>
    public IReadOnlyList<PhotoFolderSetting> EffectivePhotoFolders =>
        PhotoFolders.Count > 0 ? PhotoFolders
        : string.IsNullOrWhiteSpace(PhotoFolder) ? [] : [new PhotoFolderSetting(PhotoFolder, IncludeSubfolders)];

    /// <summary>
    /// Serveurs d'IA supplémentaires sur le réseau local : les tâches de fond (indexation, analyse détaillée,
    /// nouvelle description) se répartissent entre le serveur principal et ceux-ci, une photo à la fois par serveur.
    /// </summary>
    public List<VisionServer> ExtraVisionServers { get; init; } = [];

    /// <summary>
    /// Réglages de chaque serveur utilisé par les tâches de fond : le principal, puis les supplémentaires activés.
    /// Langue, prompts et taille d'image sont ceux du serveur principal.
    /// </summary>
    public IReadOnlyList<VisionSettings> BackgroundVisionServers =>
        [Vision, .. ExtraVisionServers.Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Model)).Select(s => s.Apply(Vision))];
    public string LightroomFolder { get; init; } = string.Empty;

    /// <summary>Correspondances de disques entre systèmes, ex. « D:\Photos » → « /Volumes/Photos ».</summary>
    public Dictionary<string, string> LightroomPathMappings { get; init; } = [];

    /// <summary>Langues d'interface disponibles (code, nom affiché).</summary>
    public static IReadOnlyList<(string Code, string Name)> AvailableUiLanguages { get; } =
        [("", "Langue du système / System language"), ("fr", "Français"), ("en", "English")];
}

/// <summary>Un dossier de photos à indexer.</summary>
public sealed record PhotoFolderSetting(string Path, bool IncludeSubfolders = true);

/// <summary>Un serveur d'IA supplémentaire (Ollama ou compatible OpenAI) et son modèle.</summary>
public sealed record VisionServer
{
    public VisionProvider Provider { get; init; } = VisionProvider.OpenAiCompatible;
    public Uri Endpoint { get; init; } = new("http://192.168.1.2:1234");
    public string Model { get; init; } = string.Empty;
    public string? ApiKey { get; init; }
    public bool Enabled { get; init; } = true;

    /// <summary>Réglages du serveur principal, avec l'adresse, le type et le modèle de ce serveur.</summary>
    public VisionSettings Apply(VisionSettings main) =>
        main with { Provider = Provider, Endpoint = Endpoint, Model = Model, ApiKey = ApiKey };
}

/// <summary>Déroulement de l'indexation avec IA (2.4).</summary>
public enum IndexingMode
{
    /// <summary>Une seule passe : chaque photo est indexée puis décrite avant la suivante.</summary>
    OnePass = 0,

    /// <summary>Passe rapide sans IA sur toutes les photos (métadonnées, empreintes, visages, Lightroom), puis l'IA.</summary>
    QuickThenAi = 1,

    /// <summary>Passe rapide seulement : l'IA est lancée plus tard (Fichier › Décrire les photos sans description).</summary>
    QuickOnly = 2,
}
