using System.Net.Http.Json;
using System.Text.Json.Serialization;
using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Vision;

/// <summary>Client pour l'API native d'Ollama : POST /api/chat avec les images en base64.</summary>
public sealed class OllamaVisionClient(HttpClient http, VisionSettings settings) : IVisionClient
{
    public async Task<string> DescribeAsync(PreparedImage image, string prompt, CancellationToken cancellationToken = default)
    {
        var request = new ChatRequest(
            settings.Model,
            [new ChatMessage("user", prompt, [Convert.ToBase64String(image.Bytes)])],
            Stream: false);

        using var response = await http.PostAsJsonAsync(new Uri(settings.Endpoint, "api/chat"), request, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<ChatResponse>(cancellationToken).ConfigureAwait(false);
        return body?.Message?.Content?.Trim()
            ?? throw new InvalidOperationException("Réponse vide du serveur Ollama.");
    }

    private sealed record ChatRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessage> Messages,
        [property: JsonPropertyName("stream")] bool Stream);

    private sealed record ChatMessage(
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("images")] IReadOnlyList<string>? Images);

    private sealed record ChatResponse([property: JsonPropertyName("message")] ChatMessage? Message);
}
