using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Vision;

/// <summary>Client pour l'API native d'Ollama : POST /api/chat avec les images en base64.</summary>
public sealed class OllamaVisionClient(HttpClient http, VisionSettings settings) : IVisionClient
{
    public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
    {
        var imageAttached = image is null;
        var messages = turns.Select(t =>
        {
            IReadOnlyList<string>? images = null;
            if (!imageAttached && t.Role == "user")
            {
                images = [Convert.ToBase64String(image!.Bytes)];
                imageAttached = true;
            }
            return new ChatMessage(t.Role, t.Content, images);
        }).ToList();

        var request = new ChatRequest(settings.Model, messages, Stream: false);
        // Corps mis en mémoire tampon : envoi avec Content-Length plutôt qu'en « chunked », mieux accepté par les serveurs.
        using var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(new Uri(settings.Endpoint, "api/chat"), content, cancellationToken)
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
        [property: JsonPropertyName("images"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Images);

    private sealed record ChatResponse([property: JsonPropertyName("message")] ChatMessage? Message);
}
