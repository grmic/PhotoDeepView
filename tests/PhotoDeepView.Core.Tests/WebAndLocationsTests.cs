using System.Net;
using ImageMagick;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Locations;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;
using PhotoDeepView.Core.Web;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.0 : filtre « Emplacements » et indexation des sites web.</summary>
public class WebAndLocationsTests
{
    private static readonly char S = Path.DirectorySeparatorChar;

    // ---------- Emplacements ----------

    [Fact]
    public void A_folder_contains_its_subfolders_but_not_a_sibling_with_a_longer_name()
    {
        var root = $"{S}Volumes{S}Photos";
        Assert.True(LocationFilter.IsUnder($"{S}Volumes{S}Photos{S}2024{S}a.jpg", root));
        Assert.True(LocationFilter.IsUnder($"{S}Volumes{S}Photos{S}a.jpg", root + S));
        Assert.False(LocationFilter.IsUnder($"{S}Volumes{S}Photos 2024{S}a.jpg", root));
        Assert.False(LocationFilter.IsUnder(null, root));
        // Base venue d'un autre système : l'autre séparateur est reconnu.
        Assert.True(LocationFilter.IsUnder(@"G:\Photos\a.jpg", "G:/Photos") || LocationFilter.IsUnder(@"G:\Photos\a.jpg", @"G:\Photos"));
    }

    [Fact]
    public void Filter_keeps_checked_locations_and_optionally_the_others_and_survives_a_round_trip()
    {
        var c = $"{S}c{S}Photos";
        var g = $"{S}g{S}Archives";
        IReadOnlyList<string> all = [c, g];
        var onlyC = new LocationFilter([c], IncludeOthers: false);
        Assert.True(onlyC.Accepts($"{c}{S}a.jpg", all));
        Assert.False(onlyC.Accepts($"{g}{S}a.jpg", all));
        Assert.False(onlyC.Accepts($"{S}ailleurs{S}a.jpg", all));
        Assert.True((onlyC with { IncludeOthers = true }).Accepts($"{S}ailleurs{S}a.jpg", all));
        Assert.False(onlyC.IsEverything(all));
        Assert.True(new LocationFilter([g, c], true).IsEverything(all));

        var back = LocationFilter.Deserialize(onlyC.Serialize());
        Assert.NotNull(back);
        Assert.Equal([c], back.Roots);
        Assert.False(back.IncludeOthers);
        Assert.Null(LocationFilter.Deserialize("pas du json"));
        Assert.Null(LocationFilter.Deserialize(null));

        var (perRoot, others) = LocationFilter.Count([$"{c}{S}1.jpg", $"{c}{S}x{S}2.jpg", $"{g}{S}3.jpg", $"{S}z{S}4.jpg"], all);
        Assert.Equal([2, 1], perRoot);
        Assert.Equal(1, others);
    }

    [Fact]
    public void Classic_search_and_collections_follow_the_location_filter()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var c = Path.Combine(tmp.Path, "C");
        var g = Path.Combine(tmp.Path, "G");
        void Add(string path) => db.UpsertPhoto(new PhotoRecord { Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = "Une plage." });
        Add(Path.Combine(c, "a.jpg"));
        Add(Path.Combine(c, "sous", "b.jpg"));
        Add(Path.Combine(g, "c.jpg"));
        Add(Path.Combine(tmp.Path, "G2", "d.jpg")); // voisin au nom plus long : pas dans G

        IReadOnlyList<string> all = [c, g];
        var onlyC = new LocationScope(new LocationFilter([c], false), all);
        Assert.Equal(2, db.Search("plage", scope: onlyC).Count);
        Assert.Equal(2, db.CountSearch(string.Empty, onlyC));
        var onlyG = new LocationScope(new LocationFilter([g], false), all);
        Assert.Equal("c.jpg", Assert.Single(db.Search(string.Empty, scope: onlyG)).FileName);
        var others = new LocationScope(new LocationFilter([], true), all);
        Assert.Equal("d.jpg", Assert.Single(db.Search(string.Empty, scope: others)).FileName);
        Assert.Equal(4, db.Search(string.Empty, scope: new LocationScope(new LocationFilter([c, g], true), all)).Count);
        Assert.Empty(db.Search(string.Empty, scope: new LocationScope(new LocationFilter([], false), all)));
        var b = db.Search("b.jpg").Single();
        Assert.True(db.Matches(b.Id, string.Empty, onlyC));
        Assert.False(db.Matches(b.Id, string.Empty, onlyG));

