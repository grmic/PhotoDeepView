namespace PhotoDeepView.Core.Vision;

public static class VisionClientFactory
{
    public static IVisionClient Create(HttpClient http, VisionSettings settings) => settings.Provider switch
    {
        VisionProvider.Ollama => new OllamaVisionClient(http, settings),
        VisionProvider.OpenAiCompatible => new OpenAiCompatibleVisionClient(http, settings),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.Provider, "Fournisseur inconnu."),
    };
}
