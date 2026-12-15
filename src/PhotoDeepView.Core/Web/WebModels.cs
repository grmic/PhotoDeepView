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

    /// <summary>Image très ressemblante (recadrage, retouche) : probable, à vérifier.</summary>
    Probable = 3,

    /// <summary>Original choisi à la main : jamais remplacé automatiquement.</summary>
    Manual = 4,

    /// <summary>L'utilisateur a indiqué que l'original proposé n'était pas le bon : plus de recherche automatique.</summary>
    Rejected = 5,
}

/// <summary>Ce que PhotoDeepView sait d'une image trouvée sur un site.</summary>
public sealed record WebImageInfo(long PhotoId, long SiteId, string SiteUrl, string ImageUrl, string PageUrl, string? AltText,
    long? OriginalId, double? MatchScore, WebMatchKind MatchKind, IReadOnlyList<string> Pages);

/// <summary>Une publication sur le web d'une photo de la bibliothèque (vue depuis l'original).</summary>
public sealed record WebPublication(long WebPhotoId, string SiteUrl, string ImageUrl, string PageUrl, WebMatchKind MatchKind, double? MatchScore);
