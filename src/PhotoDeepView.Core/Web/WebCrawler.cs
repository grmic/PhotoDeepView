using System.Net;
using System.Text;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Web;

/// <summary>Une image trouvée sur le site, avec les pages où elle paraît.</summary>
public sealed class FoundImage(Uri url)
{
    public Uri Url { get; } = url;
    public List<Uri> Pages { get; } = [];
    public string? AltText { get; set; }
}

/// <summary>Avancement de la lecture du site.</summary>
public sealed record WebCrawlProgress(int PagesRead, int ImagesFound, string Current);

/// <summary>Résultat de la lecture d'un site.</summary>
/// <param name="Complete">Toutes les pages trouvées ont été lues (aucune limite atteinte) : une image absente n'est plus sur le site.</param>
public sealed record WebCrawlResult(IReadOnlyList<FoundImage> Images, int PagesRead, int PagesBlockedByRobots, bool Complete,
    IReadOnlyList<string> Errors);

/// <summary>
/// Lit un site comme le ferait un visiteur, sans exécuter de JavaScript : robots.txt (respecté), plan du site
/// (sitemap) s'il existe, puis les liens des pages du même site, jusqu'à la limite de pages. Retient les images de chaque page.
/// Une pause sépare deux requêtes au site.
/// </summary>
public sealed class WebCrawler(HttpClient http, WebCrawlOptions options)
{
    private static readonly HashSet<string> PageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "", ".html", ".htm", ".php", ".asp", ".aspx", ".jsp", ".shtml", ".xhtml", ".cfm",
    };

    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
    private TimeSpan _delay = options.Delay;

    /// <summary>Adresse de départ normalisée (http ou https, sans fragment) ; null si elle n'est pas valable.</summary>
    public static Uri? NormalizeStart(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.Trim();
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url)) return null;
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) return null;
        if (string.IsNullOrEmpty(url.Host) || !string.IsNullOrEmpty(url.UserInfo)) return null;
        return new UriBuilder(url) { Fragment = string.Empty }.Uri;
    }

    /// <summary>Même site : même hôte, avec ou sans « www. ».</summary>
    public static bool SameSite(Uri a, Uri b) =>
        string.Equals(StripWww(a.Host), StripWww(b.Host), StringComparison.OrdinalIgnoreCase);

    private static string StripWww(string host) => host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;

    public async Task<WebCrawlResult> CrawlAsync(Uri start, IProgress<WebCrawlProgress>? progress = null,
        CancellationToken cancellationToken = default, PauseController? pause = null)
    {
        var errors = new List<string>();
        var images = new Dictionary<string, FoundImage>(StringComparer.Ordinal);
        var robots = await LoadRobotsAsync(start, errors, cancellationToken).ConfigureAwait(false);
        if (robots.CrawlDelay is { } asked) _delay = TimeSpan.FromTicks(Math.Max(_delay.Ticks, Math.Min(asked.Ticks, options.MaxDelay.Ticks)));

        void AddImage(Uri url, Uri page, string? alt)
        {
            if (images.Count >= options.MaxImages && !images.ContainsKey(url.AbsoluteUri)) return;
            // Image du site lui-même interdite par robots.txt : on ne la prend pas.
            if (SameSite(url, start) && !robots.IsAllowed(url.PathAndQuery)) return;
            if (!images.TryGetValue(url.AbsoluteUri, out var found)) images[url.AbsoluteUri] = found = new FoundImage(url);
            if (!found.Pages.Any(p => p.AbsoluteUri == page.AbsoluteUri)) found.Pages.Add(page);
            found.AltText ??= alt;
        }

        // File des pages : la page de départ, puis celles du plan du site, puis les liens trouvés.
        var queue = new Queue<Uri>();
        var queued = new HashSet<string>(StringComparer.Ordinal);
        void Enqueue(Uri url)
        {
            if (!SameSite(url, start) || !PageExtensions.Contains(Path.GetExtension(url.AbsolutePath))) return;
            if (queued.Add(url.AbsoluteUri)) queue.Enqueue(url);
        }
        Enqueue(start);
        await ReadSitemapsAsync(start, robots, Enqueue, AddImage, errors, cancellationToken).ConfigureAwait(false);

        var pagesRead = 0;
        var blocked = 0;
        var truncated = false;
        while (queue.Count > 0)
        {
            if (pagesRead >= options.MaxPages || images.Count >= options.MaxImages)
            {
                truncated = true;
                break;
            }
            if (pause is not null) await pause.WaitIfPausedAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var page = queue.Dequeue();
            if (!robots.IsAllowed(page.PathAndQuery))
            {
                blocked++;
                continue;
            }
            progress?.Report(new WebCrawlProgress(pagesRead, images.Count, page.AbsoluteUri));
            var (html, finalUrl) = await GetTextAsync(page, "text/html", errors, cancellationToken).ConfigureAwait(false);
            if (html is null) continue;
            pagesRead++;
            var content = HtmlImageExtractor.Extract(html, finalUrl);
            foreach (var image in content.Images) AddImage(image.Url, finalUrl, image.AltText);
            foreach (var link in content.Links) Enqueue(link);
        }
        progress?.Report(new WebCrawlProgress(pagesRead, images.Count, string.Empty));
        return new WebCrawlResult(images.Values.ToList(), pagesRead, blocked, !truncated && errors.Count == 0, errors);
    }

    /// <summary>
    /// robots.txt : absent (4xx) = tout est permis ; inaccessible (erreur serveur ou réseau) = rien n'est lu,
    /// comme le demande la norme (RFC 9309).
    /// </summary>
    private async Task<RobotsTxt> LoadRobotsAsync(Uri start, List<string> errors, CancellationToken cancellationToken)
    {
        var url = new Uri(start, "/robots.txt");
        try
        {
            await WaitTurnAsync(cancellationToken).ConfigureAwait(false);
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 400 and < 500) return RobotsTxt.AllowAll;
            if (!response.IsSuccessStatusCode)
            {
                errors.Add(L.F("robots.txt inaccessible ({0}) : le site n'est pas lu.", (int)response.StatusCode));
                return RobotsTxt.DisallowAll;
            }
            return RobotsTxt.Parse(await ReadLimitedAsync(response, 512 * 1024, cancellationToken).ConfigureAwait(false));
        }
        catch (HttpRequestException ex)
        {
            errors.Add(L.F("Site injoignable : {0}", ex.Message));
            return RobotsTxt.DisallowAll;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            errors.Add(L.T("Site injoignable : délai dépassé."));
            return RobotsTxt.DisallowAll;
        }
    }

    private async Task ReadSitemapsAsync(Uri start, RobotsTxt robots, Action<Uri> enqueuePage, Action<Uri, Uri, string?> addImage,
        List<string> errors, CancellationToken cancellationToken)
    {
        var pending = new Queue<Uri>();
        var declared = robots.Sitemaps.Select(s => HtmlImageExtractor.TryResolve(start, s)).OfType<Uri>().ToList();
        foreach (var s in declared.Count > 0 ? declared : [new Uri(start, "/sitemap.xml")]) pending.Enqueue(s);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var silent = declared.Count == 0; // plan deviné : son absence n'est pas une erreur
        while (pending.Count > 0 && seen.Count < options.MaxSitemaps)
        {
            var url = pending.Dequeue();
            if (!seen.Add(url.AbsoluteUri) || !SameSite(url, start) || !robots.IsAllowed(url.PathAndQuery)) continue;
            var (xml, finalUrl) = await GetTextAsync(url, "xml", silent ? null : errors, cancellationToken).ConfigureAwait(false);
            if (xml is null) continue;
            var content = SitemapReader.Parse(xml, finalUrl);
            foreach (var page in content.Pages) enqueuePage(page);
            foreach (var (image, page) in content.Images) addImage(image, page, null);
            foreach (var nested in content.Sitemaps) pending.Enqueue(nested);
        }
    }

    /// <summary>Télécharge une page ou un plan (texte, taille limitée) ; null en cas d'échec ou de contenu inattendu.</summary>
    private async Task<(string? Text, Uri FinalUrl)> GetTextAsync(Uri url, string expectedType, List<string>? errors,
        CancellationToken cancellationToken)
    {
        try
        {
            await WaitTurnAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd(expectedType == "xml" ? "application/xml, text/xml;q=0.9, */*;q=0.1" : "text/html, application/xhtml+xml;q=0.9");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var finalUrl = response.RequestMessage?.RequestUri ?? url;
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode != HttpStatusCode.NotFound) errors?.Add(L.F("{0} : erreur {1}", url.AbsoluteUri, (int)response.StatusCode));
                return (null, finalUrl);
            }
            var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!mediaType.Contains(expectedType, StringComparison.OrdinalIgnoreCase)
                && !(expectedType == "text/html" && mediaType.Contains("xhtml", StringComparison.OrdinalIgnoreCase)))
            {
                return (null, finalUrl);
            }
            return (await ReadLimitedAsync(response, options.MaxPageBytes, cancellationToken).ConfigureAwait(false), finalUrl);
        }
        catch (HttpRequestException ex)
        {
            errors?.Add(L.F("{0} : {1}", url.AbsoluteUri, ex.Message));
        }
        catch (InvalidDataException ex)
        {
            errors?.Add(L.F("{0} : {1}", url.AbsoluteUri, ex.Message));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            errors?.Add(L.F("{0} : délai dépassé.", url.AbsoluteUri));
        }
        return (null, url);
    }

    /// <summary>Lit le corps de la réponse en texte, en refusant au-delà de <paramref name="maxBytes"/>.</summary>
    internal static async Task<string> ReadLimitedAsync(HttpResponseMessage response, long maxBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maxBytes) throw new InvalidDataException(L.T("Réponse trop volumineuse."));
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes) throw new InvalidDataException(L.T("Réponse trop volumineuse."));
            buffer.Write(chunk, 0, read);
        }
        var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"');
        Encoding encoding;
        try
        {
            encoding = string.IsNullOrEmpty(charset) ? Encoding.UTF8 : Encoding.GetEncoding(charset);
        }
        catch (ArgumentException)
        {
            encoding = Encoding.UTF8;
        }
        return encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Respecte la pause entre deux requêtes au site.</summary>
    internal async Task WaitTurnAsync(CancellationToken cancellationToken)
    {
        var wait = _lastRequest + _delay - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        _lastRequest = DateTimeOffset.UtcNow;
    }

    /// <summary>Pause actuelle entre deux requêtes (après lecture de robots.txt).</summary>
    public TimeSpan Delay => _delay;
}
