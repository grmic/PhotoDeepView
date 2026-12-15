using System.Globalization;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;

namespace PhotoDeepView.Core.Web;

/// <summary>Une image trouvée dans une page : son adresse et son texte alternatif.</summary>
public sealed record ImageReference(Uri Url, string? AltText);

/// <summary>Ce qu'on retient d'une page HTML : ses images et ses liens.</summary>
public sealed record PageContent(IReadOnlyList<ImageReference> Images, IReadOnlyList<Uri> Links);

/// <summary>
/// Lit une page HTML (sans exécuter de JavaScript) : images (&lt;img&gt; avec srcset et chargement différé,
/// &lt;picture&gt;, image de partage og:image, liens vers un fichier image, fonds en style « background-image »)
/// et liens vers d'autres pages.
/// </summary>
public static partial class HtmlImageExtractor
{
    private static readonly string[] LazyAttributes = ["data-src", "data-lazy-src", "data-original", "data-full", "data-large", "data-zoom-image"];
    private static readonly string[] LazySrcsetAttributes = ["data-srcset", "data-lazy-srcset"];

    /// <summary>Extensions des fichiers image qu'on télécharge (le contenu est vérifié ensuite).</summary>
    public static readonly IReadOnlySet<string> ImageExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    public static PageContent Extract(string html, Uri pageUrl)
    {
        var document = new HtmlParser().ParseDocument(html);
        var baseUrl = pageUrl;
        if (document.QuerySelector("base[href]")?.GetAttribute("href") is { } baseHref && TryResolve(pageUrl, baseHref) is { } b)
        {
            baseUrl = b;
        }

        var images = new List<ImageReference>();
        void AddImage(string? value, string? alt)
        {
            if (TryResolve(baseUrl, value) is { } url) images.Add(new ImageReference(url, string.IsNullOrWhiteSpace(alt) ? null : alt.Trim()));
        }

        foreach (var img in document.QuerySelectorAll("img"))
        {
            var alt = img.GetAttribute("alt") ?? img.GetAttribute("title");
            var best = LargestFromSrcset(img.GetAttribute("srcset"))
                       ?? LazySrcsetAttributes.Select(a => LargestFromSrcset(img.GetAttribute(a))).FirstOrDefault(s => s is not null)
                       ?? LazyAttributes.Select(img.GetAttribute).FirstOrDefault(s => !string.IsNullOrWhiteSpace(s))
                       ?? img.GetAttribute("src");
            // Une image dans un lien vers un fichier image plus grand (visionneuse) : on prend le grand fichier.
            if (img.Closest("a[href]")?.GetAttribute("href") is { } href && LooksLikeImage(baseUrl, href))
            {
                AddImage(href, alt);
                continue;
            }
            AddImage(best, alt);
        }
        foreach (var source in document.QuerySelectorAll("picture source"))
        {
            var alt = source.ParentElement?.QuerySelector("img")?.GetAttribute("alt");
            AddImage(LargestFromSrcset(source.GetAttribute("srcset") ?? source.GetAttribute("data-srcset")), alt);
        }
        foreach (var meta in document.QuerySelectorAll("meta[property='og:image'], meta[name='twitter:image']"))
        {
            AddImage(meta.GetAttribute("content"), document.Title);
        }
        foreach (var element in document.QuerySelectorAll("[style*='background']"))
        {
            foreach (Match m in BackgroundUrl().Matches(element.GetAttribute("style") ?? string.Empty))
            {
                AddImage(m.Groups["url"].Value, element.GetAttribute("aria-label") ?? element.GetAttribute("title"));
            }
        }

        var links = new List<Uri>();
        foreach (var a in document.QuerySelectorAll("a[href]"))
        {
            var href = a.GetAttribute("href");
            if (TryResolve(baseUrl, href) is not { } url) continue;
            if (IsImageUrl(url)) AddImage(href, a.GetAttribute("title") ?? a.TextContent);
            else links.Add(url);
        }

        // Une même image n'est gardée qu'une fois (le premier texte alternatif non vide l'emporte).
        var unique = images
            .Where(i => IsImageUrl(i.Url) || !HasExtension(i.Url))
            .GroupBy(i => i.Url.AbsoluteUri, StringComparer.Ordinal)
            .Select(g => g.FirstOrDefault(i => i.AltText is not null) ?? g.First())
            .ToList();
        return new PageContent(PreferOriginalSizes(unique), links.DistinctBy(l => l.AbsoluteUri).ToList());
    }

