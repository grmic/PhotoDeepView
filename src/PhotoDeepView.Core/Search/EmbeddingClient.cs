using PhotoDeepView.Core.Localization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Search;

/// <summary>Transforme des textes en vecteurs (embeddings) qui représentent leur sens.</summary>
public interface IEmbeddingClient
{
    /// <summary>Nom du modèle utilisé : les vecteurs de modèles différents ne se comparent pas.</summary>
    string Model { get; }

    Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}

/// <summary>
/// Client d'embeddings sur le même serveur que le modèle vision :
/// Ollama (POST /api/embed) ou API compatible OpenAI (POST /v1/embeddings).
/// </summary>
public sealed class EmbeddingClient(HttpClient http, EmbeddingSettings settings) : IEmbeddingClient
{
    public string Model => settings.Model;

    /// <summary>Client pour des réglages effectifs (voir <see cref="EmbeddingSettings.Resolve"/>), ou null si désactivé.</summary>
    public static IEmbeddingClient? Create(HttpClient http, EmbeddingSettings settings) =>
        !settings.Enabled ? null
        : settings.Provider == VisionProvider.Embedded ? new Embedded.EmbeddedEmbeddingClient(Embedded.EmbeddedEngine.Current, settings.Model)
        : new EmbeddingClient(http, settings);

    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        var ollama = settings.Provider == VisionProvider.Ollama;
        var path = ollama ? "api/embed" : "v1/embeddings";
        var json = JsonSerializer.Serialize(new EmbedRequest(settings.Model, texts));

        var (response, error) = await SendAsync(path, json, cancellationToken).ConfigureAwait(false);
        if (response is null && !ollama && LmStudioLoader.IsNotLoadedError(error))
        {
            // LM Studio sans chargement « juste à temps » : on lui demande de charger le modèle, puis on réessaie.
            var loadError = await LmStudioLoader.LoadAsync(http, settings.Endpoint, settings.ApiKey, settings.Model, cancellationToken)
                .ConfigureAwait(false);
            if (loadError is not null)
            {
                throw new HttpRequestException(L.F("le modèle « {0} » n'est pas chargé dans LM Studio, et {1}", settings.Model, loadError));
            }
            LoadedOnDemand = true;
            (response, error) = await SendAsync(path, json, cancellationToken).ConfigureAwait(false);
        }
        if (response is null)
        {
            throw new HttpRequestException(error + LmStudioLoader.LoadFailureHint(error));
        }
        using var _ = response;

        float[][]? vectors;
        if (ollama)
        {
            var body = await response.Content.ReadFromJsonAsync<OllamaEmbedResponse>(cancellationToken).ConfigureAwait(false);
            vectors = body?.Embeddings;
        }
        else
        {
            var body = await response.Content.ReadFromJsonAsync<OpenAiEmbedResponse>(cancellationToken).ConfigureAwait(false);
            vectors = body?.Data?.OrderBy(d => d.Index).Select(d => d.Embedding).ToArray();
        }

        if (vectors is null || vectors.Length != texts.Count)
        {
            throw new InvalidOperationException(
                L.F("Le serveur n'a pas renvoyé d'embeddings. Vérifiez que « {0} » est bien un modèle d'embeddings chargé sur le serveur.", settings.Model));
        }
        return vectors;
    }

    /// <summary>Vrai si le modèle a dû être chargé dans LM Studio par l'application.</summary>
    public bool LoadedOnDemand { get; private set; }

    /// <summary>Envoie la requête ; renvoie la réponse si elle a réussi, sinon un message d'erreur lisible.</summary>
    private async Task<(HttpResponseMessage? Response, string Error)> SendAsync(string path, string json, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.Endpoint, path))
        {
            // Corps en mémoire tampon : envoyé avec Content-Length.
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        }

        var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return (response, string.Empty);
        }
        var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var status = (int)response.StatusCode;
        response.Dispose();
        return (null, L.F("le serveur a répondu {0} pour le modèle « {1} »", status, settings.Model)
                      + (string.IsNullOrWhiteSpace(detail) ? "" : $" : {Shorten(detail)}"));
    }

    private static string Shorten(string text) => text.Length <= 200 ? text.Trim() : text[..200].Trim() + "…";

    private sealed record EmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] IReadOnlyList<string> Input);

    private sealed record OllamaEmbedResponse([property: JsonPropertyName("embeddings")] float[][]? Embeddings);

    private sealed record OpenAiEmbedResponse([property: JsonPropertyName("data")] List<OpenAiEmbedding>? Data);

    private sealed record OpenAiEmbedding(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("embedding")] float[] Embedding);
}
