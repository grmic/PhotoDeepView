namespace PhotoDeepView.Core.Vision;

public static class VisionClientFactory
{
    public static IVisionClient Create(HttpClient http, VisionSettings settings) => settings.Provider switch
    {
        VisionProvider.Ollama => new OllamaVisionClient(http, settings),
        VisionProvider.OpenAiCompatible => new OpenAiCompatibleVisionClient(http, settings),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Provider, "Fournisseur inconnu."),
    };

    /// <summary>Client pour une demande de l'utilisateur (recherche, chat) : prioritaire sur les tâches de fond.</summary>
    public static IVisionClient CreateInteractive(HttpClient http, VisionSettings settings) =>
        new Background.PrioritizedVisionClient(Create(http, settings), Background.ModelGate.Shared, interactive: true);

    /// <summary>Client pour une tâche de fond : laisse passer d'abord les demandes de l'utilisateur.</summary>
    public static IVisionClient CreateBackground(HttpClient http, VisionSettings settings) =>
        new Background.PrioritizedVisionClient(Create(http, settings), Background.ModelGate.Shared, interactive: false);
}
