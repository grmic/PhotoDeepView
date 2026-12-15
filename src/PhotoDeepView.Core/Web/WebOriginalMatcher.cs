using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Similarity;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Web;

/// <summary>Original proposé pour une image du web.</summary>
public sealed record WebMatch(long WebPhotoId, long? OriginalId, double Score, WebMatchKind Kind);

/// <summary>
/// Retrouve dans la bibliothèque l'original de chaque image d'un site, avec la recherche par image (empreinte et signature
/// visuelles calculées en local, sans IA) : même fichier, puis même image à une autre taille ou compression, puis image
/// très ressemblante (recadrage léger, retouche). Les images du web ne sont jamais l'original d'une autre.
/// </summary>
public static class WebOriginalMatcher
{
    /// <summary>Écart d'empreinte (bits sur 64) jusqu'auquel deux images sont « la même » si leurs signatures concordent.</summary>
    public const int SameDistance = 10;

    /// <summary>Ressemblance minimale de la signature pour « même image » (avec une empreinte proche).</summary>
    public const double SameScore = 0.85;

    /// <summary>Ressemblance minimale de la signature seule pour « probable » (image recadrée ou retouchée).</summary>
    public const double ProbableScore = 0.95;

    private sealed record Candidate(long Id, string Sha256, ulong? Hash, float[]? Signature);

    /// <summary>Cherche l'original des images du web <paramref name="webPhotoIds"/> et l'enregistre (sauf choix de l'utilisateur).</summary>
    public static IReadOnlyList<WebMatch> MatchAndSave(PhotoDatabase db, IReadOnlyCollection<long> webPhotoIds, CancellationToken cancellationToken = default)
    {
        var allWeb = db.WebPhotoIds().ToHashSet();
        var fingerprints = db.GetFingerprints().ToDictionary(f => f.Id);
        var signatures = db.GetVisualSignatures().ToDictionary(s => s.Id, s => s.Signature);
        var shaById = db.GetAllSha256();

        Candidate Build(long id) => new(id, shaById.GetValueOrDefault(id) ?? string.Empty,
            fingerprints.TryGetValue(id, out var f) && !VisualFingerprint.IsUninformative(f.Hash) ? f.Hash : null,
            signatures.GetValueOrDefault(id));

        var library = shaById.Keys.Where(id => !allWeb.Contains(id)).Select(Build).ToList();
        var results = new List<WebMatch>();
        foreach (var webId in webPhotoIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var match = FindBest(Build(webId), library);
            results.Add(match);
            db.SetWebOriginalAuto(webId, match.OriginalId, match.OriginalId is null ? null : match.Score, match.Kind);
            if (match.OriginalId is { } original && db.GetWebImage(webId)?.OriginalId == original)
            {
                db.FillWebImageFromOriginal(webId, original);
            }
        }
        return results;
    }

    private static WebMatch FindBest(Candidate web, IReadOnlyList<Candidate> library)
    {
        // Même fichier.
        if (web.Sha256.Length > 0 && library.FirstOrDefault(c => c.Sha256 == web.Sha256) is { } twin)
        {
            return new WebMatch(web.Id, twin.Id, 1, WebMatchKind.Identical);
        }

        Candidate? best = null;
        var bestScore = 0.0;
        var bestKind = WebMatchKind.None;
        foreach (var c in library)
        {
            if (web.Signature is null || c.Signature is null) continue;
            var close = web.Hash is { } h && c.Hash is { } ch && VisualFingerprint.Distance(h, ch) <= SameDistance;
            var score = ImageSignature.Score(ImageSignature.Compare(web.Signature, c.Signature), null, SimilarityMode.Overall);
            var kind = close && score >= SameScore ? WebMatchKind.Same : score >= ProbableScore ? WebMatchKind.Probable : WebMatchKind.None;
            if (kind == WebMatchKind.None) continue;
            // « Même image » passe avant « probable », puis la meilleure ressemblance.
            if (best is null || (kind == WebMatchKind.Same && bestKind != WebMatchKind.Same) || (kind == bestKind && score > bestScore))
            {
                if (best is not null && kind == WebMatchKind.Probable && bestKind == WebMatchKind.Same) continue;
                best = c;
                bestScore = score;
                bestKind = kind;
            }
        }
        return best is null ? new WebMatch(web.Id, null, 0, WebMatchKind.None) : new WebMatch(web.Id, best.Id, bestScore, bestKind);
    }
}
