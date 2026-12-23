using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace PhotoDeepView.Core.Vision;

/// <summary>Teste la connexion au serveur d'IA et liste ses modèles.</summary>
public static class VisionServerProbe
{
    /// <summary>
    /// Ollama : GET /api/tags. Compatible OpenAI : GET /v1/models.
    /// Lève une exception si le serveur ne répond pas.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ListModelsAsync(HttpClient http, VisionSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (settings.Provider == VisionProvider.Embedded)
        {
            return Embedded.EmbeddedModelManager.Shared.Installed(Embedded.EmbeddedModelKind.Vision).Select(m => m.Id).ToList();
        }
        var path = settings.Provider == VisionProvider.Ollama ? "api/tags" : "v1/models";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(settings.Endpoint, path));
        if (!string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        }

        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);

        var items = settings.Provider == VisionProvider.Ollama ? body?["models"]?.AsArray() : body?["data"]?.AsArray();
        var key = settings.Provider == VisionProvider.Ollama ? "name" : "id";
        return items?.Select(m => m?[key]?.GetValue<string>()).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList()
            ?? [];
    }
}
