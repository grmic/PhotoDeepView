using PhotoDeepView.Core.Localization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;

namespace PhotoDeepView.Core.Search;

/// <summary>
/// Demande à LM Studio (0.4 et suivants) de charger un modèle en mémoire : POST /api/v1/models/load.
/// Utile quand le chargement « juste à temps » de LM Studio est désactivé (« No models loaded »).
/// </summary>
public static class LmStudioLoader
{
    /// <summary>Vrai si l'erreur du serveur indique que le modèle n'est pas chargé.</summary>
    public static bool IsNotLoadedError(string? body) =>
        body is not null
        && (body.Contains("No models loaded", StringComparison.OrdinalIgnoreCase)
            || body.Contains("not loaded", StringComparison.OrdinalIgnoreCase)
            || body.Contains("lms load", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Explication à ajouter quand LM Studio n'a pas pu charger le modèle (« model_load_failed »).
    /// « Failed to load LLM » signifie que LM Studio le traite comme un modèle de chat : c'est le cas
    /// de certaines versions MLX de bge-m3, qui ne calculent pas d'embeddings.
    /// </summary>
    public static string LoadFailureHint(string? body)
    {
        if (body is null)
        {
            return string.Empty;
        }
        if (body.Contains("Failed to load LLM", StringComparison.OrdinalIgnoreCase))
        {
            return L.T(". LM Studio essaie de charger ce modèle comme un modèle de chat (LLM), pas comme un modèle d'embeddings :")
                   + L.T(" c'est le cas de certaines versions MLX de bge-m3. Téléchargez dans LM Studio une version GGUF d'embeddings")
                   + L.T(" (par exemple « bge-m3 » GGUF, ou text-embedding-nomic-embed-text), ou utilisez Ollama (ollama pull bge-m3),")
                   + L.T(" puis choisissez dans la liste un modèle marqué comme modèle d'embeddings");
        }
        return body.Contains("model_load_failed", StringComparison.OrdinalIgnoreCase)
            ? L.T(". LM Studio n'a pas pu charger ce modèle (mémoire insuffisante, fichier incomplet ou format non pris en charge) :")
              + L.T(" essayez de le charger dans LM Studio pour voir le détail, ou prenez une version GGUF d'embeddings")
            : string.Empty;
    }

    /// <summary>
    /// Charge le modèle. Renvoie null si c'est fait, sinon la raison de l'échec (version trop ancienne,
    /// identifiant inconnu…), sans lever d'exception.
    /// </summary>
    public static async Task<string?> LoadAsync(HttpClient http, Uri endpoint, string? apiKey, string model,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var json = new JsonObject { ["model"] = model }.ToJsonString();
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(endpoint, "api/v1/models/load"))
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return null;
            }
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return response.StatusCode == System.Net.HttpStatusCode.NotFound && !body.Contains(model, StringComparison.Ordinal)
                ? L.T("cette version de LM Studio ne permet pas de charger un modèle à distance (LM Studio 0.4 ou plus récent est nécessaire)")
                : body.Contains("Failed to load", StringComparison.OrdinalIgnoreCase)
                    ? L.F("LM Studio n'a pas pu charger « {0} » ({1} : {2}){3}", model, (int)response.StatusCode, Shorten(body), LoadFailureHint(body))
                    : L.F("LM Studio n'a pas pu charger « {0} » ({1} : {2}). Vérifiez que ce nom est exactement celui de la liste", model, (int)response.StatusCode, Shorten(body));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return L.F("LM Studio n'a pas pu charger « {0} » : {1}", model, ex.Message);
        }
    }

    /// <summary>
    /// Modèles de LM Studio 0.4+ (GET /api/v1/models) avec leur type (« llm », « embedding »…), ou null si l'API n'existe pas.
    /// </summary>
    public static async Task<IReadOnlyList<(string Key, string? Type)>?> ListAsync(HttpClient http, Uri endpoint, string? apiKey,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(endpoint, "api/v1/models"));
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }
            using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }
            var body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
            var models = body?["models"]?.AsArray();
            if (models is null)
            {
                return null;
            }
            return models
                .Select(m => (Key: m?["key"]?.GetValue<string>(), Type: m?["type"]?.GetValue<string>()))
                .Where(m => m.Key is not null)
                .Select(m => (m.Key!, m.Type))
                .ToList();
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or HttpRequestException)
        {
            return null;
        }
    }

    private static string Shorten(string text) => text.Length <= 160 ? text.Trim() : text[..160].Trim() + "…";
}
