using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Embedded;

/// <summary>
/// Le modèle intégré ne peut pas travailler : pas installé, pas assez de mémoire, chargement impossible… La même erreur se
/// reproduirait à la photo suivante. Le message est destiné à l'utilisateur.
/// </summary>
public sealed class EmbeddedEngineException(string message, Exception? inner = null) : InvalidOperationException(message, inner);

/// <summary>Ce que le moteur sait faire ; remplacé par un faux dans les tests.</summary>
public interface IEmbeddedEngine
{
    Task<string> ChatAsync(EmbeddedModel model, PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken);

    Task<float[][]> EmbedAsync(EmbeddedModel model, IReadOnlyList<string> texts, CancellationToken cancellationToken);
}

/// <summary>Modèle vision intégré, derrière la même interface que LM Studio et Ollama.</summary>
public sealed class EmbeddedVisionClient(IEmbeddedEngine engine, string modelId) : IVisionClient
{
    public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
        ChatAsync(image, turns, null, cancellationToken);

    public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken = default)
    {
        var model = EmbeddedModelCatalog.Require(modelId, EmbeddedModelKind.Vision);
        var answer = (await engine.ChatAsync(model, image, turns, options, cancellationToken).ConfigureAwait(false)).Trim();
        return answer.Length > 0 ? answer : throw new InvalidOperationException(L.T("Réponse vide du modèle intégré."));
    }
}

/// <summary>
/// Pour les tâches de fond : si le moteur ne peut pas travailler, la tâche s'arrête et les photos restantes attendent la
/// prochaine indexation, au lieu d'être toutes comptées en erreur l'une après l'autre.
/// </summary>
public sealed class EmbeddedBackgroundClient(IVisionClient inner) : IVisionClient
{
    public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
        ChatAsync(image, turns, null, cancellationToken);

    public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken = default)
    {
        try
        {
            return await inner.ChatAsync(image, turns, options, cancellationToken).ConfigureAwait(false);
        }
        catch (EmbeddedEngineException ex)
        {
            throw new ServerUnavailableException(VisionSettings.EmbeddedServerName, ex.Message, ex);
        }
    }
}

/// <summary>Modèle d'embeddings intégré.</summary>
public sealed class EmbeddedEmbeddingClient(IEmbeddedEngine engine, string modelId) : IEmbeddingClient
{
    public string Model => modelId;

    public async Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0) return [];
        var model = EmbeddedModelCatalog.Require(modelId, EmbeddedModelKind.Embedding);
        return await engine.EmbedAsync(model, texts, cancellationToken).ConfigureAwait(false);
    }
}
