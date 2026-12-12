using PhotoDeepView.App.Resources;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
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
        ShowThumbnails = settings.ShowThumbnails;
        ThumbnailSize = settings.ThumbnailSize;
        LightroomFolder = settings.LightroomFolder;
        AvailableModels.Add(Model);
        EmbeddingModel = string.IsNullOrWhiteSpace(settings.Vision.EmbeddingModel) ? Strings.EmbeddingDisabled : settings.Vision.EmbeddingModel;
        AvailableEmbeddingModels.Add(Strings.EmbeddingDisabled);
        if (EmbeddingModel != Strings.EmbeddingDisabled) AvailableEmbeddingModels.Add(EmbeddingModel);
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
    public IReadOnlyList<LanguageOption> DescriptionLanguages { get; } =
    [
        new("fr", "Français"), new("en", "English"), new("de", "Deutsch"), new("es", "Español"),
        new("it", "Italiano"), new("pt", "Português"), new("nl", "Nederlands"),
    ];

    public ObservableCollection<string> AvailableModels { get; } = [];

    /// <summary>Modèles proposés pour les embeddings : « Désactivée » puis les modèles du serveur.</summary>
    public ObservableCollection<string> AvailableEmbeddingModels { get; } = [];

    [ObservableProperty] public partial string? EmbeddingModel { get; set; }

    /// <summary>Fichiers à ne plus indexer (base ouverte). Les changements ne sont appliqués qu'à l'enregistrement.</summary>
    public ObservableCollection<string> Exclusions { get; } = [];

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

    [ObservableProperty] public partial VisionProvider Provider { get; set; }
    [ObservableProperty] public partial string Endpoint { get; set; }
    [ObservableProperty] public partial string? Model { get; set; }
    [ObservableProperty] public partial string ApiKey { get; set; }
    [ObservableProperty] public partial LanguageOption DescriptionLanguage { get; set; }
    [ObservableProperty] public partial LanguageOption UiLanguage { get; set; }
    [ObservableProperty] public partial bool ShowThumbnails { get; set; }
    [ObservableProperty] public partial int ThumbnailSize { get; set; }
    [ObservableProperty] public partial string LightroomFolder { get; set; }
    [ObservableProperty] public partial string Mappings { get; set; }
    [ObservableProperty] public partial string ConnectionStatus { get; set; } = string.Empty;
    [ObservableProperty] public partial string Error { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshModelsCommand))]
    public partial bool IsTesting { get; set; }

    partial void OnProviderChanged(VisionProvider value)
    {
        if (!_providerInitialized) return;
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
        ConnectionStatus = "Connexion…";
        try
        {
            var models = await VisionServerProbe.ListModelsAsync(Http, vision);
            var current = Model;
            AvailableModels.Clear();
            foreach (var m in models) AvailableModels.Add(m);
            var currentEmbedding = EmbeddingModel;
            AvailableEmbeddingModels.Clear();
            AvailableEmbeddingModels.Add(Strings.EmbeddingDisabled);
            foreach (var m in models) AvailableEmbeddingModels.Add(m);
            if (currentEmbedding is not null && !AvailableEmbeddingModels.Contains(currentEmbedding))
            {
                // Modèle choisi mais pas (encore) installé : on le garde, et on le signale.
                AvailableEmbeddingModels.Add(currentEmbedding);
            }
            EmbeddingModel = currentEmbedding ?? Strings.EmbeddingDisabled;
            if (models.Count == 0)
            {
                ConnectionStatus = "Connecté, mais aucun modèle n'est installé sur ce serveur.";
                Model = null;
            }
            else
            {
                Model = current is not null && models.Contains(current) ? current : models[0];
                ConnectionStatus = $"Connecté. {models.Count} modèle(s) disponible(s).";
                if (EmbeddingModel != Strings.EmbeddingDisabled && EmbeddingModel is not null && !models.Any(m => IsSameModel(m, EmbeddingModel)))
                {
                    ConnectionStatus += $" Le modèle d'embeddings « {EmbeddingModel} » n'est pas installé (Ollama : ollama pull {EmbeddingModel}).";
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            ConnectionStatus = $"Échec de la connexion : {ex.Message}";
            // On garde le modèle actuel dans la liste pour ne pas le perdre.
            if (Model is not null && !AvailableModels.Contains(Model)) AvailableModels.Add(Model);
        }
        finally
        {
            IsTesting = false;
        }
    }

    /// <summary>« bge-m3 » et « bge-m3:latest » désignent le même modèle Ollama.</summary>
    private static bool IsSameModel(string a, string b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
        || string.Equals(a, b + ":latest", StringComparison.OrdinalIgnoreCase)
        || string.Equals(a + ":latest", b, StringComparison.OrdinalIgnoreCase);

    private bool TryBuildVision(out VisionSettings vision)
    {
        vision = _original.Vision;
        Error = string.Empty;
        if (!Uri.TryCreate(Endpoint.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
        {
            Error = "Adresse du serveur non valide (ex. http://localhost:11434).";
            return false;
        }
        vision = _original.Vision with
        {
            Provider = Provider,
            Endpoint = uri,
            Model = Model?.Trim() ?? string.Empty,
            ApiKey = string.IsNullOrWhiteSpace(ApiKey) ? null : ApiKey.Trim(),
            Language = DescriptionLanguage.Code,
            EmbeddingModel = EmbeddingModel is null || EmbeddingModel == Strings.EmbeddingDisabled ? string.Empty : EmbeddingModel.Trim(),
        };
        return true;
    }

    /// <summary>Les réglages à enregistrer, ou null si un champ n'est pas valide (le message est dans <see cref="Error"/>).</summary>
    public AppSettings? BuildResult()
    {
        if (!TryBuildVision(out var vision))
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(vision.Model))
        {
            Error = "Choisissez un modèle dans la liste (cliquez sur « Actualiser la liste »).";
            return null;
        }

        var mappings = new Dictionary<string, string>();
        foreach (var line in Mappings.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split("=>", 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            {
                Error = $"Correspondance non comprise : « {line} ». Format : D:\\Photos => /Volumes/Photos";
                return null;
            }
            mappings[parts[0]] = parts[1];
        }

        return _original with
        {
            Vision = vision,
            UiLanguage = UiLanguage.Code,
            ShowThumbnails = ShowThumbnails,
            ThumbnailSize = Math.Clamp(ThumbnailSize, 32, 160),
            LightroomFolder = LightroomFolder.Trim(),
            LightroomPathMappings = mappings,
        };
    }
}
