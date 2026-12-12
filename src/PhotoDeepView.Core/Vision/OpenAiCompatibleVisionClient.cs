using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Vision;

/// <summary>
/// Client pour les serveurs compatibles OpenAI (LM Studio, llama.cpp, vLLM…) :
/// POST /v1/chat/completions avec l'image en data URL.
/// </summary>
public sealed class OpenAiCompatibleVisionClient(HttpClient http, VisionSettings settings) : IVisionClient
{
    public async Task<string> DescribeAsync(PreparedImage image, string prompt, CancellationToken cancellationToken = default)
    {
        var dataUrl = $"data:{image.MimeType};base64,{Convert.ToBase64String(image.Bytes)}";
        var payload = new JsonObject
        {
            ["model"] = settings.Model,
            ["stream"] = false,
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray
                    {
                        new JsonObject { ["type"] = "text", ["text"] = prompt },
                        new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = dataUrl } },
                    },
                },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.Endpoint, "v1/chat/completions"))
        {
            Content = JsonContent.Create(payload),
        };
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        }

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        var content = body?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        return content?.Trim() ?? throw new InvalidOperationException("Réponse vide du serveur compatible OpenAI.");
    }
}
