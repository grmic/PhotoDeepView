using PhotoDeepView.Core.Localization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Vision;

/// <summary>
/// Client pour les serveurs compatibles OpenAI (LM Studio, llama.cpp, vLLM…) :
/// POST /v1/chat/completions avec l'image en data URL.
/// </summary>
public sealed class OpenAiCompatibleVisionClient(HttpClient http, VisionSettings settings) : IVisionClient
{
    public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
        ChatAsync(image, turns, null, cancellationToken);

    public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options,
        CancellationToken cancellationToken = default)
    {
        var dataUrl = image is null ? null : $"data:{image.MimeType};base64,{Convert.ToBase64String(image.Bytes)}";
        var messages = new JsonArray();
        var imageAttached = image is null;
        foreach (var turn in turns)
        {
            JsonNode content;
            if (!imageAttached && turn.Role == "user")
            {
                content = new JsonArray
                {
                    new JsonObject { ["type"] = "text", ["text"] = turn.Content },
                    new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = dataUrl } },
                };
                imageAttached = true;
            }
            else
            {
                content = JsonValue.Create(turn.Content);
            }
            messages.Add(new JsonObject { ["role"] = turn.Role, ["content"] = content });
        }

        var payload = new JsonObject { ["model"] = settings.Model, ["stream"] = false, ["messages"] = messages };
        if (options?.MaxTokens is { } max) payload["max_tokens"] = max;
        if (options?.Temperature is { } temperature) payload["temperature"] = temperature;
        // repeat_penalty : extension de LM Studio et llama.cpp, ignorée par les autres serveurs.
        if (options?.RepeatPenalty is { } penalty) payload["repeat_penalty"] = penalty;
        if (options?.JsonSchema is { } schema)
        {
            payload["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = options.SchemaName, ["strict"] = true, ["schema"] = schema.DeepClone() },
            };
        }

        using var response = await SendAsync(payload, cancellationToken).ConfigureAwait(false);
        if (options?.JsonSchema is not null && response.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            // Serveur qui ne sait pas imposer un schéma : même demande sans, la consigne demande déjà du JSON.
            payload.Remove("response_format");
            using var retry = await SendAsync(payload, cancellationToken).ConfigureAwait(false);
            return await ReadAsync(retry, cancellationToken).ConfigureAwait(false);
        }
        return await ReadAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(JsonObject payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.Endpoint, "v1/chat/completions"))
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        }
        return await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
        var text = body?["choices"]?[0]?["message"]?["content"]?.GetValue<string>();
        return text?.Trim() ?? throw new InvalidOperationException(L.T("Réponse vide du serveur compatible OpenAI."));
    }
}