    /// <summary>
    /// WordPress et d'autres publient la même image en plusieurs tailles (« photo-300x200.jpg », « photo.jpg ») :
    /// on garde le fichier d'origine s'il est dans la page, sinon la plus grande des tailles.
    /// </summary>
    internal static IReadOnlyList<ImageReference> PreferOriginalSizes(IReadOnlyList<ImageReference> images)
    {
        var result = new List<ImageReference>();
        foreach (var group in images.GroupBy(i => SizeSuffix().Replace(i.Url.GetLeftPart(UriPartial.Path), "${ext}"), StringComparer.OrdinalIgnoreCase))
        {
            var list = group.ToList();
            if (list.Count == 1)
            {
                result.Add(list[0]);
                continue;
            }
            var chosen = list.FirstOrDefault(i => !SizeSuffix().IsMatch(i.Url.GetLeftPart(UriPartial.Path)))
                         ?? list.OrderByDescending(i => PixelArea(i.Url)).First();
            result.Add(chosen with { AltText = chosen.AltText ?? list.Select(i => i.AltText).FirstOrDefault(a => a is not null) });
        }
        return result;
    }

    private static long PixelArea(Uri url)
    {
        var m = SizeSuffix().Match(url.GetLeftPart(UriPartial.Path));
        return m.Success ? long.Parse(m.Groups["w"].Value, CultureInfo.InvariantCulture) * long.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture) : 0;
    }

    /// <summary>La plus grande image d'un attribut srcset (« a.jpg 480w, b.jpg 1080w » ou « a.jpg 1x, b.jpg 2x »).</summary>
    internal static string? LargestFromSrcset(string? srcset)
    {
        if (string.IsNullOrWhiteSpace(srcset)) return null;
        string? best = null;
        double bestSize = -1;
        foreach (var candidate in SrcsetSplit().Split(srcset))
        {
            var parts = candidate.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            double size = 1;
            if (parts.Length > 1 && parts[1].Length > 1
                && double.TryParse(parts[1][..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                size = parts[1].EndsWith('w') ? value : value * 1000; // « 2x » : on suppose une grande image
            }
            if (size > bestSize)
            {
                bestSize = size;
                best = parts[0];
            }
        }
        return best;
    }

    /// <summary>Adresse absolue http(s) sans fragment ; null pour data:, javascript:, mailto:… ou une adresse illisible.</summary>
    internal static Uri? TryResolve(Uri baseUrl, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = System.Net.WebUtility.HtmlDecode(value.Trim());
        if (!Uri.TryCreate(baseUrl, value, out var url)) return null;
        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) return null;
        if (!string.IsNullOrEmpty(url.UserInfo)) return null; // pas d'identifiants dans les adresses
        return new UriBuilder(url) { Fragment = string.Empty }.Uri;
    }

    private static bool LooksLikeImage(Uri baseUrl, string href) => TryResolve(baseUrl, href) is { } u && IsImageUrl(u);

    public static bool IsImageUrl(Uri url) => ImageExtensions.Contains(Path.GetExtension(url.AbsolutePath));

    private static bool HasExtension(Uri url) => Path.GetExtension(url.AbsolutePath).Length > 0;

    [GeneratedRegex(@"url\(\s*['""]?(?<url>[^'"")]+)['""]?\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex BackgroundUrl();

    [GeneratedRegex(@",\s+")]
    private static partial Regex SrcsetSplit();

    [GeneratedRegex(@"-(?<w>\d{2,5})x(?<h>\d{2,5})(?<ext>\.(jpe?g|png|webp))$", RegexOptions.IgnoreCase)]
    private static partial Regex SizeSuffix();
}
