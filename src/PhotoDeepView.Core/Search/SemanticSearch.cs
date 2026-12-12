using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search;

/// <summary>Un résultat de recherche en langage naturel.</summary>
/// <param name="Similarity">Proximité de sens entre la question et la fiche (0 à 1), si l'embedding existe.</param>
/// <param name="KeywordMatch">La fiche contient aussi des mots de la question.</param>
public sealed record SearchHit(long PhotoId, double Score, float? Similarity, bool KeywordMatch);

/// <summary>
/// Recherche hybride : proximité de sens (embeddings) et mots-clés (FTS5, BM25),
/// combinés par fusion des rangs (Reciprocal Rank Fusion).
/// </summary>
public static class SemanticSearch
{
    private const int FusionK = 60;
    private const int Candidates = 100;

    public static async Task<IReadOnlyList<SearchHit>> SearchAsync(
        PhotoDatabase database, IEmbeddingClient? client, string query, int limit = 50, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var similarities = new Dictionary<long, float>();
        if (client is not null)
        {
            var stored = database.GetEmbeddings(client.Model);
            if (stored.Count > 0)
            {
                var q = (await client.EmbedAsync([SemanticText.AsQuery(client.Model, query.Trim())], cancellationToken)
                    .ConfigureAwait(false))[0];
                q = VectorMath.Normalize(q);
                foreach (var (id, vector) in stored)
                {
                    similarities[id] = VectorMath.Similarity(q, vector);
                }
            }
        }

        var scores = new Dictionary<long, double>();
        var semanticRank = 0;
        foreach (var (id, _) in similarities.OrderByDescending(p => p.Value).Take(Candidates))
        {
            scores[id] = 1.0 / (FusionK + ++semanticRank);
        }

        var keywordIds = database.KeywordRanking(query, Candidates);
        for (var i = 0; i < keywordIds.Count; i++)
        {
            scores[keywordIds[i]] = scores.GetValueOrDefault(keywordIds[i]) + 1.0 / (FusionK + i + 1);
        }

        var keywordSet = keywordIds.ToHashSet();
        return scores
            .OrderByDescending(p => p.Value)
            .Take(limit)
            .Select(p => new SearchHit(p.Key, p.Value,
                similarities.TryGetValue(p.Key, out var s) ? s : null,
                keywordSet.Contains(p.Key)))
            .ToList();
    }
}
