namespace PhotoDeepView.Core.Web;

/// <summary>Un site web indexé.</summary>
/// <param name="CacheFolder">Dossier où PhotoDeepView garde la copie des images du site (c'est l'emplacement du site).</param>
/// <param name="PageLimit">Nombre maximal de pages lues à chaque mise à jour.</param>
public sealed record WebSite(long Id, string Url, string Host, string CacheFolder, int PageLimit, int PagesCrawled,
    DateTimeOffset? LastCrawlUtc, int ImageCount);

/// <summary>Comment l'original d'une image du web a été trouvé dans la bibliothèque.</summary>
public enum WebMatchKind
{
    /// <summary>Pas (encore) d'original trouvé.</summary>
    None = 0,

    /// <summary>Même fichier, octet pour octet.</summary>
    Identical = 1,

    /// <summary>Même image, autre taille ou compression (empreinte visuelle presque identique).</summary>
    Same = 2,

    /// <summary>Lien probable (recadrage, retouche…), avec un pourcentage de probabilité : à vérifier.</summary>
    Probable = 3,

    /// <summary>Original choisi à la main : jamais remplacé automatiquement.</summary>
    Manual = 4,

    /// <summary>L'utilisateur a indiqué que l'original proposé n'était pas le bon : plus de recherche automatique.</summary>
    Rejected = 5,

    /// <summary>Le modèle d'IA local a comparé les deux images et confirmé que c'est la même prise de vue.</summary>
    AiConfirmed = 6,
}

/// <summary>Photo de la bibliothèque qui pourrait être l'original d'une image du web.</summary>
/// <param name="Score">Probabilité estimée (0 à 1) d'après la comparaison des images (et des descriptions).</param>
/// <param name="AiVerdict">Avis du modèle d'IA : vrai (même prise de vue), faux, ou null s'il n'a pas comparé.</param>
/// <param name="AiScore">Confiance du modèle (0 à 1), s'il a répondu.</param>
public sealed record WebCandidate(long CandidateId, double Score, bool? AiVerdict, double? AiScore);

/// <summary>Ce que PhotoDeepView sait d'une image trouvée sur un site.</summary>
public sealed record WebImageInfo(long PhotoId, long SiteId, string SiteUrl, string ImageUrl, string PageUrl, string? AltText,
    long? OriginalId, double? MatchScore, WebMatchKind MatchKind, IReadOnlyList<string> Pages);

/// <summary>Une publication sur le web d'une photo de la bibliothèque (vue depuis l'original).</summary>
public sealed record WebPublication(long WebPhotoId, string SiteUrl, string ImageUrl, string PageUrl, WebMatchKind MatchKind, double? MatchScore);
