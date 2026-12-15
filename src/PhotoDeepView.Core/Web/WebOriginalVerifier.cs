using System.Globalization;
using System.Text.RegularExpressions;
using ImageMagick;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Web;

/// <summary>
/// Fait confirmer par le modèle d'IA local les liens incertains entre une image du web et une photo de la bibliothèque :
/// les deux images sont envoyées côte à côte (une seule image, pour tous les modèles vision), et le modèle dit si c'est
/// la même prise de vue, avec sa confiance. Les liens sûrs (même fichier, même image) et les choix de l'utilisateur ne sont
/// pas soumis au modèle.
/// </summary>
public static partial class WebOriginalVerifier
{
    /// <summary>Candidats soumis au modèle par image, du plus probable au moins probable.</summary>
    public const int MaxChecks = 3;

    /// <summary>Confiance minimale du modèle pour retenir un original.</summary>
    public const double MinConfidence = 0.6;

    /// <summary>Côté de chaque image dans l'assemblage envoyé au modèle.</summary>
    public const int Side = 768;

    public const string Prompt =
        "Cette image montre deux photos côte à côte : A à gauche (publiée sur un site web) et B à droite (photo d'une photothèque).\n"
        + "Est-ce la même prise de vue (même scène, au même instant), même si A est recadrée, redimensionnée, retouchée, "
        + "convertie en noir et blanc, compressée ou porte un texte ou un filigrane ?\n"
        + "Deux photos différentes du même sujet, du même lieu ou de la même séance ne sont PAS la même prise de vue : "
        + "regarde la position exacte du sujet, des mains, du regard, des éléments du décor.\n"
        + "Réponds uniquement en JSON : {\"meme_photo\": true ou false, \"confiance\": nombre de 0 à 100}.";

    /// <summary>Images du web à faire vérifier : lien probable ou pas d'original, avec des candidats pas encore jugés.</summary>
    public static IReadOnlyList<long> NeedingVerification(PhotoDatabase db, IEnumerable<long> webPhotoIds) =>
        webPhotoIds.Where(id => db.GetWebImage(id) is { MatchKind: WebMatchKind.Probable or WebMatchKind.None }
                                && db.GetWebCandidates(id).Take(MaxChecks).Any(c => c.AiVerdict is null))
            .ToList();

    /// <summary>
    /// Fait vérifier une image du web : chaque candidat pas encore jugé, du plus probable au moins probable, jusqu'au
    /// premier que le modèle confirme. Renvoie vrai si un original a été confirmé.
    /// </summary>
    public static async Task<bool> VerifyAsync(PhotoDatabase db, IVisionClient client, long webPhotoId, CancellationToken cancellationToken)
    {
        var web = db.GetById(webPhotoId);
        var info = db.GetWebImage(webPhotoId);
        if (web is null || info is null || info.MatchKind is not (WebMatchKind.Probable or WebMatchKind.None)) return false;
        var candidates = db.GetWebCandidates(webPhotoId).Take(MaxChecks).ToList();
        var anyRefused = false;
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (candidate.AiVerdict is false)
            {
                anyRefused = true;
                continue;
            }
            if (candidate.AiVerdict is true && candidate.AiScore >= MinConfidence)
            {
                Confirm(db, webPhotoId, candidate.CandidateId, candidate.AiScore.Value);
                return true;
            }
            var original = db.GetById(candidate.CandidateId);
            if (original is null || !File.Exists(web.Path) || !File.Exists(original.Path)) continue;
            PreparedImage pair;
            try
            {
                pair = await SideBySideAsync(web.Path, original.Path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MagickException or IOException or NotSupportedException)
            {
                continue; // image illisible : on passe au candidat suivant
            }
            var answer = await client.ChatAsync(pair, [ChatTurn.User(Prompt)], new ChatOptions(MaxTokens: 200, Temperature: 0), cancellationToken)
                .ConfigureAwait(false);
            if (ParseAnswer(answer) is not { } verdict) continue;
            db.SetWebCandidateVerdict(webPhotoId, candidate.CandidateId, verdict.SameShot, verdict.Confidence);
            if (verdict.SameShot && verdict.Confidence >= MinConfidence)
            {
                Confirm(db, webPhotoId, candidate.CandidateId, verdict.Confidence);
                return true;
            }
            anyRefused = true;
        }
        // Le modèle a écarté l'original probable : il n'est plus proposé comme original (il reste parmi les candidats).
        if (anyRefused && info.MatchKind == WebMatchKind.Probable && info.OriginalId is { } proposed
            && db.GetWebCandidates(webPhotoId).FirstOrDefault(c => c.CandidateId == proposed)?.AiVerdict == false)
        {
            db.SetWebOriginalAuto(webPhotoId, null, null, WebMatchKind.None);
        }
        return false;
    }

