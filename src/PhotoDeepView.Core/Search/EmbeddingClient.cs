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
public sealed class EmbeddingClient(HttpClient http, VisionSettings settings) : IEmbeddingClient
{
    public string Model => settings.EmbeddingModel;

    public static IEmbeddingClient? Create(HttpClient http, VisionSettings settings) =>
        string.IsNullOrWhiteSpace(settings.EmbeddingModel) ? null : new EmbeddingClient(http, settings);

    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0)
        {
            return [];
        }

        var ollama = settings.Provider == VisionProvider.Ollama;
        var path = ollama ? "api/embed" : "v1/embeddings";
        var json = JsonSerializer.Serialize(new EmbedRequest(settings.EmbeddingModel, texts));
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.Endpoint, path))
        {
            // Corps en mémoire tampon : envoyé avec Content-Length.
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        }

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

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
                $"Le serveur n'a pas renvoyé d'embeddings. Vérifiez que le modèle « {settings.EmbeddingModel} » est installé.");
        }
        return vectors;
    }

    private sealed record EmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] IReadOnlyList<string> Input);

    private sealed record OllamaEmbedResponse([property: JsonPropertyName("embeddings")] float[][]? Embeddings);

    private sealed record OpenAiEmbedResponse([property: JsonPropertyName("data")] List<OpenAiEmbedding>? Data);

    private sealed record OpenAiEmbedding(
        [property: JsonPropertyName("index")] int Index,
        [property: JsonPropertyName("embedding")] float[] Embedding);
}
