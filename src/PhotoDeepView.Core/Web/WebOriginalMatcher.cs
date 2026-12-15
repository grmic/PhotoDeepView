using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Similarity;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Web;

/// <summary>Original proposé pour une image du web.</summary>
/// <param name="Score">Probabilité estimée du lien (0 à 1).</param>
public sealed record WebMatch(long WebPhotoId, long? OriginalId, double Score, WebMatchKind Kind);

/// <summary>
/// Retrouve dans la bibliothèque l'original de chaque image d'un site, sans tenir compte du nom des fichiers, avec la
/// recherche des doublons et la recherche par image (empreinte et signature visuelles calculées en local, sans IA),
/// et la ressemblance des descriptions quand la recherche en langage naturel est prête :
/// <list type="bullet">
/// <item>même fichier ;</item>
/// <item>même image à une autre taille, compression, en noir et blanc ou légèrement retouchée (empreinte presque identique) ;</item>
/// <item>lien probable (recadrage, retouche plus forte…), avec un pourcentage de probabilité, à vérifier ou à faire
/// confirmer par le modèle d'IA local (<see cref="WebOriginalVerifier"/>).</item>
/// </list>
/// Les meilleurs candidats sont gardés pour que l'utilisateur puisse choisir lui-même. Les images du web ne sont jamais
/// l'original d'une autre.
/// </summary>
public static class WebOriginalMatcher
{
    /// <summary>Écart d'empreinte (bits sur 64) jusqu'auquel deux images sont « la même » si leurs signatures concordent.</summary>
    public const int SameDistance = 10;

    /// <summary>Ressemblance minimale de la signature pour « même image » (avec une empreinte proche).</summary>
    public const double SameScore = 0.85;

    /// <summary>Probabilité à partir de laquelle on indique un lien probable avec l'original.</summary>
    public const double ProbableThreshold = 0.5;

    /// <summary>Probabilité minimale d'un candidat gardé pour le choix de l'utilisateur ou l'avis de l'IA.</summary>
    public const double CandidateThreshold = 0.3;

    public const int MaxCandidates = 5;

    private sealed record Candidate(long Id, string Sha256, ulong? Hash, float[]? Signature, float[]? Subject);

    /// <summary>
    /// Probabilité que deux images soient la même prise de vue (0 à 1). La signature visuelle seule donne ~0,74 pour deux
    /// photos sans rapport et ~0,89 à 0,94 pour un recadrage à 80 % : on la ramène de [0,75 ; 1] à [0 ; 1].
    /// Une empreinte presque identique (même image redimensionnée, en noir et blanc, retouchée) suffit à être sûr.
    /// La ressemblance des descriptions, si elle est connue, compte pour un quart.
    /// </summary>
    public static double Probability(int? hashDistance, double visual, double? subject)
    {
        var fromVisual = Math.Clamp((visual - 0.75) / 0.25, 0, 1);
        var fromHash = hashDistance switch
        {
            null => 0,
            <= 6 => 0.97,
            <= SameDistance => 0.9,
            <= 16 => 0.6,
            _ => 0,
        };
        var p = Math.Max(fromVisual, visual >= 0.8 ? fromHash : fromHash * 0.5);
        return subject is { } s ? 0.75 * p + 0.25 * s : p;
    }

    /// <summary>
    /// Cherche l'original des images du web <paramref name="webPhotoIds"/> et l'enregistre (sauf choix de l'utilisateur
    /// ou confirmation par l'IA), avec les meilleurs candidats. <paramref name="embeddingModel"/> : modèle d'embeddings
    /// dont on compare les descriptions (null : images seulement).
    /// </summary>
    public static IReadOnlyList<WebMatch> MatchAndSave(PhotoDatabase db, IReadOnlyCollection<long> webPhotoIds,
        CancellationToken cancellationToken = default, string? embeddingModel = null)
    {
        var allWeb = db.WebPhotoIds().ToHashSet();
        var fingerprints = db.GetFingerprints().ToDictionary(f => f.Id);
        var signatures = db.GetVisualSignatures().ToDictionary(s => s.Id, s => s.Signature);
        var shaById = db.GetAllSha256();
        var subjects = string.IsNullOrEmpty(embeddingModel) ? new Dictionary<long, float[]>()
            : db.GetEmbeddings(embeddingModel).ToDictionary(e => e.PhotoId, e => e.SubjectVector ?? e.Vector);

        Candidate Build(long id) => new(id, shaById.GetValueOrDefault(id) ?? string.Empty,
            fingerprints.TryGetValue(id, out var f) && !VisualFingerprint.IsUninformative(f.Hash) ? f.Hash : null,
            signatures.GetValueOrDefault(id), subjects.GetValueOrDefault(id));

        var library = shaById.Keys.Where(id => !allWeb.Contains(id)).Select(Build).ToList();
        var results = new List<WebMatch>();
        foreach (var webId in webPhotoIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (match, candidates) = FindBest(Build(webId), library);
            results.Add(match);
            db.ReplaceWebCandidates(webId, candidates);
            if (db.GetWebImage(webId)?.MatchKind is WebMatchKind.AiConfirmed && match.Kind is not (WebMatchKind.Identical or WebMatchKind.Same))
            {
                continue; // l'avis du modèle reste valable
            }
            db.SetWebOriginalAuto(webId, match.OriginalId, match.OriginalId is null ? null : match.Score, match.Kind);
            if (match.OriginalId is { } original && db.GetWebImage(webId)?.OriginalId == original)
            {
                db.FillWebImageFromOriginal(webId, original);
            }
        }
        return results;
    }

    private static (WebMatch Match, List<(long, double)> Candidates) FindBest(Candidate web, IReadOnlyList<Candidate> library)
    {
        // Même fichier.
        if (web.Sha256.Length > 0 && library.FirstOrDefault(c => c.Sha256 == web.Sha256) is { } twin)
        {
            return (new WebMatch(web.Id, twin.Id, 1, WebMatchKind.Identical), [(twin.Id, 1)]);
        }
        if (web.Signature is null) return (new WebMatch(web.Id, null, 0, WebMatchKind.None), []);

        var scored = new List<(Candidate C, double P, bool Same)>();
        foreach (var c in library)
        {
            if (c.Signature is null) continue;
            int? distance = web.Hash is { } h && c.Hash is { } ch ? VisualFingerprint.Distance(h, ch) : null;
            var visual = ImageSignature.Score(ImageSignature.Compare(web.Signature, c.Signature), null, SimilarityMode.Overall);
            double? subject = web.Subject is not null && c.Subject is not null ? ImageSignature.SubjectSimilarity(web.Subject, c.Subject) : null;
            var p = Probability(distance, visual, subject);
            if (p < CandidateThreshold) continue;
            scored.Add((c, p, distance <= SameDistance && visual >= SameScore));
        }
        var ordered = scored.OrderByDescending(x => x.Same).ThenByDescending(x => x.P).ThenBy(x => x.C.Id).ToList();
        var candidates = ordered.Take(MaxCandidates).Select(x => (x.C.Id, Math.Round(x.P, 4))).ToList();
        if (ordered.Count == 0) return (new WebMatch(web.Id, null, 0, WebMatchKind.None), candidates);
        var best = ordered[0];
        var kind = best.Same ? WebMatchKind.Same : best.P >= ProbableThreshold ? WebMatchKind.Probable : WebMatchKind.None;
        return (new WebMatch(web.Id, kind == WebMatchKind.None ? null : best.C.Id, best.P, kind), candidates);
    }
}
