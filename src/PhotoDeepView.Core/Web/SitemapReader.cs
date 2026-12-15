using System.Xml;

namespace PhotoDeepView.Core.Web;

/// <summary>Contenu d'un plan de site (sitemap) : pages, images déclarées (extension image de Google) et plans imbriqués.</summary>
public sealed record SitemapContent(IReadOnlyList<Uri> Pages, IReadOnlyList<(Uri Image, Uri Page)> Images, IReadOnlyList<Uri> Sitemaps);

/// <summary>Lit un sitemap XML (urlset ou sitemapindex), sans DTD ni entité externe.</summary>
public static class SitemapReader
{
    public static SitemapContent Parse(string xml, Uri sitemapUrl)
    {
        var pages = new List<Uri>();
        var images = new List<(Uri, Uri)>();
        var sitemaps = new List<Uri>();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            MaxCharactersInDocument = 50_000_000,
        };
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            var inSitemap = false;
            var inImage = false;
            Uri? currentPage = null;
            var advanced = false;
            while (advanced || reader.Read())
            {
                advanced = false;
                if (reader.NodeType == XmlNodeType.Element)
                {
                    switch (reader.LocalName)
                    {
                        case "sitemap":
                            inSitemap = true;
                            break;
                        case "url":
                            currentPage = null;
                            break;
                        case "image":
                            inImage = true;
                            break;
                        case "loc":
                            var text = reader.ReadElementContentAsString().Trim();
                            advanced = true; // le lecteur est déjà sur le nœud suivant
                            if (HtmlImageExtractor.TryResolve(sitemapUrl, text) is not { } url) continue;
                            if (inImage)
                            {
                                if (currentPage is not null) images.Add((url, currentPage));
                            }
                            else if (inSitemap)
                            {
                                sitemaps.Add(url);
                            }
                            else
                            {
                                currentPage = url;
                                pages.Add(url);
                            }
                            continue;
                    }
                }
                else if (reader.NodeType == XmlNodeType.EndElement)
                {
                    if (reader.LocalName == "sitemap") inSitemap = false;
                    else if (reader.LocalName == "image") inImage = false;
                }
            }
        }
        catch (XmlException)
        {
            // Plan illisible : on garde ce qui a été lu, l'exploration des liens prend le relais.
        }
        return new SitemapContent(pages, images, sitemaps);
    }
}
