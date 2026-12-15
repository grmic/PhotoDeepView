namespace PhotoDeepView.Core.Web;

/// <summary>Limites de la lecture d'un site.</summary>
public sealed record WebCrawlOptions
{
    /// <summary>Plafond du nombre de pages qu'on peut demander.</summary>
    public const int MaxPagesLimit = 5000;

    /// <summary>Nombre maximal de pages HTML lues.</summary>
    public int MaxPages { get; init; } = 200;

    /// <summary>Nombre maximal d'images retenues.</summary>
    public int MaxImages { get; init; } = 3000;

    /// <summary>Taille maximale d'une page HTML ou d'un plan du site.</summary>
    public long MaxPageBytes { get; init; } = 8L << 20;

    /// <summary>Taille maximale d'une image téléchargée.</summary>
    public long MaxImageBytes { get; init; } = 40L << 20;

    /// <summary>Les images plus petites (côté le plus long, en pixels) sont ignorées : icônes, logos, boutons.</summary>
    public int MinImageSide { get; init; } = 400;

    /// <summary>Pause entre deux requêtes au site, pour ne pas le surcharger (allongée si robots.txt demande plus).</summary>
    public TimeSpan Delay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Délai maximal accepté d'un « Crawl-delay » de robots.txt.</summary>
    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Nombre maximal de plans du site (sitemaps) lus, plans imbriqués compris.</summary>
    public int MaxSitemaps { get; init; } = 20;
}