        db.SaveCollection("Plages de C", "plage", naturalLanguage: false, precision: 1, new LocationFilter([c], false));
        db.SaveCollection("Toutes", "plage", naturalLanguage: false, precision: 1);
        var saved = db.GetCollections();
        Assert.Equal([c], saved.Single(x => x.Name == "Plages de C").Locations!.Roots);
        Assert.Null(saved.Single(x => x.Name == "Toutes").Locations);
    }

    // ---------- robots.txt, pages, plans du site ----------

    [Fact]
    public void Robots_txt_uses_our_group_or_the_star_group_with_longest_match_and_wildcards()
    {
        var robots = RobotsTxt.Parse("""
            User-agent: Googlebot
            Disallow: /

            User-agent: *
            Disallow: /prive/
            Allow: /prive/public
            Disallow: /*.pdf$
            Disallow: /recherche?
            Crawl-delay: 2
            Sitemap: https://exemple.ch/plan.xml
            """);
        Assert.True(robots.IsAllowed("/galerie/oiseaux"));
        Assert.False(robots.IsAllowed("/prive/a.html"));
        Assert.True(robots.IsAllowed("/prive/public/a.html"));
        Assert.False(robots.IsAllowed("/docs/cv.pdf"));
        Assert.True(robots.IsAllowed("/docs/cv.pdf.html"));
        Assert.False(robots.IsAllowed("/recherche?q=x"));
        Assert.True(robots.IsAllowed("/robots.txt"));
        Assert.Equal(TimeSpan.FromSeconds(2), robots.CrawlDelay);
        Assert.Equal(["https://exemple.ch/plan.xml"], robots.Sitemaps);

        var mine = RobotsTxt.Parse("User-agent: *\nDisallow:\n\nUser-agent: photodeepview\nDisallow: /photos\n");
        Assert.False(mine.IsAllowed("/photos/a"));
        Assert.True(mine.IsAllowed("/blog"));
        Assert.True(RobotsTxt.Parse(null).IsAllowed("/x"));
        Assert.False(RobotsTxt.DisallowAll.IsAllowed("/x"));
    }

    [Fact]
    public void Html_extractor_finds_full_size_images_and_page_links()
    {
        var page = new Uri("https://exemple.ch/galerie/");
        var content = HtmlImageExtractor.Extract("""
            <html><head><title>Galerie</title><meta property="og:image" content="/partage.jpg"></head><body>
            <img src="petite.jpg" srcset="petite.jpg 480w, grande.jpg 1600w, moyenne.jpg 1000w" alt="Un papillon">
            <img data-src="/lazy/heron.webp" src="data:image/gif;base64,AAAA" alt="Héron">
            <a href="/originaux/lac.jpg"><img src="/vignettes/lac.jpg" alt="Lac"></a>
            <img src="/wp/photo-300x200.jpg"><img src="/wp/photo-1024x683.jpg"><img src="/wp/photo.jpg" alt="WP">
            <div style="background-image: url('/fonds/brume.png')" title="Brume"></div>
            <img src="/icone.svg">
            <a href="../contact.html">Contact</a><a href="https://autre.ch/">Ailleurs</a><a href="mailto:a@b.ch">Mail</a>
            <a href="#haut">Haut</a>
            </body></html>
            """, page);
        var urls = content.Images.Select(i => i.Url.AbsolutePath).ToList();
        Assert.Contains("/galerie/grande.jpg", urls);
        Assert.DoesNotContain("/galerie/petite.jpg", urls);
        Assert.Contains("/lazy/heron.webp", urls);
        Assert.Contains("/originaux/lac.jpg", urls);
        Assert.DoesNotContain("/vignettes/lac.jpg", urls);
        Assert.Contains("/partage.jpg", urls);
        Assert.Contains("/fonds/brume.png", urls);
        Assert.Contains("/wp/photo.jpg", urls);
        Assert.DoesNotContain("/wp/photo-300x200.jpg", urls);
        Assert.DoesNotContain("/icone.svg", urls);
        Assert.Equal("Un papillon", content.Images.Single(i => i.Url.AbsolutePath.EndsWith("grande.jpg")).AltText);
        Assert.Equal("Lac", content.Images.Single(i => i.Url.AbsolutePath == "/originaux/lac.jpg").AltText);
        Assert.Contains(content.Links, l => l.AbsoluteUri == "https://exemple.ch/contact.html");
        Assert.Contains(content.Links, l => l.Host == "autre.ch");
        Assert.DoesNotContain(content.Links, l => l.Scheme == "mailto");
        Assert.Equal("1600.jpg", HtmlImageExtractor.LargestFromSrcset("800.jpg 1x, 1600.jpg 2x"));
    }

    [Fact]
    public void Sitemap_reader_reads_pages_images_and_nested_sitemaps_without_dtd()
    {
        var url = new Uri("https://exemple.ch/sitemap.xml");
        var content = SitemapReader.Parse("""
            <?xml version="1.0" encoding="UTF-8"?>
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:image="http://www.google.com/schemas/sitemap-image/1.1">
              <url><loc>https://exemple.ch/a.html</loc>
                <image:image><image:loc>https://cdn.exemple.ch/a.jpg</image:loc></image:image></url>
              <url><loc>https://exemple.ch/b.html</loc></url>
            </urlset>
            """, url);
        Assert.Equal(["https://exemple.ch/a.html", "https://exemple.ch/b.html"], content.Pages.Select(p => p.AbsoluteUri));
        var (image, page) = Assert.Single(content.Images);
        Assert.Equal("https://cdn.exemple.ch/a.jpg", image.AbsoluteUri);
        Assert.Equal("https://exemple.ch/a.html", page.AbsoluteUri);

        var index = SitemapReader.Parse("""<sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"><sitemap><loc>/s1.xml</loc></sitemap></sitemapindex>""", url);
        Assert.Equal("https://exemple.ch/s1.xml", Assert.Single(index.Sitemaps).AbsoluteUri);
        // Une DTD (entités externes) est refusée : rien n'est lu, sans erreur.
        Assert.Empty(SitemapReader.Parse("""<!DOCTYPE x [<!ENTITY e SYSTEM "file:///etc/passwd">]><urlset><url><loc>&e;</loc></url></urlset>""", url).Pages);
    }

    [Fact]
    public void Only_public_internet_addresses_are_allowed_for_other_hosts()
    {
        Assert.True(WebHttp.IsPublic(IPAddress.Parse("93.184.216.34")));
        Assert.True(WebHttp.IsPublic(IPAddress.Parse("2606:2800:220:1:248:1893:25c8:1946")));
        foreach (var local in new[] { "127.0.0.1", "10.0.0.5", "192.168.1.1", "172.16.4.2", "169.254.1.1", "100.64.0.1", "0.0.0.0", "::1", "fe80::1", "fd00::1", "::ffff:192.168.1.1" })
        {
            Assert.False(WebHttp.IsPublic(IPAddress.Parse(local)), local);
        }
        Assert.Equal("https://exemple.ch/", WebCrawler.NormalizeStart("exemple.ch")!.AbsoluteUri);
        Assert.Null(WebCrawler.NormalizeStart("ftp://exemple.ch"));
        Assert.Null(WebCrawler.NormalizeStart("https://moi:secret@exemple.ch"));
        Assert.True(WebCrawler.SameSite(new Uri("https://www.exemple.ch/a"), new Uri("http://exemple.ch/")));
    }

    // ---------- Lecture d'un site (serveur simulé) ----------

    /// <summary>Serveur web simulé : adresse → (code, type, contenu). Compte les requêtes.</summary>
    private sealed class FakeSite : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Code, string Type, byte[] Body)> Pages { get; } = new(StringComparer.Ordinal);
        public List<string> Requests { get; } = [];

        public void Html(string url, string html) => Pages[url] = (HttpStatusCode.OK, "text/html; charset=utf-8", System.Text.Encoding.UTF8.GetBytes(html));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            lock (Requests) Requests.Add(url);
            if (!Pages.TryGetValue(url, out var page)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
            var content = new ByteArrayContent(page.Body);
            content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(page.Type);
            return Task.FromResult(new HttpResponseMessage(page.Code) { Content = content, RequestMessage = request });
        }
    }

    private static readonly WebCrawlOptions Fast = new() { Delay = TimeSpan.Zero, MinImageSide = 100 };

    [Fact]
    public async Task Crawler_respects_robots_follows_same_site_links_and_stops_at_the_page_limit()
    {
        var site = new FakeSite();
        site.Pages["https://exemple.ch/robots.txt"] = (HttpStatusCode.OK, "text/plain", "User-agent: *\nDisallow: /prive/\n"u8.ToArray());
        site.Html("https://exemple.ch/", """<a href="/galerie.html">G</a><a href="/prive/secret.html">P</a><a href="https://autre.ch/x.html">A</a><img src="/a.jpg" alt="A">""");
        site.Html("https://exemple.ch/galerie.html", """<img src="/a.jpg"><img src="/b.jpg"><a href="/page3.html">3</a>""");
        site.Html("https://exemple.ch/page3.html", """<img src="/c.jpg">""");
        site.Html("https://exemple.ch/prive/secret.html", """<img src="/secret.jpg">""");
        using var http = new HttpClient(site);
        var ct = TestContext.Current.CancellationToken;

        var result = await new WebCrawler(http, Fast).CrawlAsync(new Uri("https://exemple.ch/"), null, ct);
        Assert.True(result.Complete);
        Assert.Equal(3, result.PagesRead);
        Assert.Equal(1, result.PagesBlockedByRobots);
        Assert.Equal(["/a.jpg", "/b.jpg", "/c.jpg"], result.Images.Select(i => i.Url.AbsolutePath).Order());
        Assert.Equal(2, result.Images.Single(i => i.Url.AbsolutePath == "/a.jpg").Pages.Count);
        Assert.DoesNotContain(site.Requests, r => r.Contains("autre.ch") || r.Contains("/prive/"));

        var limited = await new WebCrawler(http, Fast with { MaxPages = 1 }).CrawlAsync(new Uri("https://exemple.ch/"), null, ct);
        Assert.False(limited.Complete);
        Assert.Equal(1, limited.PagesRead);
    }

    [Fact]
    public async Task Crawler_reads_nothing_when_robots_txt_fails_with_a_server_error()
    {
        var site = new FakeSite();
        site.Pages["https://exemple.ch/robots.txt"] = (HttpStatusCode.ServiceUnavailable, "text/plain", []);
        site.Html("https://exemple.ch/", """<img src="/a.jpg">""");
        using var http = new HttpClient(site);
        var result = await new WebCrawler(http, Fast).CrawlAsync(new Uri("https://exemple.ch/"), null, TestContext.Current.CancellationToken);
        Assert.Empty(result.Images);
        Assert.NotEmpty(result.Errors);
        Assert.False(result.Complete);
    }

    private static byte[] Jpeg(int w, int h, int seed)
    {
        var gray = new byte[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double u = (double)x / w, v = (double)y / h;
                var value = 128 + 60 * Math.Sin((u * 3 + seed) * Math.PI * (1 + seed % 3)) + 50 * Math.Cos((v * 2 + seed * 0.7) * Math.PI);
                if (seed % 2 == 0 && u > 0.6 && v < 0.4) value = 230;
                gray[y * w + x] = (byte)Math.Clamp(value, 0, 255);
            }
        MagickSecurity.Apply();
        using var image = new MagickImage(gray, new PixelReadSettings((uint)w, (uint)h, StorageType.Char, "I"));
        image.Format = MagickFormat.Jpeg;
        image.Quality = 85;
        return image.ToByteArray();
    }

    [Fact]
    public async Task Downloader_keeps_real_photos_only_with_the_right_extension_and_reuses_the_cache()
    {
        using var tmp = new TempFolder();
        var site = new FakeSite();
        site.Pages["https://exemple.ch/photo.png"] = (HttpStatusCode.OK, "image/png", Jpeg(400, 300, 2)); // le serveur se trompe de type
        site.Pages["https://exemple.ch/faux.jpg"] = (HttpStatusCode.OK, "image/jpeg", "<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray());
        site.Pages["https://exemple.ch/icone.jpg"] = (HttpStatusCode.OK, "image/jpeg", Jpeg(48, 48, 1));
        using var http = new HttpClient(site);
        var downloader = new WebImageDownloader(http, Fast);
        var ct = TestContext.Current.CancellationToken;

        var ok = await downloader.DownloadAsync(new Uri("https://exemple.ch/photo.png"), tmp.Path, ct);
        Assert.NotNull(ok.Path);
        Assert.Equal("photo.jpg", Path.GetFileName(ok.Path));
        Assert.Null((await downloader.DownloadAsync(new Uri("https://exemple.ch/faux.jpg"), tmp.Path, ct)).Path);
        Assert.Null((await downloader.DownloadAsync(new Uri("https://exemple.ch/icone.jpg"), tmp.Path, ct)).Path);
        Assert.Null((await downloader.DownloadAsync(new Uri("https://exemple.ch/absente.jpg"), tmp.Path, ct)).Path);

        var again = await downloader.DownloadAsync(new Uri("https://exemple.ch/photo.png"), tmp.Path, ct);
        Assert.True(again.FromCache);
        Assert.Equal(ok.Path, again.Path);
        Assert.Single(site.Requests, r => r.EndsWith("photo.png"));
    }

    // ---------- De bout en bout : site → index → original ----------

    [Fact]
    public async Task Website_images_are_indexed_linked_to_their_original_and_removed_when_gone()
    {
        using var tmp = new TempFolder();
        var library = Path.Combine(tmp.Path, "bibliotheque");
        Directory.CreateDirectory(library);
        await File.WriteAllBytesAsync(Path.Combine(library, "DSF1234.jpg"), Jpeg(1200, 900, 2), TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(library, "autre.jpg"), Jpeg(1200, 900, 5), TestContext.Current.CancellationToken);
        var dbPath = Path.Combine(tmp.Path, "pdv.db");
        using var db = new PhotoDatabase(dbPath);
        var ct = TestContext.Current.CancellationToken;
        IndexingPipeline Pipeline() => new(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null, new VisionSettings(), null)
        {
            Fingerprinter = new VisualFingerprinter(),
        };
        await Pipeline().RunAsync(library, null, ct);
        var original = db.Search("DSF1234").Single();
        var taken = new DateTimeOffset(2024, 5, 1, 10, 0, 0, TimeSpan.Zero);
        db.UpdateByUser(original.Id, null, taken, "X-T5", null, null, ColorMode.BlackAndWhite);

        var site = new FakeSite();
        site.Html("https://exemple.ch/", """<a href="/expo.html">Expo</a>""");
        site.Html("https://exemple.ch/expo.html", """<img src="/images/papillon.jpg" alt="Papillon blanc">""");
        site.Pages["https://exemple.ch/images/papillon.jpg"] = (HttpStatusCode.OK, "image/jpeg", Jpeg(600, 450, 2)); // export réduit
        using var http = new HttpClient(site);
        var start = new Uri("https://exemple.ch/");
        var cache = WebSiteIndexer.SiteCacheFolder(dbPath, start);
        Assert.StartsWith(WebSiteIndexer.CacheRootFor(dbPath), cache);
        var siteId = db.SaveWebSite(start.AbsoluteUri, start.Host, cache, 50);

        var fetched = await WebSiteIndexer.FetchAsync(http, Fast, start, cache, null, null, ct);
        var downloaded = Assert.Single(fetched.Downloaded);
        await IndexingPipeline.RunParallelAsync([Pipeline()], fetched.Downloaded.Select(d => d.Path), null, ct);
        var record = WebSiteIndexer.Record(db, siteId, cache, fetched.Downloaded, fetched.Crawl.Complete, fetched.Crawl.PagesRead, ct);
        Assert.Equal(new WebRecordResult(1, 0, 1, 0), record);

        var webPhoto = db.GetByPath(downloaded.Path)!;
        var info = db.GetWebImage(webPhoto.Id)!;
        Assert.Equal("https://exemple.ch/images/papillon.jpg", info.ImageUrl);
        Assert.Equal("https://exemple.ch/expo.html", info.PageUrl);
        Assert.Equal("Papillon blanc", info.AltText);
        Assert.Equal(original.Id, info.OriginalId);
        Assert.Equal(WebMatchKind.Same, info.MatchKind);
        // Les métadonnées supprimées par le site viennent de l'original.
        Assert.Equal(taken, db.GetById(webPhoto.Id)!.TakenAt);
        Assert.Equal("X-T5", db.GetById(webPhoto.Id)!.CameraModel);
        var publication = Assert.Single(db.GetWebPublications(original.Id));
        Assert.Equal("https://exemple.ch/expo.html", publication.PageUrl);
        Assert.Equal([original.Id], db.PublishedOriginalIds());
        var siteRow = Assert.Single(db.GetWebSites());
        Assert.Equal(1, siteRow.ImageCount);
        Assert.Equal(2, siteRow.PagesCrawled);

        // L'emplacement du site est son cache : le filtre sépare la bibliothèque et le site.
        IReadOnlyList<string> roots = [library, cache];
        Assert.Equal(webPhoto.Id, Assert.Single(db.Search(string.Empty, scope: new LocationScope(new LocationFilter([cache], false), roots))).Id);
        Assert.Equal(2, db.Search(string.Empty, scope: new LocationScope(new LocationFilter([library], false), roots)).Count);

        // Choix de l'utilisateur : refus de l'original, jamais remplacé par la recherche automatique.
        db.SetWebOriginalByUser(webPhoto.Id, null);
        WebOriginalMatcher.MatchAndSave(db, [webPhoto.Id], ct);
        Assert.Equal(WebMatchKind.Rejected, db.GetWebImage(webPhoto.Id)!.MatchKind);
        Assert.Empty(db.GetWebPublications(original.Id));
        db.SetWebOriginalByUser(webPhoto.Id, null, reset: true);
        WebOriginalMatcher.MatchAndSave(db, [webPhoto.Id], ct);
        Assert.Equal(original.Id, db.GetWebImage(webPhoto.Id)!.OriginalId);

        // L'image n'est plus sur le site (lecture complète) : elle est retirée de la base et du cache.
        site.Html("https://exemple.ch/expo.html", "<p>Exposition terminée</p>");
        var again = await WebSiteIndexer.FetchAsync(http, Fast, start, cache, null, null, ct);
        Assert.True(again.Crawl.Complete);
        var second = WebSiteIndexer.Record(db, siteId, cache, again.Downloaded, again.Crawl.Complete, again.Crawl.PagesRead, ct);
        Assert.Equal(1, second.Removed);
        Assert.Null(db.GetByPath(downloaded.Path));
        Assert.False(File.Exists(downloaded.Path));
        Assert.NotNull(db.GetById(original.Id)); // l'original n'est pas touché

        Assert.Equal(0, WebSiteIndexer.RemoveSite(db, siteId));
        Assert.Empty(db.GetWebSites());
        Assert.False(Directory.Exists(cache));
        Assert.True(File.Exists(Path.Combine(library, "DSF1234.jpg")));
    }

    // ---------- Lien probable avec l'original ----------

    [Fact]
    public void Probability_is_high_for_a_crop_or_a_grayscale_copy_and_low_for_another_photo()
    {
        // Valeurs mesurées sur des copies réelles (distance dHash, score visuel « Ensemble »).
        Assert.True(WebOriginalMatcher.Probability(0, 0.986, null) > 0.9);   // export réduit
        Assert.True(WebOriginalMatcher.Probability(4, 0.897, null) > 0.9);   // noir et blanc
        Assert.InRange(WebOriginalMatcher.Probability(31, 0.889, null), WebOriginalMatcher.ProbableThreshold, 0.9); // recadrage 80 %
        Assert.InRange(WebOriginalMatcher.Probability(22, 0.856, null), WebOriginalMatcher.CandidateThreshold, WebOriginalMatcher.ProbableThreshold); // miroir : candidat, à faire vérifier par l'IA
        Assert.True(WebOriginalMatcher.Probability(28, 0.740, null) < WebOriginalMatcher.CandidateThreshold); // autre photo
        // Le sujet (vecteur) départage : même sujet → plus probable, autre sujet → moins.
        Assert.True(WebOriginalMatcher.Probability(31, 0.889, 0.95) > WebOriginalMatcher.Probability(31, 0.889, 0.2));
        Assert.InRange(WebOriginalMatcher.Probability(null, 0.5, 0.0), 0, 1);
    }

    [Theory]
    [InlineData("""{"meme_photo": true, "confiance": 0.92}""", true, 0.92)]
    [InlineData("""<think>hmm</think>```json\n{"meme_photo":false,"confiance":85}\n```""", false, 0.85)]
    [InlineData("Oui, c'est la même prise de vue.", true, 0.7)]
    [InlineData("No.", false, 0.7)]
    public void Verifier_reads_json_or_a_plain_yes_no(string answer, bool same, double confidence)
    {
        var verdict = WebOriginalVerifier.ParseAnswer(answer);
        Assert.NotNull(verdict);
        Assert.Equal(same, verdict.Value.SameShot);
        Assert.Equal(confidence, verdict.Value.Confidence, 3);
        Assert.Null(WebOriginalVerifier.ParseAnswer("Je ne sais pas"));
        Assert.Null(WebOriginalVerifier.ParseAnswer(""));
    }

    private sealed class FakeVision(string answer) : IVisionClient
    {
        public int Calls { get; private set; }
        public PreparedImage? LastImage { get; private set; }

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastImage = image;
            return Task.FromResult(answer);
        }
    }

    private static byte[] Cropped(byte[] jpeg, double keep)
    {
        MagickSecurity.Apply();
        using var image = new MagickImage(jpeg);
        var w = (uint)(image.Width * keep);
        var h = (uint)(image.Height * keep);
        image.Crop(new MagickGeometry((int)((image.Width - w) / 2), (int)((image.Height - h) / 2), w, h));
        image.ResetPage();
        image.Resize(w * 2 / 3, h * 2 / 3);
        image.Format = MagickFormat.Jpeg;
        return image.ToByteArray();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cropped_web_image_with_another_name_gets_a_probable_original_that_the_ai_confirms_or_rejects(bool aiSaysYes)
    {
        using var tmp = new TempFolder();
        var ct = TestContext.Current.CancellationToken;
        var library = Path.Combine(tmp.Path, "bibliotheque");
        Directory.CreateDirectory(library);
        var originalBytes = Jpeg(1200, 900, 2);
        await File.WriteAllBytesAsync(Path.Combine(library, "DSF1234.jpg"), originalBytes, ct);
        await File.WriteAllBytesAsync(Path.Combine(library, "autre.jpg"), Jpeg(1200, 900, 5), ct);
        var dbPath = Path.Combine(tmp.Path, "pdv.db");
        using var db = new PhotoDatabase(dbPath);
        IndexingPipeline Pipeline() => new(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null, new VisionSettings(), null)
        {
            Fingerprinter = new VisualFingerprinter(),
        };
        await Pipeline().RunAsync(library, null, ct);
        var original = db.Search("DSF1234").Single();
        var taken = new DateTimeOffset(2024, 5, 1, 10, 0, 0, TimeSpan.Zero);
        db.UpdateByUser(original.Id, null, taken, "X-T5", null, null, ColorMode.BlackAndWhite);

        var site = new FakeSite();
        site.Html("https://exemple.ch/", """<img src="/wp-content/uploads/papillon-blanc-expo.jpg">""");
        site.Pages["https://exemple.ch/wp-content/uploads/papillon-blanc-expo.jpg"] = (HttpStatusCode.OK, "image/jpeg", Cropped(originalBytes, 0.6));
        using var http = new HttpClient(site);
        var start = new Uri("https://exemple.ch/");
        var cache = WebSiteIndexer.SiteCacheFolder(dbPath, start);
        var siteId = db.SaveWebSite(start.AbsoluteUri, start.Host, cache, 50);
        var fetched = await WebSiteIndexer.FetchAsync(http, Fast, start, cache, null, null, ct);
        await IndexingPipeline.RunParallelAsync([Pipeline()], fetched.Downloaded.Select(d => d.Path), null, ct);
        var record = WebSiteIndexer.Record(db, siteId, cache, fetched.Downloaded, fetched.Crawl.Complete, fetched.Crawl.PagesRead, ct);

        var webPhoto = db.GetByPath(Assert.Single(fetched.Downloaded).Path)!;
        var info = db.GetWebImage(webPhoto.Id)!;
        Assert.Equal(original.Id, info.OriginalId);
        Assert.Equal(WebMatchKind.Probable, info.MatchKind); // recadrage serré : pas sûr, mais probable
        Assert.InRange(info.MatchScore ?? 0, WebOriginalMatcher.ProbableThreshold, 1);
        var candidates = db.GetWebCandidates(webPhoto.Id);
        Assert.Equal(original.Id, candidates[0].CandidateId);
        Assert.DoesNotContain(candidates, c => c.CandidateId == webPhoto.Id);
        Assert.Equal(1, record.Probable);

        Assert.Equal([webPhoto.Id], WebOriginalVerifier.NeedingVerification(db, [webPhoto.Id]));
        var vision = new FakeVision(aiSaysYes ? """{"meme_photo": true, "confiance": 0.9}""" : """{"meme_photo": false, "confiance": 0.8}""");
        var confirmed = await WebOriginalVerifier.VerifyAsync(db, vision, webPhoto.Id, ct);
        Assert.Equal(aiSaysYes, confirmed);
        Assert.NotNull(vision.LastImage);
        Assert.Equal("image/jpeg", vision.LastImage.MimeType);
        info = db.GetWebImage(webPhoto.Id)!;
        if (aiSaysYes)
        {
            Assert.Equal(WebMatchKind.AiConfirmed, info.MatchKind);
            Assert.Equal(original.Id, info.OriginalId);
            Assert.Equal(taken, db.GetById(webPhoto.Id)!.TakenAt);
            Assert.Equal(1, vision.Calls);
            // Une nouvelle recherche automatique ne défait pas la confirmation.
            WebOriginalMatcher.MatchAndSave(db, [webPhoto.Id], ct);
            Assert.Equal(WebMatchKind.AiConfirmed, db.GetWebImage(webPhoto.Id)!.MatchKind);
        }
        else
        {
            Assert.Equal(WebMatchKind.None, info.MatchKind);
            Assert.Null(info.OriginalId);
            Assert.False(db.GetWebCandidates(webPhoto.Id).Single(c => c.CandidateId == original.Id).AiVerdict);
            Assert.Empty(WebOriginalVerifier.NeedingVerification(db, [webPhoto.Id])); // déjà jugé : pas de nouvel appel
            db.ClearWebCandidateVerdicts(webPhoto.Id); // « Chercher l'original à nouveau » : l'IA juge à nouveau
            Assert.Equal([webPhoto.Id], WebOriginalVerifier.NeedingVerification(db, [webPhoto.Id]));
        }
    }

    [Fact]
    public void Removing_a_site_deletes_its_cache_even_when_the_paths_go_through_a_symbolic_link()
    {
        // macOS : /var est un lien vers /private/var ; SQLite renvoie le chemin résolu, le site garde l'autre.
        using var tmp = new TempFolder();
        // « alias » imite /var → /private/var ; « lien » pointe vers alias/reel, une cible qui passe elle-même par un lien.
        var real = Path.Combine(tmp.Path, "prive", "reel");
        Directory.CreateDirectory(real);
        var alias = Path.Combine(tmp.Path, "alias");
        var link = Path.Combine(tmp.Path, "lien");
        try
        {
            Directory.CreateSymbolicLink(alias, Path.Combine(tmp.Path, "prive"));
            Directory.CreateSymbolicLink(link, Path.Combine(alias, "reel"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("liens symboliques non autorisés ici");
        }
        using var db = new PhotoDatabase(Path.Combine(real, "pdv.db"));
        var start = new Uri("https://exemple.ch/");
        var cacheThroughLink = WebSiteIndexer.SiteCacheFolder(Path.Combine(link, "pdv.db"), start);
        Directory.CreateDirectory(Path.Combine(cacheThroughLink, "abc"));
        File.WriteAllText(Path.Combine(cacheThroughLink, "abc", "image.jpg"), "x");
        var siteId = db.SaveWebSite(start.AbsoluteUri, start.Host, cacheThroughLink, 10);

        Assert.Equal(WebSiteIndexer.ResolvedPath(Path.Combine(real, "pdv.db")), WebSiteIndexer.ResolvedPath(Path.Combine(link, "pdv.db")));
        WebSiteIndexer.RemoveSite(db, siteId);
        Assert.False(Directory.Exists(cacheThroughLink));
        Assert.True(File.Exists(Path.Combine(real, "pdv.db")));
    }
}
