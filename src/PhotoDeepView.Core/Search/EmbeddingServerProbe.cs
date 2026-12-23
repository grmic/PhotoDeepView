using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Tous les modèles du serveur, ceux qui sont (ou semblent) des modèles d'embeddings en tête.
/// </summary>
/// <param name="Recognized">Modèles reconnus comme modèles d'embeddings (type indiqué par LM Studio, ou nom évocateur).</param>
/// <param name="TypedByServer">Le serveur indique le type des modèles (LM Studio).</param>
public sealed record EmbeddingModelList(IReadOnlyList<string> Models, IReadOnlySet<string> Recognized, bool TypedByServer);

/// <summary>Liste les modèles d'embeddings d'un serveur et vérifie qu'un modèle fonctionne.</summary>
public static class EmbeddingServerProbe
{
    private static readonly string[] EmbeddingHints =
        ["embed", "bge", "e5-", "e5:", "gte", "minilm", "nomic", "mxbai", "jina", "arctic", "paraphrase", "sentence"];

    /// <summary>Vrai si le nom ressemble à un modèle d'embeddings (pour le classer en tête de liste).</summary>
    public static bool LooksLikeEmbeddingModel(string name) =>
        EmbeddingHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Liste <b>tous</b> les modèles du serveur : LM Studio (GET /api/v0/models, qui indique le type),
    /// autres serveurs compatibles OpenAI (GET /v1/models), Ollama (GET /api/tags).
    /// Ceux qui sont typés « embeddings » ou dont le nom l'évoque sont placés en tête. Rien n'est caché :
    /// certains modèles d'embeddings (versions MLX, par exemple) ne sont pas typés comme tels par LM Studio.
    /// </summary>
    public static async Task<EmbeddingModelList> ListModelsAsync(HttpClient http, EmbeddingSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (settings.Provider == VisionProvider.Embedded)
        {
            var installed = Embedded.EmbeddedModelManager.Shared.Installed(Embedded.EmbeddedModelKind.Embedding).Select(m => m.Id).ToList();
            return new EmbeddingModelList(installed, installed.ToHashSet(StringComparer.Ordinal), TypedByServer: true);
        }
        IReadOnlyList<(string Id, string? Type)>? models = null;
        if (settings.Provider == VisionProvider.OpenAiCompatible)
        {
            // LM Studio 0.4+ (types « llm », « embedding »), puis l'ancienne API v0 (types « llm », « vlm », « embeddings »).
            models = await LmStudioLoader.ListAsync(http, settings.Endpoint, settings.ApiKey, cancellationToken).ConfigureAwait(false);
            if (models is { Count: 0 } || models?.Any(m => m.Type is null) == true)
            {
                models = null;
            }
            models ??= await TryLmStudioAsync(http, settings, cancellationToken).ConfigureAwait(false);
        }
        var typed = models is not null;
        models ??= (await VisionServerProbe.ListModelsAsync(http,
                new VisionSettings { Provider = settings.Provider, Endpoint = settings.Endpoint, ApiKey = settings.ApiKey },
                cancellationToken).ConfigureAwait(false))
            .Select(m => (m, (string?)null)).ToList();

        // Quand LM Studio indique le type, seul ce type compte : un bge-m3 MLX typé « llm » serait chargé
        // comme modèle de chat et échouerait (« Failed to load LLM »). Il reste dans la liste, mais pas en tête.
        var recognized = models
            .Where(m => typed
                ? string.Equals(m.Type, "embeddings", StringComparison.OrdinalIgnoreCase)
                  || string.Equals(m.Type, "embedding", StringComparison.OrdinalIgnoreCase)
                : LooksLikeEmbeddingModel(m.Id))
            .Select(m => m.Id)
            .ToHashSet(StringComparer.Ordinal);
        var ordered = models.Select(m => m.Id).Distinct(StringComparer.Ordinal)
            .OrderByDescending(recognized.Contains)
            .ThenBy(m => m, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new EmbeddingModelList(ordered, recognized, typed);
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

    /// <summary>
    /// Essaie le modèle sur un court texte ; renvoie la taille des vecteurs et indique si l'application
    /// a dû demander à LM Studio de charger le modèle.
    /// </summary>
    public static async Task<(int Size, bool LoadedOnDemand)> TestAsync(HttpClient http, EmbeddingSettings settings,
        CancellationToken cancellationToken = default)
    {
        var client = EmbeddingClient.Create(http, settings) ?? new EmbeddingClient(http, settings);
        var vectors = await client.EmbedAsync(["Une femme aux cheveux roux, de dos."], cancellationToken).ConfigureAwait(false);
        return (vectors[0].Length, client is EmbeddingClient { LoadedOnDemand: true });
    }

    private static async Task<IReadOnlyList<(string Id, string? Type)>?> TryLmStudioAsync(HttpClient http, EmbeddingSettings settings,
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
                .Select(m => (Id: m?["id"]?.GetValue<string>(), Type: m?["type"]?.GetValue<string>()))
                .Where(m => m.Id is not null)
                .Select(m => (m.Id!, m.Type))
                .ToList();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or HttpRequestException)
        {
            return null;
        }
    }
}
