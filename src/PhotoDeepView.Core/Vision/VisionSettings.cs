namespace PhotoDeepView.Core.Vision;

/// <summary>Type de serveur d'IA.</summary>
public enum VisionProvider
{
    /// <summary>API native d'Ollama (/api/chat).</summary>
    Ollama,

    /// <summary>API compatible OpenAI (/v1/chat/completions) : LM Studio, llama.cpp, vLLM, LocalAI…</summary>
    OpenAiCompatible,
}

/// <summary>Réglages choisis par l'utilisateur pour le modèle vision.</summary>
public sealed record VisionSettings
{
    public VisionProvider Provider { get; init; } = VisionProvider.Ollama;

    /// <summary>Adresse du serveur, locale ou sur le réseau (ex. http://192.168.1.20:11434).</summary>
    public Uri Endpoint { get; init; } = new("http://localhost:11434");

    /// <summary>Nom du modèle, par exemple « qwen2.5vl:7b » ou « gemma3:12b ».</summary>
    public string Model { get; init; } = "qwen2.5vl:7b";

    /// <summary>
    /// Modèle d'embeddings, sur le même serveur, pour la recherche en langage naturel
    /// (ex. « bge-m3 », multilingue). Vide = recherche en langage naturel désactivée.
    /// </summary>
    public string EmbeddingModel { get; init; } = "bge-m3";

    /// <summary>Langue de la description (code BCP 47). Français par défaut.</summary>
    public string Language { get; init; } = "fr";

    /// <summary>Clé d'API facultative, pour les serveurs qui en demandent une.</summary>
    public string? ApiKey { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(3);
}
