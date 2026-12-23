namespace PhotoDeepView.Core.Vision;

/// <summary>Type de serveur d'IA.</summary>
public enum VisionProvider
{
    /// <summary>API native d'Ollama (/api/chat).</summary>
    Ollama,

    /// <summary>API compatible OpenAI (/v1/chat/completions) : LM Studio, llama.cpp, vLLM, LocalAI…</summary>
    OpenAiCompatible,

    /// <summary>2.12 : modèle téléchargé et exécuté par PhotoDeepView, sans serveur (<see cref="Embedded.EmbeddedEngine"/>).</summary>
    Embedded,
}

/// <summary>Réglages choisis par l'utilisateur pour le modèle vision.</summary>
public sealed record VisionSettings
{
    public VisionProvider Provider { get; init; } = VisionProvider.Ollama;

    /// <summary>Adresse du serveur, locale ou sur le réseau (ex. http://192.168.1.20:11434).</summary>
    public Uri Endpoint { get; init; } = new("http://localhost:11434");

    /// <summary>« Serveur » du modèle intégré, dans les mesures et les messages.</summary>
    public const string EmbeddedServerName = "PhotoDeepView";

    /// <summary>Nom du serveur pour l'interface, le journal et les mesures : son adresse, ou PhotoDeepView pour le modèle intégré.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string ServerName => Provider == VisionProvider.Embedded ? EmbeddedServerName : Endpoint.Authority;

    /// <summary>Nom du modèle, par exemple « qwen2.5vl:7b » ou « gemma3:12b ».</summary>
    public string Model { get; init; } = "qwen2.5vl:7b";

    /// <summary>Langue de la description (code BCP 47). Français par défaut.</summary>
    public string Language { get; init; } = "fr";

    /// <summary>Consigne de description personnalisée (Paramètres › Prompts). Vide = consigne par défaut de la langue.</summary>
    public string? DescriptionPrompt { get; init; }

    /// <summary>Consigne du chat personnalisée. Vide = consigne par défaut. La règle « hors sujet » est toujours ajoutée.</summary>
    public string? ChatPrompt { get; init; }

    /// <summary>
    /// Consigne personnalisée de l'analyse détaillée (éléments visibles). Vide = consigne par défaut.
    /// Le format JSON et les catégories sont toujours ajoutés par le programme.
    /// </summary>
    public string? ElementsPrompt { get; init; }

    /// <summary>Clé d'API facultative, pour les serveurs qui en demandent une.</summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Taille (côté long, en pixels) de l'image envoyée au modèle pour la description, le chat et l'analyse détaillée.
    /// Jamais la vignette : la photo d'origine (ou le plus grand aperçu d'un RAW) est réduite à cette taille.
    /// </summary>
    public int ImageMaxSide { get; init; } = DefaultImageMaxSide;

    public const int DefaultImageMaxSide = 1536;
    public const int MinImageMaxSide = 512;
    public const int MaxImageMaxSide = 4096;

    /// <summary><see cref="ImageMaxSide"/> ramené dans les bornes (un réglage absent ou aberrant donne la valeur par défaut).</summary>
    public int EffectiveImageMaxSide => ImageMaxSide <= 0 ? DefaultImageMaxSide : Math.Clamp(ImageMaxSide, MinImageMaxSide, MaxImageMaxSide);

    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(3);
}
