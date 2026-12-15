using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Web;

namespace PhotoDeepView.Core.Storage;

/// <summary>Sites web indexés, images trouvées sur ces sites et leur original dans la bibliothèque.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Empreinte SHA-256 de chaque photo.</summary>
    public IReadOnlyDictionary<long, string> GetAllSha256()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, sha256 FROM photos;";
        using var r = cmd.ExecuteReader();
        var map = new Dictionary<long, string>();
        while (r.Read()) map[r.GetInt64(0)] = r.GetString(1);
        return map;
    }

    public IReadOnlyList<WebSite> GetWebSites() => QueryWebSites(string.Empty);

    public WebSite? GetWebSite(long id) => QueryWebSites("WHERE s.id = $id", ("$id", id)).FirstOrDefault();

    public WebSite? GetWebSiteByUrl(string url) => QueryWebSites("WHERE s.url = $u", ("$u", url)).FirstOrDefault();

    private List<WebSite> QueryWebSites(string where, params (string Name, object Value)[] parameters)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"""
            SELECT s.id, s.url, s.host, s.cache_folder, s.page_limit, s.pages_crawled, s.last_crawl_utc,
                   (SELECT count(*) FROM web_images w WHERE w.site_id = s.id)
            FROM web_sites s {where} ORDER BY s.url;
            """;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        using var r = cmd.ExecuteReader();
        var list = new List<WebSite>();
        while (r.Read())
        {
            list.Add(new WebSite(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5),
                r.IsDBNull(6) ? null : DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture), r.GetInt32(7)));
        }
        return list;
    }

    /// <summary>Ajoute un site (ou met à jour sa limite de pages s'il existe) et renvoie son identifiant.</summary>
    public long SaveWebSite(string url, string host, string cacheFolder, int pageLimit)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO web_sites (url, host, cache_folder, page_limit, created_utc) VALUES ($u, $h, $c, $l, $now)
            ON CONFLICT(url) DO UPDATE SET page_limit = excluded.page_limit
            RETURNING id;
            """;
        cmd.Parameters.AddWithValue("$u", url);
        cmd.Parameters.AddWithValue("$h", host);
        cmd.Parameters.AddWithValue("$c", cacheFolder);
        cmd.Parameters.AddWithValue("$l", Math.Clamp(pageLimit, 1, WebCrawlOptions.MaxPagesLimit));
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Note la fin d'une lecture du site.</summary>
    public void MarkWebSiteCrawled(long siteId, int pages) =>
        Execute("UPDATE web_sites SET pages_crawled = $p, last_crawl_utc = $now WHERE id = $id;", null,
            ("$id", siteId), ("$p", pages), ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));

    /// <summary>
    /// Retire un site et toutes ses images de la base (les photos de la bibliothèque ne sont pas touchées).
    /// Renvoie le nombre d'images retirées.
    /// </summary>
    public int DeleteWebSite(long siteId)
    {
        using var tx = _connection.BeginTransaction();
        var ids = WebPhotoIds(siteId, tx);
        foreach (var id in ids) Execute("DELETE FROM photos WHERE id = $id;", tx, ("$id", id));
        Execute("DELETE FROM web_sites WHERE id = $id;", tx, ("$id", siteId));
        tx.Commit();
        return ids.Count;
    }

    /// <summary>Photos qui sont des images du web (d'un site, ou de tous si <paramref name="siteId"/> est null).</summary>
    public IReadOnlyList<long> WebPhotoIds(long? siteId = null) => WebPhotoIds(siteId, null);

    private List<long> WebPhotoIds(long? siteId, SqliteTransaction? tx)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = siteId is null ? "SELECT photo_id FROM web_images;" : "SELECT photo_id FROM web_images WHERE site_id = $s;";
        if (siteId is not null) cmd.Parameters.AddWithValue("$s", siteId.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>Enregistre (ou met à jour) l'image du web qu'est la photo <paramref name="photoId"/>, avec les pages où elle paraît.</summary>
    public void SaveWebImage(long photoId, long siteId, string imageUrl, IReadOnlyList<string> pages, string? altText)
    {
        if (pages.Count == 0) throw new ArgumentException("Au moins une page.", nameof(pages));
        using var tx = _connection.BeginTransaction();
        Execute("""
            INSERT INTO web_images (photo_id, site_id, image_url, page_url, alt_text, fetched_utc) VALUES ($p, $s, $i, $page, $alt, $now)
            ON CONFLICT(photo_id) DO UPDATE SET site_id = excluded.site_id, image_url = excluded.image_url,
                page_url = excluded.page_url, alt_text = coalesce(excluded.alt_text, alt_text), fetched_utc = excluded.fetched_utc;
            """, tx, ("$p", photoId), ("$s", siteId), ("$i", imageUrl), ("$page", pages[0]),
            ("$alt", string.IsNullOrWhiteSpace(altText) ? DBNull.Value : altText.Trim()),
            ("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
        Execute("DELETE FROM web_image_pages WHERE photo_id = $p;", tx, ("$p", photoId));
        foreach (var page in pages.Distinct(StringComparer.Ordinal))
        {
            Execute("INSERT INTO web_image_pages (photo_id, page_url) VALUES ($p, $u);", tx, ("$p", photoId), ("$u", page));
        }
        tx.Commit();
    }

    public WebImageInfo? GetWebImage(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT w.photo_id, w.site_id, s.url, w.image_url, w.page_url, w.alt_text, w.original_id, w.match_score, w.match_kind
            FROM web_images w JOIN web_sites s ON s.id = w.site_id WHERE w.photo_id = $p;
            """;
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        var info = new WebImageInfo(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
            r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetInt64(6), r.IsDBNull(7) ? null : r.GetDouble(7),
            (WebMatchKind)r.GetInt32(8), []);
        r.Close();
        using var pages = _connection.CreateCommand();
        pages.CommandText = "SELECT page_url FROM web_image_pages WHERE photo_id = $p ORDER BY page_url;";
        pages.Parameters.AddWithValue("$p", photoId);
        using var pr = pages.ExecuteReader();
        var list = new List<string>();
        while (pr.Read()) list.Add(pr.GetString(0));
        return info with { Pages = list.Count == 0 ? [info.PageUrl] : list };
    }

    /// <summary>Images du web dont la photo <paramref name="originalId"/> est l'original (refus de l'utilisateur exclus).</summary>
    public IReadOnlyList<WebPublication> GetWebPublications(long originalId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT w.photo_id, s.url, w.image_url, w.page_url, w.match_kind, w.match_score
            FROM web_images w JOIN web_sites s ON s.id = w.site_id
            WHERE w.original_id = $o AND w.match_kind <> 5 ORDER BY s.url, w.page_url;
            """;
        cmd.Parameters.AddWithValue("$o", originalId);
        using var r = cmd.ExecuteReader();
        var list = new List<WebPublication>();
        while (r.Read())
        {
            list.Add(new WebPublication(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), (WebMatchKind)r.GetInt32(4),
                r.IsDBNull(5) ? null : r.GetDouble(5)));
        }
        return list;
    }

    /// <summary>Photos de la bibliothèque publiées sur le web (qui sont l'original d'au moins une image d'un site).</summary>
    public IReadOnlyList<long> PublishedOriginalIds()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT original_id FROM web_images WHERE original_id IS NOT NULL AND match_kind <> 5 ORDER BY original_id DESC;";
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>
    /// Enregistre l'original trouvé automatiquement. Un choix de l'utilisateur (original choisi à la main, ou refusé)
    /// n'est jamais remplacé.
    /// </summary>
    public void SetWebOriginalAuto(long webPhotoId, long? originalId, double? score, WebMatchKind kind) =>
        Execute("""
            UPDATE web_images SET original_id = $o, match_score = $s, match_kind = $k
            WHERE photo_id = $p AND match_kind NOT IN (4, 5);
            """, null, ("$p", webPhotoId), ("$o", (object?)originalId ?? DBNull.Value), ("$s", (object?)score ?? DBNull.Value),
            ("$k", (int)(originalId is null ? WebMatchKind.None : kind)));

    /// <summary>
    /// Choix de l'utilisateur : <paramref name="originalId"/> est l'original (Manual), ou null pour dire que l'original
    /// proposé n'est pas le bon (Rejected). <paramref name="reset"/> : rendre la main à la recherche automatique.
    /// </summary>
    public void SetWebOriginalByUser(long webPhotoId, long? originalId, bool reset = false) =>
        Execute("UPDATE web_images SET original_id = $o, match_score = NULL, match_kind = $k WHERE photo_id = $p;", null,
            ("$p", webPhotoId), ("$o", (object?)originalId ?? DBNull.Value),
            ("$k", (int)(reset ? WebMatchKind.None : originalId is null ? WebMatchKind.Rejected : WebMatchKind.Manual)));

    /// <summary>
    /// Reprend dans la fiche de l'image du web la date de prise de vue, l'appareil et le lieu de l'original
    /// (les sites suppriment souvent ces métadonnées). Seuls les champs vides sont complétés ; une fiche modifiée à la main n'est pas touchée.
    /// </summary>
    public void FillWebImageFromOriginal(long webPhotoId, long originalId) =>
        Execute("""
            UPDATE photos SET
                taken_at = coalesce(taken_at, (SELECT o.taken_at FROM photos o WHERE o.id = $o)),
                camera_model = coalesce(camera_model, (SELECT o.camera_model FROM photos o WHERE o.id = $o)),
                latitude = coalesce(latitude, (SELECT o.latitude FROM photos o WHERE o.id = $o)),
                longitude = coalesce(longitude, (SELECT o.longitude FROM photos o WHERE o.id = $o))
            WHERE id = $p AND user_edited = 0;
            """, null, ("$p", webPhotoId), ("$o", originalId));

    /// <summary>
    /// Remplace les originaux possibles d'une image du web. L'avis déjà donné par l'IA sur un candidat qui reste est gardé.
    /// </summary>
    public void ReplaceWebCandidates(long webPhotoId, IReadOnlyList<(long CandidateId, double Score)> candidates)
    {
        using var tx = _connection.BeginTransaction();
        var keep = string.Join(",", candidates.Select(c => c.CandidateId.ToString(CultureInfo.InvariantCulture)));
        Execute($"DELETE FROM web_candidates WHERE photo_id = $p{(keep.Length == 0 ? string.Empty : $" AND candidate_id NOT IN ({keep})")};", tx,
            ("$p", webPhotoId));
        foreach (var (id, score) in candidates)
        {
            Execute("""
                INSERT INTO web_candidates (photo_id, candidate_id, score) VALUES ($p, $c, $s)
                ON CONFLICT(photo_id, candidate_id) DO UPDATE SET score = excluded.score;
                """, tx, ("$p", webPhotoId), ("$c", id), ("$s", score));
        }
        tx.Commit();
    }

    /// <summary>Originaux possibles d'une image du web, du plus au moins probable.</summary>
    public IReadOnlyList<WebCandidate> GetWebCandidates(long webPhotoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT candidate_id, score, ai_verdict, ai_score FROM web_candidates WHERE photo_id = $p ORDER BY score DESC;";
        cmd.Parameters.AddWithValue("$p", webPhotoId);
        using var r = cmd.ExecuteReader();
        var list = new List<WebCandidate>();
        while (r.Read())
        {
            list.Add(new WebCandidate(r.GetInt64(0), r.GetDouble(1), r.IsDBNull(2) ? null : r.GetInt64(2) != 0, r.IsDBNull(3) ? null : r.GetDouble(3)));
        }
        return list;
    }

    /// <summary>Enregistre l'avis du modèle d'IA sur un candidat.</summary>
    public void SetWebCandidateVerdict(long webPhotoId, long candidateId, bool sameShot, double confidence) =>
        Execute("UPDATE web_candidates SET ai_verdict = $v, ai_score = $s WHERE photo_id = $p AND candidate_id = $c;", null,
            ("$p", webPhotoId), ("$c", candidateId), ("$v", sameShot ? 1 : 0), ("$s", Math.Clamp(confidence, 0, 1)));

    /// <summary>Oublie l'avis de l'IA sur les originaux possibles d'une image (nouvelle recherche demandée par l'utilisateur).</summary>
    public void ClearWebCandidateVerdicts(long webPhotoId) =>
        Execute("UPDATE web_candidates SET ai_verdict = NULL, ai_score = NULL WHERE photo_id = $p;", null, ("$p", webPhotoId));
}
