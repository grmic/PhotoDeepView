using PhotoDeepView.Core.Locations;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Web;

/// <summary>Une image du site téléchargée dans le cache, prête à être indexée comme une photo.</summary>
public sealed record DownloadedImage(FoundImage Image, string Path);

/// <summary>Résultat de la lecture et du téléchargement.</summary>
public sealed record WebFetchResult(WebCrawlResult Crawl, IReadOnlyList<DownloadedImage> Downloaded, int Skipped, int FromCache);

/// <summary>Bilan de l'enregistrement dans la base.</summary>
/// <param name="Matched">Images dont l'original est sûr (même fichier, même image).</param>
/// <param name="Probable">Images avec un lien probable, à vérifier (ou à faire confirmer par l'IA).</param>
public sealed record WebRecordResult(int Recorded, int Removed, int Matched, int Probable);

/// <summary>
/// Indexation d'un site web, en trois temps : <see cref="FetchAsync"/> lit le site et télécharge ses images dans le cache ;
/// l'application les indexe ensuite comme des photos (description par l'IA, empreinte visuelle…) ;
/// <see cref="Record"/> enregistre enfin l'adresse de chaque image et de ses pages, et cherche son original dans la bibliothèque.
/// </summary>
public static class WebSiteIndexer
{
    /// <summary>Dossier du cache web d'une base : à côté d'elle (« photodeepview-web »).</summary>
    public static string CacheRootFor(string databasePath)
    {
        var full = Path.GetFullPath(databasePath);
        return Path.Combine(Path.GetDirectoryName(full)!, Path.GetFileNameWithoutExtension(full) + "-web");
    }

    /// <summary>Dossier du cache d'un site (son emplacement dans le filtre « Emplacements »).</summary>
    public static string SiteCacheFolder(string databasePath, Uri site)
    {
        var name = site.Host + (site.IsDefaultPort ? string.Empty : "_" + site.Port);
        var path = site.AbsolutePath.Trim('/');
        if (path.Length > 0) name += "_" + WebImageDownloader.NameFor(new Uri("https://x/" + path.Replace('/', '_')));
        return Path.Combine(CacheRootFor(databasePath), name);
    }

    /// <summary>Lit le site puis télécharge les images trouvées (celles déjà dans le cache ne sont pas retéléchargées).</summary>
    public static async Task<WebFetchResult> FetchAsync(HttpClient http, WebCrawlOptions options, Uri start, string siteCache,
        IProgress<WebCrawlProgress>? crawlProgress, IProgress<(int Done, int Total, string Current)>? downloadProgress,
        CancellationToken cancellationToken, PauseController? pause = null)
    {
        var crawler = new WebCrawler(http, options);
        var crawl = await crawler.CrawlAsync(start, crawlProgress, cancellationToken, pause).ConfigureAwait(false);
        var downloader = new WebImageDownloader(http, options) { Delay = crawler.Delay };
        var downloaded = new List<DownloadedImage>();
        var skipped = 0;
        var fromCache = 0;
        for (var i = 0; i < crawl.Images.Count; i++)
        {
            if (pause is not null) await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var image = crawl.Images[i];
            downloadProgress?.Report((i, crawl.Images.Count, image.Url.AbsoluteUri));
            var result = await downloader.DownloadAsync(image.Url, siteCache, cancellationToken).ConfigureAwait(false);
            if (result.Path is null)
            {
                skipped++;
                continue;
            }
            if (result.FromCache) fromCache++;
            downloaded.Add(new DownloadedImage(image, result.Path));
        }
        downloadProgress?.Report((crawl.Images.Count, crawl.Images.Count, string.Empty));
        return new WebFetchResult(crawl, downloaded, skipped, fromCache);
    }

