using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Réglages du modèle d'embeddings (recherche en langage naturel). Le modèle est servi par
/// Ollama, LM Studio ou un autre serveur compatible OpenAI, ou exécuté par PhotoDeepView (modèle intégré, 2.12).
/// </summary>
public sealed record EmbeddingSettings
{
    /// <summary>Utiliser le même serveur (type, adresse, clé) que le modèle vision.</summary>
    public bool SameServerAsVision { get; init; } = true;

    public VisionProvider Provider { get; init; } = VisionProvider.OpenAiCompatible;

    public Uri Endpoint { get; init; } = new("http://localhost:1234");

    public string? ApiKey { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string ServerName => Provider == VisionProvider.Embedded ? VisionSettings.EmbeddedServerName : Endpoint.Authority;

    /// <summary>Nom du modèle tel que le serveur le liste. Vide = recherche en langage naturel désactivée.</summary>
    public string Model { get; init; } = string.Empty;

    public bool Enabled => !string.IsNullOrWhiteSpace(Model);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>Réglages effectifs : serveur du modèle vision si <see cref="SameServerAsVision"/>.</summary>
    public EmbeddingSettings Resolve(VisionSettings vision) => SameServerAsVision
        ? this with { Provider = vision.Provider, Endpoint = vision.Endpoint, ApiKey = vision.ApiKey }
        : this;
}
