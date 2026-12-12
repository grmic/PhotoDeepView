using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>Modèles listés par le serveur. <paramref name="OnlyEmbeddings"/> : le serveur indique le type (LM Studio).</summary>
public sealed record EmbeddingModelList(IReadOnlyList<string> Models, bool OnlyEmbeddings);

/// <summary>Liste les modèles d'embeddings d'un serveur et vérifie qu'un modèle fonctionne.</summary>
public static class EmbeddingServerProbe
{
    private static readonly string[] EmbeddingHints =
        ["embed", "bge", "e5-", "e5:", "gte", "minilm", "nomic", "mxbai", "jina", "arctic", "paraphrase", "sentence"];

    /// <summary>Vrai si le nom ressemble à un modèle d'embeddings (pour le classer en tête de liste).</summary>
    public static bool LooksLikeEmbeddingModel(string name) =>
        EmbeddingHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// LM Studio : GET /api/v0/models, qui indique le type de chaque modèle (on ne garde que « embeddings »).
    /// Autres serveurs compatibles OpenAI : GET /v1/models. Ollama : GET /api/tags.
    /// Sans indication de type, tous les modèles sont listés, ceux qui ressemblent à des modèles d'embeddings en tête.
    /// </summary>
    public static async Task<EmbeddingModelList> ListModelsAsync(HttpClient http, EmbeddingSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (settings.Provider == VisionProvider.OpenAiCompatible)
        {
            var typed = await TryLmStudioAsync(http, settings, cancellationToken).ConfigureAwait(false);
            if (typed is not null)
            {
                return new EmbeddingModelList(typed, OnlyEmbeddings: true);
            }
        }

        var all = await VisionServerProbe.ListModelsAsync(http,
            new VisionSettings { Provider = settings.Provider, Endpoint = settings.Endpoint, ApiKey = settings.ApiKey },
            cancellationToken).ConfigureAwait(false);
        return new EmbeddingModelList(
            all.OrderByDescending(LooksLikeEmbeddingModel).ThenBy(m => m, StringComparer.OrdinalIgnoreCase).ToList(),
            OnlyEmbeddings: false);
    }

    private static readonly string[] MultilingualHints =
        ["bge-m3", "m3", "multilingual", "multi", "e5", "labse", "qwen3-embedding", "granite-embedding", "nomic-embed-text-v2",
         "jina-embeddings-v3", "arctic-embed-l-v2", "arctic-embed-m-v2", "gte-multilingual", "paraphrase-multilingual", "xlm"];

    /// <summary>
    /// Vrai si le nom évoque un modèle multilingue. Les modèles surtout entraînés sur l'anglais
    /// (nomic-embed-text v1, all-minilm, mxbai…) comprennent mal les descriptions en français.
    /// </summary>
    public static bool LooksMultilingual(string model) =>
        MultilingualHints.Any(h => model.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Essaie le modèle sur un court texte ; renvoie la taille des vecteurs.</summary>
    public static async Task<int> TestAsync(HttpClient http, EmbeddingSettings settings, CancellationToken cancellationToken = default)
    {
        var vectors = await new EmbeddingClient(http, settings)
            .EmbedAsync(["Une femme aux cheveux roux, de dos."], cancellationToken).ConfigureAwait(false);
        return vectors[0].Length;
    }

    private static async Task<IReadOnlyList<string>?> TryLmStudioAsync(HttpClient http, EmbeddingSettings settings,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(settings.Endpoint, "api/v0/models"));
            if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
            }
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
            var items = body?["data"]?.AsArray();
            if (items is null || items.Count == 0 || items.Any(m => m?["type"] is null))
            {
                return null;
            }
            return items
                .Where(m => string.Equals(m?["type"]?.GetValue<string>(), "embeddings", StringComparison.OrdinalIgnoreCase))
                .Select(m => m?["id"]?.GetValue<string>())
                .OfType<string>()
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