    /// <summary>
    /// Enregistre les images indexées (adresse, pages, texte alternatif), retire celles qui ne sont plus sur le site
    /// (seulement après une lecture complète), puis cherche l'original de chaque image dans la bibliothèque.
    /// </summary>
    public static WebRecordResult Record(PhotoDatabase db, long siteId, string siteCache, IReadOnlyList<DownloadedImage> downloaded,
        bool crawlComplete, int pagesRead, CancellationToken cancellationToken = default, string? embeddingModel = null)
    {
        var recorded = 0;
        var keep = new HashSet<long>();
        foreach (var d in downloaded)
        {
            if (db.GetByPath(d.Path) is not { } photo) continue; // pas (encore) indexée : elle le sera à la prochaine mise à jour
            db.SaveWebImage(photo.Id, siteId, d.Image.Url.AbsoluteUri, d.Image.Pages.Select(p => p.AbsoluteUri).ToList(), d.Image.AltText);
            keep.Add(photo.Id);
            recorded++;
        }

        var removed = 0;
        if (crawlComplete)
        {
            var gone = db.WebPhotoIds(siteId).Where(id => !keep.Contains(id)).ToList();
            foreach (var id in gone)
            {
                var path = db.GetById(id)?.Path;
                db.DeletePhotos([id]);
                removed++;
                DeleteCachedFile(path, siteCache);
            }
        }
        db.MarkWebSiteCrawled(siteId, pagesRead);

        var matches = WebOriginalMatcher.MatchAndSave(db, db.WebPhotoIds(siteId), cancellationToken, embeddingModel);
        return new WebRecordResult(recorded, removed,
            matches.Count(m => m.Kind is WebMatchKind.Identical or WebMatchKind.Same), matches.Count(m => m.Kind == WebMatchKind.Probable));
    }

    /// <summary>
    /// Retire un site de la base (ses images seulement, jamais les photos de la bibliothèque) et supprime son cache.
    /// </summary>
    public static int RemoveSite(PhotoDatabase db, long siteId)
    {
        var site = db.GetWebSite(siteId);
        var count = db.DeleteWebSite(siteId);
        if (site is not null) DeleteCacheFolder(site.CacheFolder, CacheRootFor(db.FilePath));
        return count;
    }

    /// <summary>Supprime un fichier du cache, seulement s'il est bien dans le dossier du cache du site.</summary>
    private static void DeleteCachedFile(string? path, string siteCache)
    {
        if (path is null || !LocationFilter.IsUnder(ResolvedPath(path), ResolvedPath(siteCache))) return;
        try
        {
            File.Delete(path);
            var folder = Path.GetDirectoryName(path);
            if (folder is not null && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fichier verrouillé : il restera dans le cache, sans conséquence.
        }
    }

    /// <summary>
    /// Chemin complet avec les liens symboliques résolus (macOS : /var → /private/var, que SQLite renvoie déjà résolu).
    /// Sans cela, le cache d'un site ne paraîtrait pas dans la racine du cache et ne serait jamais supprimé.
    /// </summary>
    internal static string ResolvedPath(string path) => ResolvedPath(path, 0);

    private static string ResolvedPath(string path, int depth)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? string.Empty;
        var current = root;
        var parts = full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            try
            {
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (!info.Exists) return Path.Combine([current, .. parts[(i + 1)..]]);
                if (info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target)
                    // La cible peut elle-même passer par un lien (macOS : /var/… → /private/var/…).
                    current = depth < 16 ? ResolvedPath(target.FullName, depth + 1) : Path.GetFullPath(target.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Path.Combine([current, .. parts[(i + 1)..]]);
            }
        }
        return current;
    }

    private static void DeleteCacheFolder(string folder, string cacheRoot)
    {
        var full = ResolvedPath(folder);
        if (!LocationFilter.IsUnder(full, ResolvedPath(cacheRoot)) || !Directory.Exists(full)) return;
        try
        {
            Directory.Delete(full, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cache en partie verrouillé : il pourra être supprimé à la main.
        }
    }
}