    private static void Confirm(PhotoDatabase db, long webPhotoId, long originalId, double confidence)
    {
        db.SetWebOriginalAuto(webPhotoId, originalId, confidence, WebMatchKind.AiConfirmed);
        db.FillWebImageFromOriginal(webPhotoId, originalId);
    }

    /// <summary>Les deux images réduites à <see cref="Side"/> pixels et posées côte à côte, séparées par une bande blanche.</summary>
    internal static async Task<PreparedImage> SideBySideAsync(string left, string right, CancellationToken cancellationToken)
    {
        var preparer = new MagickImagePreparer(Side);
        var a = await preparer.PrepareAsync(left, cancellationToken).ConfigureAwait(false);
        var b = await preparer.PrepareAsync(right, cancellationToken).ConfigureAwait(false);
        using var images = new MagickImageCollection();
        static MagickFormat FormatOf(PreparedImage i) => i.MimeType.Contains("png", StringComparison.OrdinalIgnoreCase) ? MagickFormat.Png : MagickFormat.Jpeg;
        var first = new MagickImage(a.Bytes, FormatOf(a));
        var second = new MagickImage(b.Bytes, FormatOf(b));
        var height = Math.Max(first.Height, second.Height);
        var gap = new MagickImage(MagickColors.White, 24, height);
        images.Add(first);
        images.Add(gap);
        images.Add(second);
        using var joined = images.AppendHorizontally();
        joined.BackgroundColor = MagickColors.White;
        joined.Format = MagickFormat.Jpeg;
        joined.Quality = 88;
        return new PreparedImage(joined.ToByteArray(), "image/jpeg");
    }

    /// <summary>Lit la réponse du modèle (JSON, ou à défaut oui/non) ; null si elle est illisible.</summary>
    public static (bool SameShot, double Confidence)? ParseAnswer(string? answer)
    {
        if (string.IsNullOrWhiteSpace(answer)) return null;
        var text = ThinkBlock().Replace(answer, string.Empty);
        var same = SameField().Match(text);
        bool? sameShot = same.Success ? same.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase) : null;
        if (sameShot is null)
        {
            var start = text.Trim().TrimStart('*', '_', '"', '«', ' ').ToLowerInvariant();
            if (start.StartsWith("oui", StringComparison.Ordinal) || start.StartsWith("yes", StringComparison.Ordinal)) sameShot = true;
            else if (start.StartsWith("non", StringComparison.Ordinal) || start.StartsWith("no", StringComparison.Ordinal)) sameShot = false;
        }
        if (sameShot is null) return null;
        var confidence = ConfidenceField().Match(text) is { Success: true } m
                         && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var c)
            ? (c > 1 ? c / 100 : c)
            : 0.7;
        return (sameShot.Value, Math.Clamp(confidence, 0, 1));
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"""?m[eê]me_photo""?\s*:\s*(true|false)", RegexOptions.IgnoreCase)]
    private static partial Regex SameField();

    [GeneratedRegex(@"""?confiance""?\s*:\s*([0-9]+(?:[.,][0-9]+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex ConfidenceField();
}
