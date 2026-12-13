using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search;

/// <summary>Un résultat de recherche en langage naturel.</summary>
/// <param name="Similarity">Proximité de sens entre la question et la fiche (0 à 1), si l'embedding existe.</param>
/// <param name="KeywordMatch">La fiche contient aussi des mots de la question.</param>
/// <param name="PhraseMatch">Les mots de la question s'y suivent (« femme nue »).</param>
public sealed record SearchHit(long PhotoId, double Score, float? Similarity, bool KeywordMatch, bool PhraseMatch = false)
{
    /// <summary>Pertinence affichée (0 à 100), dans l'ordre du classement : 100 pour le meilleur résultat.</summary>
    public int Relevance { get; init; }
}

/// <summary>
/// Recherche hybride : proximité de sens (embeddings du texte entier et de la ligne de mots-clés),
/// mots-clés (FTS5, BM25) et expressions exactes, combinés par fusion pondérée des rangs (Reciprocal Rank Fusion).
/// </summary>
public static class SemanticSearch
{
    private const int FusionK = 60;
    private const int Candidates = 100;
    private const double SemanticWeight = 1.0;
    private const double KeywordWeight = 0.7;
    private const double PhraseWeight = 2.0;

    /// <summary>Écart de similarité au-delà duquel une photo n'est plus proposée (sauf expression exacte).</summary>
    public const float RelativeCutoff = 0.12f;

    /// <summary>Écart toléré pour une photo qui ne remplit pas tous les critères, quand d'autres les remplissent.</summary>
    public const float StrictCutoff = 0.04f;

    public static async Task<IReadOnlyList<SearchHit>> SearchAsync(
        PhotoDatabase database, IEmbeddingClient? client, string query, int limit = 50, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        // « Je cherche une photo de… » ne décrit pas la photo : on ne garde que la description.
        query = FrenchStopWords.StripRequest(query);
        var similarities = new Dictionary<long, float>();
        if (client is not null)
        {
            var stored = database.GetEmbeddings(client.Model);
            if (stored.Count > 0)
            {
                var q = (await client.EmbedAsync([SemanticText.AsQuery(client.Model, query.Trim())], cancellationToken)
                    .ConfigureAwait(false))[0];
                q = VectorMath.Normalize(q);
                foreach (var (id, vector, keywords) in stored)
                {
                    var full = VectorMath.Similarity(q, vector);
                    // Moyenne avec la ligne de mots-clés : une question courte y ressemble davantage qu'à un long texte.
                    similarities[id] = keywords is null ? full : (full + VectorMath.Similarity(q, keywords)) / 2;
                }
            }
        }

        var scores = new Dictionary<long, double>();
        void AddRanking(IEnumerable<long> ranked, double weight)
        {
            var rank = 0;
            foreach (var id in ranked)
            {
                scores[id] = scores.GetValueOrDefault(id) + weight / (FusionK + ++rank);
            }
        }

        AddRanking(similarities.OrderByDescending(p => p.Value).Take(Candidates).Select(p => p.Key), SemanticWeight);
        // Mots-clés classés par nombre de critères remplis : « visage » seul passe après « visage » + « gros plan ».
        var (keywordHits, conceptCount) = database.KeywordCoverage(query, Candidates);
        var keywordIds = keywordHits.Select(h => h.Id).ToList();
        AddRanking(keywordIds, KeywordWeight);
        var bestCoverage = keywordHits.Count > 0 ? keywordHits.Max(h => h.Covered) : 0;
        var phraseIds = database.KeywordRanking(query, Candidates, nearOnly: true);
        AddRanking(phraseIds, PhraseWeight);

        var phraseSet = phraseIds.ToHashSet();
        var best = similarities.Count > 0 ? similarities.Values.Max() : 0f;
        var bestKeywordIds = keywordHits.Where(h => h.Covered == bestCoverage).Select(h => h.Id).ToHashSet();
        var candidates = scores
            .Where(p => phraseSet.Contains(p.Key)
                || (similarities.TryGetValue(p.Key, out var s) ? s >= best - RelativeCutoff : bestKeywordIds.Contains(p.Key)))
            .OrderByDescending(p => p.Value)
            .Take(Candidates)
            .ToList();

        // Vérification des critères dans le texte des fiches : « pieds nus » ne compte pas pour « nue »,
        // et une fiche qui dit le contraire d'un critère (« vêtue » pour « nue ») est écartée.
        var texts = database.GetSearchText(candidates.Select(p => p.Key));
        var verdicts = candidates.ToDictionary(p => p.Key,
            p => CriteriaCheck.Evaluate(query, texts.GetValueOrDefault(p.Key, string.Empty)));
        var someMeetAll = verdicts.Values.Any(v => v.All);
        var mostCovered = verdicts.Values.Where(v => !v.Contradicted).Select(v => v.Covered).DefaultIfEmpty(0).Max();
        return candidates
            .Where(p => !verdicts[p.Key].Contradicted)
            // Dès qu'une photo remplit tous les critères, les autres ne restent que si leur sens est presque aussi proche.
            .Where(p => !someMeetAll || verdicts[p.Key].All
                || (similarities.TryGetValue(p.Key, out var s) && s >= best - StrictCutoff))
            .OrderByDescending(p => verdicts[p.Key].All)
            .ThenByDescending(p => p.Value)
            .Take(limit)
            .Select(p => new SearchHit(p.Key, p.Value,
                similarities.TryGetValue(p.Key, out var s) ? s : null,
                mostCovered > 0 && verdicts[p.Key].Covered == mostCovered,
                phraseSet.Contains(p.Key) && verdicts[p.Key].Covered == mostCovered))
            .ToList()
            is var hits && hits.Count > 0
                ? hits.Select(h => h with { Relevance = (int)Math.Round(100 * Math.Min(1, h.Score / hits[0].Score)) }).ToList()
                : hits;
    }
}
