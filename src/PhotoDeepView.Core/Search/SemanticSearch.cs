using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Search;

/// <summary>Un résultat de recherche en langage naturel.</summary>
/// <param name="Similarity">Proximité de sens entre la question et la fiche (0 à 1), si l'embedding existe.</param>
/// <param name="KeywordMatch">La fiche contient aussi des mots de la question.</param>
/// <param name="PhraseMatch">Les mots de la question s'y suivent (« femme nue »).</param>
/// <param name="SubjectMatch">Le sujet principal de la photo correspond à la demande (pas seulement le décor).</param>
public sealed record SearchHit(long PhotoId, double Score, float? Similarity, bool KeywordMatch, bool PhraseMatch = false,
    bool SubjectMatch = false)
{
    /// <summary>Pertinence affichée (0 à 100), dans l'ordre du classement : 100 pour le meilleur résultat.</summary>
    public int Relevance { get; init; }

    /// <summary>Précision la plus élevée à laquelle la photo reste proposée (null : jamais, exclusion demandée).</summary>
    public SearchPrecision? MaxPrecision { get; init; } = SearchPrecision.AiVerified;
}

/// <summary>Précision de la recherche en langage naturel, choisie avec le curseur sous le champ de recherche.</summary>
public enum SearchPrecision
{
    /// <summary>Toutes les photos proches par le sens, même partiellement.</summary>
    Large = 0,

    /// <summary>Réglage par défaut : critères vérifiés, sujet en décor écarté ou pénalisé.</summary>
    Balanced = 1,

    /// <summary>Tous les critères figurent dans l'essentiel de la fiche : sujet ou mots-clés, pas seulement au détour d'une phrase.</summary>
    Precise = 2,

    /// <summary>Le sujet principal correspond : ligne « Sujet principal », début de la description ou premiers mots-clés.</summary>
    VeryPrecise = 3,

    /// <summary>Photos de « Précise » que le modèle d'IA a toutes relues et validées.</summary>
    AiVerified = 4,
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
    /// <summary>Inventaire des éléments visibles (analyse détaillée) : vu sur l'image, donc fiable.</summary>
    private const double ElementWeight = 1.5;

    /// <summary>Écart de similarité au-delà duquel une photo n'est plus proposée (sauf expression exacte).</summary>
    public const float RelativeCutoff = 0.12f;

    /// <summary>Écart toléré pour une photo qui ne remplit pas tous les critères, quand d'autres les remplissent.</summary>
    public const float StrictCutoff = 0.04f;

    /// <summary>Facteur appliqué au score d'une photo dont le sujet ne correspond pas, quand d'autres correspondent.</summary>
    public const double SubjectPenalty = 0.5;

    /// <summary>Recherche à une précision donnée (par défaut « Équilibrée »).</summary>
    public static async Task<IReadOnlyList<SearchHit>> SearchAsync(
        PhotoDatabase database, IEmbeddingClient? client, string query, int limit = 50, CancellationToken cancellationToken = default,
        QueryPlan? plan = null, SearchPrecision precision = SearchPrecision.Balanced) =>
        Filter(await SearchAllAsync(database, client, query, cancellationToken, plan).ConfigureAwait(false), precision, limit);

    /// <summary>
    /// Garde les résultats d'une précision donnée, sans rien recalculer (le curseur de précision s'en sert).
    /// Pour « Validée par l'IA », <paramref name="confirmed"/> donne les photos que le modèle a validées parmi celles de
    /// « Précise » ; null tant qu'il ne les a pas relues (la liste « Précise » est alors affichée).
    /// </summary>
    public static IReadOnlyList<SearchHit> Filter(IReadOnlyList<SearchHit> all, SearchPrecision precision, int limit = 50,
        IReadOnlySet<long>? confirmed = null) =>
        WithRelevance(all
            .Where(h => h.MaxPrecision is { } max
                && max >= (precision == SearchPrecision.AiVerified ? SearchPrecision.Precise : precision))
            .Where(h => precision < SearchPrecision.AiVerified || confirmed is null || confirmed.Contains(h.PhotoId))
            .Take(limit)
            .ToList());

