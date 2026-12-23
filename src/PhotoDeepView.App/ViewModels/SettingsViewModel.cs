using PhotoDeepView.Core.Localization;
using PhotoDeepView.App.Resources;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

public sealed record LanguageOption(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Fenêtre « Paramètres » : copie modifiable des réglages, appliquée seulement à l'enregistrement.</summary>
public partial class SettingsViewModel : ViewModelBase
{
    private static readonly HttpClient Http = PhotoDeepView.Core.Platform.HttpClients.Create(TimeSpan.FromSeconds(10));

    /// <summary>Le premier appel peut charger le modèle en mémoire : délai plus long pour le test.</summary>
    private static readonly HttpClient SlowHttp = PhotoDeepView.Core.Platform.HttpClients.Create(TimeSpan.FromMinutes(2));
    private readonly AppSettings _original;

    public SettingsViewModel(AppSettings settings, string dataFolder, string databasePath, IReadOnlyList<string>? exclusions = null)
    {
        foreach (var path in exclusions ?? []) Exclusions.Add(path);
        _initialExclusions = [.. Exclusions];
        _original = settings;
        DataFolder = dataFolder;
        DatabasePath = databasePath;
        Provider = settings.Vision.Provider;
        Endpoint = settings.Vision.Endpoint.ToString();
        Model = settings.Vision.Model;
        ApiKey = settings.Vision.ApiKey ?? string.Empty;
        DescriptionLanguage = DescriptionLanguages.FirstOrDefault(l => l.Code == settings.Vision.Language)
            ?? new LanguageOption(settings.Vision.Language, settings.Vision.Language);
        UiLanguage = UiLanguages.FirstOrDefault(l => l.Code == settings.UiLanguage) ?? UiLanguages[0];
        DescriptionPrompt = string.IsNullOrWhiteSpace(settings.Vision.DescriptionPrompt)
            ? PromptBuilder.Default(DescriptionLanguage.Code)
            : settings.Vision.DescriptionPrompt;
        ChatPrompt = string.IsNullOrWhiteSpace(settings.Vision.ChatPrompt) ? PhotoChatSession.DefaultChatPrompt : settings.Vision.ChatPrompt;
        ElementsPrompt = string.IsNullOrWhiteSpace(settings.Vision.ElementsPrompt) ? ContentAnalyzer.DefaultPrompt : settings.Vision.ElementsPrompt;
        ShowThumbnails = settings.ShowThumbnails;
        ThumbnailSize = settings.ThumbnailSize;
        LightroomFolder = settings.LightroomFolder;
        AvailableModels.Add(Model);
        RerankWithAi = settings.RerankWithAi;
        InterpretQueryWithAi = settings.InterpretQueryWithAi;
        RerankVisually = settings.RerankVisually;
        AnalyzeContentDuringIndexing = settings.AnalyzeContentDuringIndexing;
        DetectFacesDuringIndexing = settings.DetectFacesDuringIndexing;
        PreventSleepDuringTasks = settings.PreventSleepDuringTasks;
        ServerWaitMinutes = Math.Clamp(settings.ServerWaitMinutes, MinServerWaitMinutes, MaxServerWaitMinutes);
        QuickPassThreads = settings.EffectiveQuickPassThreads;
        ExcludedFolderNamesText = string.Join(Environment.NewLine, settings.ExcludedFolderNames);
        SkipSoftwareFolders = settings.SkipSoftwareFolders;
        MinImageSide = Math.Clamp(settings.MinImageSide, 0, MaxMinImageSide);
        ImageMaxSide = settings.Vision.EffectiveImageMaxSide;
        foreach (var server in settings.ExtraVisionServers) ExtraServers.Add(new VisionServerItem(server));
        var embedding = settings.Embedding;
        EmbeddingSameServer = embedding.SameServerAsVision;
        EmbeddingProvider = embedding.Provider;
        EmbeddingEndpoint = embedding.Endpoint.ToString();
        EmbeddingApiKey = embedding.ApiKey ?? string.Empty;
        AvailableEmbeddingModels.Add(Strings.EmbeddingDisabled);
        if (embedding.Enabled) AvailableEmbeddingModels.Add(embedding.Model);
        EmbeddingModel = embedding.Enabled ? embedding.Model : Strings.EmbeddingDisabled;
        Mappings = string.Join(Environment.NewLine, settings.LightroomPathMappings.Select(kv => $"{kv.Key} => {kv.Value}"));
        _providerInitialized = true;
    }

    private readonly bool _providerInitialized;

    public string DataFolder { get; }
    public string DatabasePath { get; }
    public IReadOnlyList<VisionProvider> Providers { get; } = Enum.GetValues<VisionProvider>();

    public IReadOnlyList<LanguageOption> UiLanguages { get; } =
        AppSettings.AvailableUiLanguages.Select(l => new LanguageOption(l.Code, l.Name)).ToList();

    /// <summary>Langues proposées pour les descriptions (le modèle doit savoir écrire dans la langue choisie).</summary>
    public IReadOnlyList<LanguageOption> DescriptionLanguages => TextLanguages;

    /// <summary>Langues proposées pour les textes écrits par le modèle (descriptions, textes de publication).</summary>
    public static IReadOnlyList<LanguageOption> TextLanguages { get; } =
    [
        new("fr", "Français"), new("en", "English"), new("de", "Deutsch"), new("es", "Español"),
        new("it", "Italiano"), new("pt", "Português"), new("nl", "Nederlands"),
    ];

    public ObservableCollection<string> AvailableModels { get; } = [];

    /// <summary>Modèles proposés pour les embeddings : « Désactivée » puis les modèles du serveur.</summary>
    public ObservableCollection<string> AvailableEmbeddingModels { get; } = [];

    [ObservableProperty] public partial string? EmbeddingModel { get; set; }

    /// <summary>Le modèle d'embeddings est servi par le même serveur que le modèle vision.</summary>
    [ObservableProperty] public partial bool EmbeddingSameServer { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmbeddingServer))]
    public partial VisionProvider EmbeddingProvider { get; set; }

    /// <summary>Le modèle d'embeddings est sur un serveur (adresse et clé à indiquer), pas dans PhotoDeepView.</summary>
    public bool IsEmbeddingServer => EmbeddingProvider != VisionProvider.Embedded;
    [ObservableProperty] public partial string EmbeddingEndpoint { get; set; } = string.Empty;
    [ObservableProperty] public partial string EmbeddingApiKey { get; set; } = string.Empty;
    [ObservableProperty] public partial string EmbeddingStatus { get; set; } = string.Empty;
    [ObservableProperty] public partial bool RerankWithAi { get; set; }
    [ObservableProperty] public partial bool InterpretQueryWithAi { get; set; }
    [ObservableProperty] public partial bool RerankVisually { get; set; }

    /// <summary>Serveurs d'IA supplémentaires, pour traiter les photos en parallèle.</summary>
    public ObservableCollection<VisionServerItem> ExtraServers { get; } = [];

    [RelayCommand]
    private void AddExtraServer() => ExtraServers.Add(new VisionServerItem(new VisionServer
    {
        // Le modèle intégré n'est pas un serveur : il ne peut être que le modèle principal.
        Provider = IsEmbeddedProvider ? VisionProvider.OpenAiCompatible : Provider,
        Endpoint = new Uri(Provider == VisionProvider.Ollama ? "http://192.168.1.2:11434" : "http://192.168.1.2:1234"),
        Model = IsEmbeddedProvider ? string.Empty : Model ?? string.Empty,
    }));

    [RelayCommand]
    private void RemoveExtraServer(VisionServerItem? item)
    {
        if (item is not null) ExtraServers.Remove(item);
    }

    /// <summary>Analyse détaillée du contenu pendant l'indexation.</summary>
    [ObservableProperty] public partial bool AnalyzeContentDuringIndexing { get; set; }
    [ObservableProperty] public partial bool DetectFacesDuringIndexing { get; set; }

    /// <summary>2.1 : pas de mise en veille pendant une tâche.</summary>
    [ObservableProperty] public partial bool PreventSleepDuringTasks { get; set; }

    /// <summary>2.1 : attente maximale d'un serveur d'IA injoignable (minutes).</summary>
    [ObservableProperty] public partial decimal ServerWaitMinutes { get; set; }

    /// <summary>Photos traitées en même temps sans IA (2.5) ; la moitié des cœurs par défaut.</summary>
    [ObservableProperty] public partial decimal QuickPassThreads { get; set; } = AppSettings.DefaultQuickPassThreads;

    public decimal MaxQuickPassThreads => Environment.ProcessorCount;

    public string QuickPassThreadsHelp => Core.Localization.L.F(
        "Pendant la passe rapide (et toute indexation sans IA), PhotoDeepView traite plusieurs photos en même temps. Cet ordinateur a {0} cœurs ; par défaut, la moitié ({1}). Plus de cœurs = plus rapide, mais l'ordinateur reste moins disponible pour autre chose. La description par l'IA n'est pas concernée.",
        Environment.ProcessorCount, AppSettings.DefaultQuickPassThreads);

    public decimal MinServerWaitMinutes => 1;
    public decimal MaxServerWaitMinutes => 24 * 60;

    /// <summary>Côté long de l'image envoyée au modèle, en pixels.</summary>
    [ObservableProperty] public partial decimal? ImageMaxSide { get; set; } = VisionSettings.DefaultImageMaxSide;

    public int MinImageMaxSide => VisionSettings.MinImageMaxSide;
    public int MaxImageMaxSide => VisionSettings.MaxImageMaxSide;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshEmbeddingModelsCommand), nameof(TestEmbeddingCommand))]
    public partial bool IsTestingEmbedding { get; set; }

    private bool CanTestEmbedding() => !IsTestingEmbedding;

    /// <summary>Liste les modèles d'embeddings du serveur choisi (LM Studio : seulement ceux de type « embeddings »).</summary>
    [RelayCommand(CanExecute = nameof(CanTestEmbedding))]
    private async Task RefreshEmbeddingModelsAsync()
    {
        if (!TryBuildEmbedding(out var embedding, requireModel: false)) return;
        IsTestingEmbedding = true;
        EmbeddingStatus = L.T("Connexion…");
        try
        {
            var list = await EmbeddingServerProbe.ListModelsAsync(Http, embedding);
            var current = EmbeddingModel;
            AvailableEmbeddingModels.Clear();
            AvailableEmbeddingModels.Add(Strings.EmbeddingDisabled);
            foreach (var m in list.Models) AvailableEmbeddingModels.Add(m);
            if (list.Models.Count == 0 && embedding.Provider == VisionProvider.Embedded)
            {
                EmbeddingStatus = L.T("Aucun modèle de recherche intégré n'est installé : voir Fichier › Modèles d'IA intégrés.");
            }
            else if (list.Models.Count == 0)
            {
                EmbeddingStatus = L.T("Aucun modèle sur ce serveur. Téléchargez un modèle d'embeddings (LM Studio : bge-m3 ; Ollama : ollama pull bge-m3).");
            }
            else
            {
                EmbeddingStatus = L.F("{0} modèle(s) sur le serveur, dont {1} reconnu(s) comme modèle(s) d'embeddings, ", list.Models.Count, list.Recognized.Count)
                                + L.T("placé(s) en tête. Les autres sont aussi proposés : choisissez-en un, ou tapez son nom exact, puis cliquez sur « Tester ».");
            }
            if (current is not null && current != Strings.EmbeddingDisabled && !list.Models.Contains(current))
            {
                EmbeddingStatus = L.F("Le modèle « {0} » est introuvable sur ce serveur ({1}). ", current, embedding.ServerName) + EmbeddingStatus;
            }
            EmbeddingModel = current ?? Strings.EmbeddingDisabled;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            EmbeddingStatus = L.F("Échec de la connexion à {0} : {1}", embedding.ServerName, ex.Message);
            if (EmbeddingModel is not null && !AvailableEmbeddingModels.Contains(EmbeddingModel)) AvailableEmbeddingModels.Add(EmbeddingModel);
        }
        finally
        {
            IsTestingEmbedding = false;
        }
    }

    /// <summary>Envoie une phrase au modèle choisi pour vérifier qu'il calcule bien des embeddings.</summary>
    [RelayCommand(CanExecute = nameof(CanTestEmbedding))]
    private async Task TestEmbeddingAsync()
    {
        if (!TryBuildEmbedding(out var embedding, requireModel: true)) return;
        IsTestingEmbedding = true;
        EmbeddingStatus = L.F("Test de « {0} »…", embedding.Model);
        try
        {
            var (size, loaded) = await EmbeddingServerProbe.TestAsync(SlowHttp, embedding);
            EmbeddingStatus = (loaded ? L.F("Le modèle « {0} » n'était pas chargé : l'application a demandé à LM Studio de le charger. ", embedding.Model) : "")
                + L.F("Le modèle « {0} » fonctionne (vecteurs de {1} nombres). La recherche en langage naturel peut l'utiliser.", embedding.Model, size);
            if (!EmbeddingServerProbe.LooksMultilingual(embedding.Model))
            {
                EmbeddingStatus += L.T(" Attention : ce modèle semble entraîné surtout sur l'anglais et risque de mal comprendre les descriptions ")
                                 + L.T("en français. Préférez un modèle multilingue comme bge-m3 (LM Studio : text-embedding-bge-m3 ; Ollama : ollama pull bge-m3).");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            EmbeddingStatus = L.F("Le modèle « {0} » ne fonctionne pas sur {1} : {2}. ", embedding.Model, embedding.ServerName, ex.Message)
                            + L.T("Vérifiez qu'il est téléchargé et que c'est bien un modèle d'embeddings (pas un modèle de chat).");
        }
        finally
        {
            IsTestingEmbedding = false;
        }
    }

    /// <summary>Réglages d'embeddings saisis, avec le serveur du modèle vision si « même serveur ».</summary>
    private bool TryBuildEmbedding(out EmbeddingSettings embedding, bool requireModel)
    {
        embedding = _original.Embedding;
        Error = string.Empty;
        var model = EmbeddingModel is null || EmbeddingModel == Strings.EmbeddingDisabled ? string.Empty : EmbeddingModel.Trim();
        var endpoint = _original.Embedding.Endpoint;
        if (!EmbeddingSameServer
            && (!Uri.TryCreate(EmbeddingEndpoint.Trim(), UriKind.Absolute, out endpoint!) || (endpoint.Scheme != "http" && endpoint.Scheme != "https")))
        {
            EmbeddingStatus = L.T("Adresse du serveur d'embeddings non valide (ex. http://localhost:1234).");
            return false;
        }
        if (requireModel && model.Length == 0)
        {
            EmbeddingStatus = L.T("Choisissez d'abord un modèle dans la liste.");
            return false;
        }
        embedding = _original.Embedding with
        {
            SameServerAsVision = EmbeddingSameServer,
            Provider = EmbeddingProvider,
            Endpoint = endpoint,
            ApiKey = string.IsNullOrWhiteSpace(EmbeddingApiKey) ? null : EmbeddingApiKey.Trim(),
            Model = model,
        };
        if (!EmbeddingSameServer)
        {
            return true;
        }
        if (!TryBuildVision(out var vision))
        {
            EmbeddingStatus = Error;
            return false;
        }
        embedding = embedding.Resolve(vision);
        return true;
    }

    partial void OnEmbeddingProviderChanged(VisionProvider value)
    {
        if (!_providerInitialized) return;
        // Port par défaut du type choisi, si l'adresse était celle par défaut de l'autre type.
        if (value == VisionProvider.Ollama && EmbeddingEndpoint.Contains(":1234", StringComparison.Ordinal))
            EmbeddingEndpoint = EmbeddingEndpoint.Replace(":1234", ":11434", StringComparison.Ordinal);
        else if (value == VisionProvider.OpenAiCompatible && EmbeddingEndpoint.Contains(":11434", StringComparison.Ordinal))
            EmbeddingEndpoint = EmbeddingEndpoint.Replace(":11434", ":1234", StringComparison.Ordinal);
    }

    /// <summary>Fichiers à ne plus indexer (base ouverte). Les changements ne sont appliqués qu'à l'enregistrement.</summary>
    public ObservableCollection<string> Exclusions { get; } = [];

    // --- 2.11 : règles d'indexation (dossiers ignorés, dossiers de logiciels, images trop petites) ---

    /// <summary>Dossiers ignorés, un nom par ligne.</summary>
    [ObservableProperty] public partial string ExcludedFolderNamesText { get; set; } = string.Empty;

    [ObservableProperty] public partial bool SkipSoftwareFolders { get; set; } = true;

    /// <summary>Côté le plus long minimal, en pixels (0 : aucune limite).</summary>
    [ObservableProperty] public partial decimal MinImageSide { get; set; } = Core.Scanning.ScanRules.DefaultMinImageSide;

    public const int MaxMinImageSide = 5000;

    /// <summary>Après l'enregistrement, chercher les photos déjà indexées que ces règles écartent.</summary>
    [ObservableProperty] public partial bool CleanupAfterSave { get; set; }

    /// <summary>Remet la liste des dossiers ignorés par défaut.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private void ResetExcludedFolders() =>
        ExcludedFolderNamesText = string.Join(Environment.NewLine, Core.Scanning.ScanRules.DefaultExcludedFolderNames);

    /// <summary>Noms saisis, nettoyés (lignes vides et doublons retirés).</summary>
    internal List<string> ParsedExcludedFolderNames() => ExcludedFolderNamesText
        .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private readonly HashSet<string> _initialExclusions;

    public IReadOnlyCollection<string> AddedExclusions => Exclusions.Except(_initialExclusions, StringComparer.OrdinalIgnoreCase).ToList();
    public IReadOnlyCollection<string> RemovedExclusions => _initialExclusions.Except(Exclusions, StringComparer.OrdinalIgnoreCase).ToList();

    public void RemoveExclusions(IEnumerable<string> paths)
    {
        foreach (var p in paths.ToList()) Exclusions.Remove(p);
    }

    public void AddExclusions(IEnumerable<string> paths)
    {
        foreach (var p in paths)
        {
            if (!Exclusions.Contains(p, StringComparer.OrdinalIgnoreCase)) Exclusions.Add(p);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmbeddedProvider), nameof(IsServerProvider))]
    public partial VisionProvider Provider { get; set; }

    /// <summary>2.12 : le modèle tourne dans PhotoDeepView : ni adresse ni clé.</summary>
    public bool IsEmbeddedProvider => Provider == VisionProvider.Embedded;
    public bool IsServerProvider => !IsEmbeddedProvider;

    /// <summary>Modèle choisi pour un serveur, et modèle intégré choisi : gardés quand on passe de l'un à l'autre.</summary>
    private string? _serverModel, _embeddedModel;

    /// <summary>Choisit un modèle intégré (fenêtre des modèles) ; appliqué à l'enregistrement, comme le reste.</summary>
    public void UseEmbeddedModel(Core.Embedded.EmbeddedModel model)
    {
        if (model.Kind == Core.Embedded.EmbeddedModelKind.Embedding)
        {
            EmbeddingSameServer = false;
            EmbeddingProvider = VisionProvider.Embedded;
            if (!AvailableEmbeddingModels.Contains(model.Id)) AvailableEmbeddingModels.Add(model.Id);
            EmbeddingModel = model.Id;
            return;
        }
        Provider = VisionProvider.Embedded;
        if (!AvailableModels.Contains(model.Id)) AvailableModels.Add(model.Id);
        Model = model.Id;
    }
    [ObservableProperty] public partial string Endpoint { get; set; }
    [ObservableProperty] public partial string? Model { get; set; }
    [ObservableProperty] public partial string ApiKey { get; set; }
    [ObservableProperty] public partial LanguageOption DescriptionLanguage { get; set; }
    [ObservableProperty] public partial LanguageOption UiLanguage { get; set; }

    /// <summary>Consigne de description modifiable (Paramètres › Prompts).</summary>
    [ObservableProperty] public partial string DescriptionPrompt { get; set; } = string.Empty;

    /// <summary>Consigne du chat modifiable ; la règle « hors sujet » est ajoutée à l'envoi.</summary>
    [ObservableProperty] public partial string ChatPrompt { get; set; } = string.Empty;

    /// <summary>Consigne de l'analyse détaillée modifiable ; le format JSON et les catégories sont ajoutés à l'envoi.</summary>
    [ObservableProperty] public partial string ElementsPrompt { get; set; } = string.Empty;

    /// <summary>La consigne par défaut suit la langue choisie, tant que l'utilisateur ne l'a pas modifiée.</summary>
    partial void OnDescriptionLanguageChanged(LanguageOption oldValue, LanguageOption newValue)
    {
        if (oldValue is not null && newValue is not null && IsDefaultDescriptionPrompt(DescriptionPrompt, oldValue.Code))
        {
            DescriptionPrompt = PromptBuilder.Default(newValue.Code);
        }
    }

    private static bool IsDefaultDescriptionPrompt(string? text, string language) =>
        string.IsNullOrWhiteSpace(text) || text.Trim() == PromptBuilder.Default(language);

    /// <summary>Remet la consigne de description par défaut (dans la langue choisie).</summary>
    [RelayCommand]
    private void ResetDescriptionPrompt() => DescriptionPrompt = PromptBuilder.Default(DescriptionLanguage.Code);

    /// <summary>Remet la consigne du chat par défaut.</summary>
    [RelayCommand]
    private void ResetChatPrompt() => ChatPrompt = PhotoChatSession.DefaultChatPrompt;

    /// <summary>Remet la consigne de l'analyse détaillée par défaut.</summary>
    [RelayCommand]
    private void ResetElementsPrompt() => ElementsPrompt = ContentAnalyzer.DefaultPrompt;
    [ObservableProperty] public partial bool ShowThumbnails { get; set; }
    [ObservableProperty] public partial int ThumbnailSize { get; set; }
    [ObservableProperty] public partial string LightroomFolder { get; set; }
    [ObservableProperty] public partial string Mappings { get; set; }
    [ObservableProperty] public partial string ConnectionStatus { get; set; } = string.Empty;
    [ObservableProperty] public partial string Error { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshModelsCommand))]
    public partial bool IsTesting { get; set; }

    partial void OnProviderChanged(VisionProvider oldValue, VisionProvider newValue)
    {
        if (!_providerInitialized || oldValue == newValue) return;
        if (newValue == VisionProvider.Embedded || oldValue == VisionProvider.Embedded)
        {
            if (newValue == VisionProvider.Embedded)
            {
                _serverModel = Model;
                KeepEmbeddingServer(oldValue);
            }
            else
            {
                _embeddedModel = Model;
            }
            Model = newValue == VisionProvider.Embedded ? _embeddedModel : _serverModel;
            AvailableModels.Clear();
            if (Model is { Length: > 0 } kept) AvailableModels.Add(kept);
            if (RefreshModelsCommand.CanExecute(null)) RefreshModelsCommand.Execute(null);
        }
        SwapDefaultPort(newValue);
    }

    /// <summary>
    /// Le modèle de recherche était servi par le même serveur que le modèle vision : il y reste, sinon la recherche en langage
    /// naturel chercherait dans PhotoDeepView un modèle qui n'y est pas.
    /// </summary>
    private void KeepEmbeddingServer(VisionProvider server)
    {
        if (!EmbeddingSameServer || EmbeddingModel is not { Length: > 0 } model || model == Strings.EmbeddingDisabled) return;
        EmbeddingSameServer = false;
        EmbeddingProvider = server;
        EmbeddingEndpoint = Endpoint;
        EmbeddingApiKey = ApiKey;
        EmbeddingModel = model;
    }

    private void SwapDefaultPort(VisionProvider value)
    {
        if (value == VisionProvider.Embedded) return;
        // Port par défaut du type de serveur choisi, si l'adresse était encore celle par défaut de l'autre.
        if (Endpoint.Contains(":11434", StringComparison.Ordinal) || Endpoint.Contains(":1234", StringComparison.Ordinal))
        {
            Endpoint = Endpoint.Replace(value == VisionProvider.Ollama ? ":1234" : ":11434",
                value == VisionProvider.Ollama ? ":11434" : ":1234", StringComparison.Ordinal);
        }
    }

    private bool CanTest() => !IsTesting;

    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task RefreshModelsAsync()
    {
        if (!TryBuildVision(out var vision))
        {
            return;
        }
        IsTesting = true;
        ConnectionStatus = L.T("Connexion…");
        try
        {
            var models = await VisionServerProbe.ListModelsAsync(Http, vision);
            var current = Model;
            AvailableModels.Clear();
            foreach (var m in models) AvailableModels.Add(m);
            if (IsEmbeddedProvider)
            {
                Model = current is not null && models.Contains(current) ? current : models.FirstOrDefault();
                ConnectionStatus = models.Count == 0
                    ? L.T("Aucun modèle intégré n'est installé. Cliquez sur « Modèles intégrés… » pour en télécharger un.")
                    : L.F("{0} modèle(s) intégré(s) installé(s) sur cet ordinateur.", models.Count);
            }
            else if (models.Count == 0)
            {
                ConnectionStatus = L.T("Connecté, mais aucun modèle n'est installé sur ce serveur.");
                Model = null;
            }
            else
            {
                Model = current is not null && models.Contains(current) ? current : models[0];
                ConnectionStatus = L.F("Connecté. {0} modèle(s) disponible(s).", models.Count);

            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            ConnectionStatus = L.F("Échec de la connexion : {0}", ex.Message);
            // On garde le modèle actuel dans la liste pour ne pas le perdre.
            if (Model is not null && !AvailableModels.Contains(Model)) AvailableModels.Add(Model);
        }
        finally
        {
            IsTesting = false;
        }
    }

    private bool TryBuildVision(out VisionSettings vision)
    {
        vision = _original.Vision;
        Error = string.Empty;
        if (!Uri.TryCreate(Endpoint.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            Error = L.T("Adresse du serveur non valide (ex. http://localhost:11434).");
            return false;
        }
        vision = _original.Vision with
        {
            Provider = Provider,
            Endpoint = uri,
            Model = Model?.Trim() ?? string.Empty,
            ApiKey = string.IsNullOrWhiteSpace(ApiKey) ? null : ApiKey.Trim(),
            Language = DescriptionLanguage.Code,
            // Consigne par défaut = null : elle suivra la langue et les améliorations des versions suivantes.
            DescriptionPrompt = IsDefaultDescriptionPrompt(DescriptionPrompt, DescriptionLanguage.Code) ? null : DescriptionPrompt.Trim(),
            ChatPrompt = string.IsNullOrWhiteSpace(ChatPrompt) || ChatPrompt.Trim() == PhotoChatSession.DefaultChatPrompt ? null : ChatPrompt.Trim(),
            // Consigne par défaut = null : elle profitera des améliorations des versions suivantes.
            ElementsPrompt = string.IsNullOrWhiteSpace(ElementsPrompt) || ElementsPrompt.Trim() == ContentAnalyzer.DefaultPrompt.Trim() ? null : ElementsPrompt.Trim(),
            ImageMaxSide = Math.Clamp((int)(ImageMaxSide ?? VisionSettings.DefaultImageMaxSide), VisionSettings.MinImageMaxSide, VisionSettings.MaxImageMaxSide),
        };
        return true;
    }

    /// <summary>Les réglages à enregistrer, ou null si un champ n'est pas valide (le message est dans <see cref="Error"/>).</summary>
    /// <summary>
    /// Réglages actuels de l'application au moment d'enregistrer. Ils peuvent avoir changé pendant que la
    /// fenêtre était ouverte (dossiers, aperçus, taille des vignettes…) : on part d'eux, pas de la copie
    /// prise à l'ouverture, pour ne pas annuler ces changements.
    /// </summary>
    public Func<AppSettings>? CurrentSettings { get; init; }

    public AppSettings? BuildResult()
    {
        if (!TryBuildVision(out var vision))
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(vision.Model))
        {
            Error = L.T("Choisissez un modèle dans la liste (cliquez sur « Actualiser la liste »).");
            return null;
        }

        var mappings = new Dictionary<string, string>();
        foreach (var line in Mappings.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split("=>", 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            {
                Error = L.F("Correspondance non comprise : « {0} ». Format : D:\\Photos => /Volumes/Photos", line);
                return null;
            }
            mappings[parts[0]] = parts[1];
        }

        if (!TryBuildEmbedding(out _, requireModel: false))
        {
            Error = EmbeddingStatus;
            return null;
        }
        var model = EmbeddingModel is null || EmbeddingModel == Strings.EmbeddingDisabled ? string.Empty : EmbeddingModel.Trim();
        var embedding = _original.Embedding with
        {
            SameServerAsVision = EmbeddingSameServer,
            Provider = EmbeddingProvider,
            Endpoint = EmbeddingSameServer || !Uri.TryCreate(EmbeddingEndpoint.Trim(), UriKind.Absolute, out var e) ? _original.Embedding.Endpoint : e,
            ApiKey = string.IsNullOrWhiteSpace(EmbeddingApiKey) ? null : EmbeddingApiKey.Trim(),
            Model = model,
        };

        var extra = new List<VisionServer>();
        foreach (var item in ExtraServers)
        {
            if (item.ToServer() is not { } server)
            {
                Error = L.F("Adresse de serveur supplémentaire non valide : {0}", item.Endpoint);
                return null;
            }
            extra.Add(server);
        }

        return (CurrentSettings?.Invoke() ?? _original) with
        {
            Vision = vision,
            ExtraVisionServers = extra,
            Embedding = embedding,
            RerankWithAi = RerankWithAi,
            InterpretQueryWithAi = InterpretQueryWithAi,
            RerankVisually = RerankVisually,
            AnalyzeContentDuringIndexing = AnalyzeContentDuringIndexing,
            DetectFacesDuringIndexing = DetectFacesDuringIndexing,
            PreventSleepDuringTasks = PreventSleepDuringTasks,
            ServerWaitMinutes = (int)Math.Clamp(ServerWaitMinutes, MinServerWaitMinutes, MaxServerWaitMinutes),
            // Valeur toujours enregistrée telle quelle : « 0 = défaut » changeait de sens d'une machine à l'autre.
            QuickPassThreads = (int)Math.Clamp(QuickPassThreads, 1, MaxQuickPassThreads),
            ExcludedFolderNames = ParsedExcludedFolderNames(),
            SkipSoftwareFolders = SkipSoftwareFolders,
            MinImageSide = (int)Math.Clamp(MinImageSide, 0, MaxMinImageSide),
            UiLanguage = UiLanguage.Code,
            ShowThumbnails = ShowThumbnails,
            ThumbnailSize = Math.Clamp(ThumbnailSize, 32, 160),
            LightroomFolder = LightroomFolder.Trim(),
            LightroomPathMappings = mappings,
        };
    }
}
