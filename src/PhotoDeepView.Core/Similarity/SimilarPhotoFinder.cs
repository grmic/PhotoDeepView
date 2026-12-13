using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Similarity;

/// <summary>Une photo semblable et sa note de ressemblance (0 à 1).</summary>
public sealed record SimilarHit(long PhotoId, double Score);

/// <summary>
/// « Photos semblables » et recherche par image : compare la signature visuelle de la photo de référence à celles
/// de toutes les photos de la base, et, en mode « Ensemble » ou « Sujet », la ressemblance de leurs descriptions.
/// Tout se fait sur l'ordinateur ; la base n'est que lue.
/// </summary>
public static class SimilarPhotoFinder
{
    public const int DefaultLimit = 200;

    /// <param name="signature">Signature de la photo de référence (dans la base ou déposée de l'extérieur).</param>
    /// <param name="subjectVector">Embedding de sa description, ou null (photo extérieure, ou pas de recherche en langage naturel).</param>
    /// <param name="embeddingModel">Modèle d'embeddings dont on compare les vecteurs (null : pas de comparaison du sujet).</param>
    /// <param name="excludeId">La photo de référence elle-même, à ne pas proposer.</param>
    public static IReadOnlyList<SimilarHit> Find(PhotoDatabase db, float[]? signature, float[]? subjectVector, string? embeddingModel,
        SimilarityMode mode, long? excludeId = null, int limit = DefaultLimit)
    {
        var vectors = subjectVector is not null && !string.IsNullOrEmpty(embeddingModel) && mode is SimilarityMode.Overall or SimilarityMode.Subject
            ? db.GetEmbeddings(embeddingModel).ToDictionary(e => e.PhotoId, e => e.Vector)
            : [];
        var hits = new List<SimilarHit>();
        if (mode == SimilarityMode.Subject)
        {
            if (subjectVector is null) return [];
            foreach (var (id, vector) in vectors)
            {
                if (id == excludeId) continue;
                hits.Add(new SimilarHit(id, ImageSignature.SubjectSimilarity(subjectVector, vector)));
            }
        }
        else
        {
            if (signature is null) return [];
            foreach (var (id, other) in db.GetVisualSignatures())
            {
                if (id == excludeId) continue;
                var parts = ImageSignature.Compare(signature, other);
                double? subject = subjectVector is not null && vectors.TryGetValue(id, out var v) ? ImageSignature.SubjectSimilarity(subjectVector, v) : null;
                hits.Add(new SimilarHit(id, ImageSignature.Score(parts, subject, mode)));
            }
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.PhotoId).Take(limit).ToList();
    }
}
