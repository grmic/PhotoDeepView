namespace PhotoDeepView.Core.Vision;

public static class VisionClientFactory
{
    public static IVisionClient Create(HttpClient http, VisionSettings settings) => settings.Provider switch
    {
        VisionProvider.Ollama => new OllamaVisionClient(http, settings),
        VisionProvider.OpenAiCompatible => new OpenAiCompatibleVisionClient(http, settings),
        VisionProvider.Embedded => new Embedded.EmbeddedVisionClient(Embedded.EmbeddedEngine.Current, settings.Model),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Provider, "Fournisseur inconnu."),
    };

    /// <summary>Attente maximale d'un serveur injoignable par les tâches de fond (Paramètres › IA).</summary>
    public static TimeSpan MaxServerWait { get; set; } = TimeSpan.FromMinutes(ResiliencePolicy.DefaultMaxServerWaitMinutes);

    /// <summary>Client qui se reconnecte tout seul quand le serveur revient (contrôle léger : liste des modèles).</summary>
    public static ResilientVisionClient CreateResilient(HttpClient http, VisionSettings settings, ResiliencePolicy policy) =>
        new(Create(http, settings), settings.ServerName,
            async token => await VisionServerProbe.ListModelsAsync(http, settings, token).ConfigureAwait(false), policy);

    /// <summary>Client pour une demande de l'utilisateur (recherche, chat) : prioritaire sur les tâches de fond.</summary>
    public static IVisionClient CreateInteractive(HttpClient http, VisionSettings settings) =>
        new Background.PrioritizedVisionClient(
            settings.Provider == VisionProvider.Embedded ? Create(http, settings) : CreateResilient(http, settings, ResiliencePolicy.Interactive),
            Background.ModelGate.Shared, interactive: true);

    /// <summary>Client pour une tâche de fond : laisse passer d'abord les demandes de l'utilisateur, attend le retour d'un serveur en panne.</summary>
    public static IVisionClient CreateBackground(HttpClient http, VisionSettings settings) =>
        new Background.PrioritizedVisionClient(
            // Modèle intégré : pas de réseau, donc pas de reconnexion à tenter.
            settings.Provider == VisionProvider.Embedded
                ? new Embedded.EmbeddedBackgroundClient(Create(http, settings))
                : CreateResilient(http, settings, ResiliencePolicy.Background(MaxServerWait)),
            Background.ModelGate.Shared, interactive: false);
}
