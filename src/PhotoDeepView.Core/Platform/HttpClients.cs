namespace PhotoDeepView.Core.Platform;

/// <summary>Clients HTTP de l'application (serveurs d'IA, GitHub).</summary>
public static class HttpClients
{
    /// <summary>
    /// Taille maximale d'une réponse : une description, une liste de modèles ou des vecteurs tiennent en quelques
    /// mégaoctets. Au-delà (serveur défaillant ou malveillant), la réponse est refusée au lieu de saturer la mémoire.
    /// </summary>
    public const long MaxResponseBytes = 64L << 20;

    public static HttpClient Create(TimeSpan timeout) => new() { Timeout = timeout, MaxResponseContentBufferSize = MaxResponseBytes };
}