    /// <summary>
    /// Tous les candidats, du plus au moins pertinent, chacun avec la précision la plus élevée à laquelle il reste proposé.
    /// </summary>
    public static async Task<IReadOnlyList<SearchHit>> SearchAllAsync(
        PhotoDatabase database, IEmbeddingClient? client, string query, CancellationToken cancellationToken = default,
        QueryPlan? plan = null)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        // « Je cherche une photo de… » ne décrit pas la photo : on ne garde que la description.
        // Le plan (critères, sujet, exclusions) vient du modèle d'IA s'il a compris la demande, sinon des règles.
        plan ??= QueryPlan.FromRules(query);
        var semanticText = string.IsNullOrWhiteSpace(plan.SearchText) ? FrenchStopWords.StripRequest(query) : plan.SearchText;
        query = plan.CriteriaText.Trim().Length > 0 ? plan.CriteriaText : FrenchStopWords.StripRequest(query);
        var similarities = new Dictionary<long, float>();
        if (client is not null)
        {
            var stored = database.GetEmbeddings(client.Model);
            if (stored.Count > 0)
            {
                string[] inputs = plan.Subject is null
                    ? [SemanticText.AsQuery(client.Model, semanticText.Trim())]
                    : [SemanticText.AsQuery(client.Model, semanticText.Trim()), SemanticText.AsQuery(client.Model, plan.Subject)];
                var vectors = await client.EmbedAsync(inputs, cancellationToken).ConfigureAwait(false);
                var q = VectorMath.Normalize(vectors[0]);
                var qSubject = vectors.Length > 1 ? VectorMath.Normalize(vectors[1]) : q;
                foreach (var (id, vector, keywords, subject) in stored)
                {
                    var full = VectorMath.Similarity(q, vector);
                    // Moyenne avec la ligne de mots-clés : une question courte y ressemble davantage qu'à un long texte.
                    var text = keywords is null ? full : (full + VectorMath.Similarity(q, keywords)) / 2;
                    // Le sujet principal compte pour moitié : un ciel en décor ne fait pas une photo du ciel.
                    similarities[id] = subject is null ? text : (text + VectorMath.Similarity(qSubject, subject)) / 2;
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

        // Inventaire des éléments visibles : signal fort, l'élément a été vu sur l'image.
        var elementIds = database.ElementRanking(query, Candidates);
        AddRanking(elementIds, ElementWeight);

        var phraseSet = phraseIds.ToHashSet();
        var elementSet = elementIds.ToHashSet();
        var best = similarities.Count > 0 ? similarities.Values.Max() : 0f;
        var bestKeywordIds = keywordHits.Where(h => h.Covered == bestCoverage).Select(h => h.Id).ToHashSet();
        var candidates = scores
            // Candidats : sens proche, expression exacte, ou tous les critères présents dans le texte
            // (vérifiés ensuite : « pieds nus » ne compte pas pour « nue »).
            // « Large » garde aussi les photos un peu plus éloignées par le sens.
            .OrderByDescending(p => p.Value)
            .Take(Candidates)
            .ToList();
        var close = candidates
            .Where(p => phraseSet.Contains(p.Key) || bestKeywordIds.Contains(p.Key) || elementSet.Contains(p.Key)
                || (similarities.TryGetValue(p.Key, out var s) && s >= best - RelativeCutoff))
            .Select(p => p.Key)
            .ToHashSet();

        // Vérification des critères dans le texte des fiches : « pieds nus » ne compte pas pour « nue »,
        // et une fiche qui dit le contraire d'un critère (« vêtue » pour « nue ») est écartée.
        var texts = database.GetSearchText(candidates.Select(p => p.Key));
        var verdicts = new Dictionary<long, CriteriaCheck.Verdict>();
        var subjectMatches = new HashSet<long>();
        var elementSubjectMatches = new HashSet<long>();
        var essentialMatches = new HashSet<long>();
        var excluded = new HashSet<long>();
        var offSubject = new HashSet<long>();
        foreach (var (id, _) in candidates)
        {
            var text = texts.GetValueOrDefault(id, string.Empty);
            verdicts[id] = CriteriaCheck.Evaluate(query, text);
            // Sujet : ligne « Sujet principal » (ou début de la première phrase), ou mots-clés placés en tête
            // de la liste (le modèle les range du plus au moins important) ; c'est là que doit figurer ce qu'on cherche.
            var subject = SemanticText.SubjectOf(text) ?? string.Empty;
            var keywords = SemanticText.KeywordsOf(text) ?? string.Empty;
            // Éléments vus sur l'image (analyse détaillée) : aussi essentiels que les mots-clés.
            var elements = SemanticText.ElementsOf(text);
            var keywordList = keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var leading = string.Join(", ", keywordList.Take((keywordList.Length + 1) / 2));
            var subjectTerms = plan.Subject ?? query;
            if (CriteriaCheck.Evaluate(subjectTerms, subject + " ; " + leading).All)
            {
                subjectMatches.Add(id);
            }
            else if (elements is not null && CriteriaCheck.Evaluate(subjectTerms, subject + " ; " + leading + " ; " + elements).All)
            {
                elementSubjectMatches.Add(id);
            }
            // Essentiel : sujet et mots-clés. Un critère cité seulement au détour d'une phrase (« sous un ciel lumineux ») n'y est pas.
            var essentials = subject + " ; " + keywords + (elements is null ? string.Empty : " ; " + elements);
            if (CriteriaCheck.Evaluate(query, essentials).All)
            {
                essentialMatches.Add(id);
            }
            // Exclusions (« sans personne ») : cherchées dans le sujet et les mots-clés, pas dans tout le texte.
            if (plan.Exclusions.Any(e => CriteriaCheck.Evaluate(e, essentials).All))
            {
                excluded.Add(id);
            }
        }
        // Ce qu'on cherche n'est le sujet d'aucune photo (« seins » n'est jamais le sujet d'un nu) : les photos où
        // l'analyse détaillée l'a vu en tiennent lieu. Sinon, un ciel vu en décor ne fait pas une photo du ciel.
        if (subjectMatches.Count == 0)
        {
            subjectMatches.UnionWith(elementSubjectMatches);
        }
        // Sujet principal : dès qu'une photo a le sujet demandé, celles où il n'est qu'un décor sont écartées
        // si le modèle d'IA a identifié le sujet, sinon nettement pénalisées.
        if (subjectMatches.Count > 0)
        {
            foreach (var (id, _) in candidates.Where(c => !subjectMatches.Contains(c.Key)).ToList())
            {
                if (plan.Subject is not null)
                {
                    offSubject.Add(id);
                }
                else
                {
                    var i = candidates.FindIndex(c => c.Key == id);
                    candidates[i] = new(id, candidates[i].Value * SubjectPenalty);
                }
            }
        }
        var someMeetAll = close.Any(id => verdicts[id].All);
        var mostCovered = verdicts.Values.Where(v => !v.Contradicted).Select(v => v.Covered).DefaultIfEmpty(0).Max();
        SearchPrecision? Level(long id, double _)
        {
            var v = verdicts[id];
            if (excluded.Contains(id))
            {
                return null; // exclusion demandée (« sans personne ») : jamais proposée
            }
            // Équilibrée : proche par le sens, sans contradiction, sujet pas seulement en décor ; et dès qu'une photo
            // remplit tous les critères, les autres seulement si leur sens est presque aussi proche.
            var balanced = close.Contains(id) && !v.Contradicted && !offSubject.Contains(id)
                && (!someMeetAll || v.All || (similarities.TryGetValue(id, out var s) && s >= best - StrictCutoff));
            if (!balanced)
            {
                return SearchPrecision.Large;
            }
            // Précise : tous les critères dans l'essentiel (sujet, mots-clés). Très précise : et le sujet correspond.
            if (!v.All || !essentialMatches.Contains(id))
            {
                return SearchPrecision.Balanced;
            }
            return subjectMatches.Contains(id) ? SearchPrecision.AiVerified : SearchPrecision.Precise;
        }
        return candidates
            .OrderByDescending(p => verdicts[p.Key].All && !verdicts[p.Key].Contradicted)
            .ThenByDescending(p => subjectMatches.Contains(p.Key))
            .ThenByDescending(p => p.Value)
            .Select(p => new SearchHit(p.Key, p.Value,
                similarities.TryGetValue(p.Key, out var s) ? s : null,
                mostCovered > 0 && verdicts[p.Key].Covered == mostCovered,
                phraseSet.Contains(p.Key) && verdicts[p.Key].Covered == mostCovered,
                subjectMatches.Contains(p.Key)) { MaxPrecision = Level(p.Key, p.Value) })
            .ToList();
    }

    /// <summary>Pertinence affichée : 100 pour le premier, puis jamais croissante, dans l'ordre du classement.</summary>
    private static IReadOnlyList<SearchHit> WithRelevance(List<SearchHit> hits)
    {
        if (hits.Count == 0)
        {
            return hits;
        }
        var top = hits[0].Score;
        var previous = 100;
        return hits.Select(h =>
        {
            previous = Math.Min(previous, (int)Math.Round(100 * h.Score / top));
            return h with { Relevance = previous };
        }).ToList();
    }
}
