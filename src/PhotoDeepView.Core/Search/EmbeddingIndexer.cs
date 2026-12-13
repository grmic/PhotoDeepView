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
            // Pour chaque fiche : le texte entier, puis (s'ils existent) la ligne de mots-clés et le sujet principal seuls.
            var inputs = new List<string>();
            foreach (var p in batch)
            {
                inputs.Add(SemanticText.AsDocument(client.Model, p.Text));
                if (p.Keywords is not null) inputs.Add(SemanticText.AsDocument(client.Model, p.Keywords));
                if (p.Subject is not null) inputs.Add(SemanticText.AsDocument(client.Model, p.Subject));
            }
            var vectors = await client.EmbedAsync(inputs, cancellationToken).ConfigureAwait(false);
            var v = 0;
            foreach (var p in batch)
            {
                var full = VectorMath.Normalize(vectors[v++]);
                var keywords = p.Keywords is null ? null : VectorMath.Normalize(vectors[v++]);
                var subject = p.Subject is null ? null : VectorMath.Normalize(vectors[v++]);
                database.UpsertEmbedding(p.PhotoId, client.Model, p.Hash, full, keywords, subject);
            }
            done += batch.Length;
            progress?.Report((done, pending.Count));
        }
        return done;
    }

    private static List<(long PhotoId, string Text, string? Keywords, string? Subject, string Hash)> Pending(PhotoDatabase database, string model)
    {
        var existing = database.GetEmbeddingHashes();
        var list = new List<(long, string, string?, string?, string)>();
        foreach (var (id, description, annotations) in database.GetSearchableTexts())
        {
            var text = SemanticText.ForPhoto(description, annotations);
            var hash = SemanticText.Hash(model, text);
            if (!existing.TryGetValue(id, out var h) || h != hash)
            {
                // Les éléments vus sur l'image rejoignent les mots-clés : une question courte (« seins ») y ressemble.
                var keywords = string.Join(", ", new[] { SemanticText.KeywordsOf(description), SemanticText.ElementsOf(description) }
                    .Where(k => !string.IsNullOrWhiteSpace(k)));
                list.Add((id, text, keywords.Length == 0 ? null : keywords, SemanticText.SubjectOf(description), hash));
            }
        }
        return list;
    }
}
