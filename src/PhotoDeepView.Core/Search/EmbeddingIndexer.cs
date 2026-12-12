using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search;

/// <summary>Calcule les embeddings manquants ou périmés (description ou réponses du chat modifiées, autre modèle).</summary>
public static class EmbeddingIndexer
{
    private const int BatchSize = 16;

    /// <summary>Nombre de photos dont l'embedding est à calculer.</summary>
    public static int CountPending(PhotoDatabase database, string model) => Pending(database, model).Count;

    /// <summary>Met à jour les embeddings et renvoie le nombre de photos traitées.</summary>
    public static async Task<int> UpdateAsync(
        PhotoDatabase database, IEmbeddingClient client, IProgress<(int Done, int Total)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var pending = Pending(database, client.Model);
        var done = 0;
        progress?.Report((0, pending.Count));
        foreach (var batch in pending.Chunk(BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var vectors = await client
                .EmbedAsync(batch.Select(p => SemanticText.AsDocument(client.Model, p.Text)).ToList(), cancellationToken)
                .ConfigureAwait(false);
            for (var i = 0; i < batch.Length; i++)
            {
                database.UpsertEmbedding(batch[i].PhotoId, client.Model, batch[i].Hash, VectorMath.Normalize(vectors[i]));
            }
            done += batch.Length;
            progress?.Report((done, pending.Count));
        }
        return done;
    }

    private static List<(long PhotoId, string Text, string Hash)> Pending(PhotoDatabase database, string model)
    {
        var existing = database.GetEmbeddingHashes();
        var list = new List<(long, string, string)>();
        foreach (var (id, description, annotations) in database.GetSearchableTexts())
        {
            var text = SemanticText.ForPhoto(description, annotations);
            var hash = SemanticText.Hash(model, text);
            if (!existing.TryGetValue(id, out var h) || h != hash)
            {
                list.Add((id, text, hash));
            }
        }
        return list;
    }
}
