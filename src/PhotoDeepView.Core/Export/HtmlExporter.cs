using System.Globalization;
using System.Text;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Export;

/// <summary>Réglages de l'export HTML.</summary>
public sealed record HtmlExportOptions
{
    public string Title { get; init; } = "Photos";

    /// <summary>Attributs affichés, dans l'ordre (clés de <see cref="ExportFields"/>). Vide : le choix par défaut.</summary>
    public IReadOnlyList<string> Fields { get; init; } = [];
}

/// <summary>
/// Mini-site autonome, lisible hors ligne dans n'importe quel navigateur : une page d'accueil en grille avec recherche,
/// une page par photo (image réduite et attributs choisis). Aucune ressource externe : ni police, ni script, ni image
/// venant d'Internet. Les originaux ne sont pas copiés ; rien n'est écrasé (dossier nouveau, nom « (2) » si besoin).
/// </summary>
public static class HtmlExporter
{
    public const int ThumbnailSide = 480;
    public const int ImageSide = 1600;

    /// <summary>Politique de sécurité de chaque page : rien ne peut être chargé depuis Internet.</summary>
    internal const string ContentSecurityPolicy =
        "default-src 'none'; img-src 'self' file: data:; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";

    /// <summary>Crée le dossier du site dans <paramref name="parentFolder"/> et renvoie le chemin de sa page index.html.</summary>
    public static async Task<string> CreateAsync(string parentFolder, IReadOnlyList<ExportItem> items, HtmlExportOptions options,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var root = UniqueFolder(parentFolder, SafeName(options.Title));
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "vignettes"));
        Directory.CreateDirectory(Path.Combine(root, "images"));
        Directory.CreateDirectory(Path.Combine(root, "photos"));
        var fields = ExportFields.Resolve(options.Fields);
        var thumbs = new MagickImagePreparer(maxLongSide: ThumbnailSide, jpegQuality: 80);
        var large = new MagickImagePreparer(maxLongSide: ImageSide, jpegQuality: 85);
        var hasImage = new bool[items.Count];

        for (var i = 0; i < items.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = items[i].Photo.Path;
            var name = ImageName(i);
            try
            {
                if (File.Exists(file) && thumbs.CanPrepare(file))
                {
                    var small = await thumbs.PrepareAsync(file, cancellationToken).ConfigureAwait(false);
                    await File.WriteAllBytesAsync(Path.Combine(root, "vignettes", name), small.Bytes, cancellationToken).ConfigureAwait(false);
                    var big = await large.PrepareAsync(file, cancellationToken).ConfigureAwait(false);
                    await File.WriteAllBytesAsync(Path.Combine(root, "images", name), big.Bytes, cancellationToken).ConfigureAwait(false);
                    hasImage[i] = true;
                }
            }
            catch (Exception ex) when (ex is ImageMagick.MagickException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                hasImage[i] = false;
            }
            await File.WriteAllTextAsync(Path.Combine(root, "photos", PageName(i)),
                PhotoPage(items, i, fields, options.Title, hasImage[i]), new UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            progress?.Report(i + 1);
        }

        var index = Path.Combine(root, "index.html");
        await File.WriteAllTextAsync(index, IndexPage(items, fields, options.Title, hasImage), new UTF8Encoding(false), cancellationToken)
            .ConfigureAwait(false);
        return index;
    }

    /// <summary>Dossier qui n'existe pas encore : « titre », sinon « titre (2) », « titre (3) »…</summary>
    internal static string UniqueFolder(string parent, string name)
    {
        var path = Path.Combine(parent, name);
        for (var n = 2; Directory.Exists(path) || File.Exists(path); n++) path = Path.Combine(parent, $"{name} ({n})");
        return path;
    }

    private static string ImageName(int i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1:0000}.jpg");

    private static string PageName(int i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1:0000}.html");

    /// <summary>Échappe les caractères spéciaux du HTML ; les accents restent lisibles (pages en UTF-8).</summary>
    /// <summary>Texte alternatif de l'image : celui que l'utilisateur a validé, sinon le nom du fichier.</summary>
    private static string AltOf(ExportItem item) =>
        item.PublishText(Publishing.PublishKinds.AltText) is { Length: > 0 } alt ? alt : item.FileName;

    internal static string E(string text)
    {
        var sb = new StringBuilder(text.Length + 16);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => c.ToString(),
            });
        }
        return sb.ToString();
    }

    /// <summary>Texte sur plusieurs lignes : échappé, retours à la ligne gardés.</summary>
    private static string Multiline(string text) => E(text).ReplaceLineEndings("<br>");

    internal static string SafeName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var name = new string(title.Select(c => invalid.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim().Trim('.');
        return name.Length == 0 ? "Photos" : name.Length > 80 ? name[..80] : name;
    }

    private static string Head(string title) => $"""
        <!DOCTYPE html>
        <html lang="{L.Language}">
        <head>
        <meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="{ContentSecurityPolicy}">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <meta name="referrer" content="no-referrer">
        <title>{E(title)}</title>
        <style>{Css}</style>
        </head>
        """;

    private const string Css = """
        :root{color-scheme:light dark;--bg:#f6f6f4;--card:#fff;--text:#1d1d1f;--muted:#6b6b70;--line:#e2e2e0;--accent:#2f6fde}
        @media (prefers-color-scheme:dark){:root{--bg:#18181a;--card:#232326;--text:#ececee;--muted:#a0a0a6;--line:#34343a;--accent:#7aa7ff}}
        *{box-sizing:border-box}body{margin:0;font:15px/1.45 -apple-system,"Segoe UI",system-ui,sans-serif;background:var(--bg);color:var(--text)}
        header{position:sticky;top:0;z-index:1;display:flex;flex-wrap:wrap;gap:12px;align-items:center;padding:14px 24px;background:var(--bg);border-bottom:1px solid var(--line)}
        h1{font-size:20px;margin:0;flex:1 1 auto}.count{color:var(--muted);font-size:13px}
        input[type=search]{flex:0 1 320px;padding:8px 12px;border:1px solid var(--line);border-radius:8px;background:var(--card);color:var(--text);font-size:15px}
        main{padding:20px 24px}.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(220px,1fr));gap:16px}
        .card{background:var(--card);border:1px solid var(--line);border-radius:10px;overflow:hidden;color:inherit;text-decoration:none;display:flex;flex-direction:column}
        .card:hover{border-color:var(--accent)}.thumb{aspect-ratio:4/3;background:var(--line);display:flex;align-items:center;justify-content:center;color:var(--muted);font-size:13px}
        .thumb img{width:100%;height:100%;object-fit:contain}.info{padding:8px 10px 10px;font-size:13px}.info b{display:block;font-size:14px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
        .info p{margin:2px 0;color:var(--muted);display:-webkit-box;-webkit-line-clamp:3;-webkit-box-orient:vertical;overflow:hidden}
        .none{display:none;color:var(--muted);padding:40px 0;text-align:center}
        .photo{display:grid;grid-template-columns:minmax(0,3fr) minmax(260px,2fr);gap:24px;align-items:start}
        @media (max-width:800px){.photo{grid-template-columns:1fr}}
        .photo img{max-width:100%;max-height:82vh;display:block;margin:auto;border-radius:6px}.missing{padding:80px 0;text-align:center;color:var(--muted);background:var(--line);border-radius:6px}
        dl{margin:0}dt{font-size:12px;text-transform:uppercase;letter-spacing:.04em;color:var(--muted);margin-top:14px}dd{margin:2px 0 0;white-space:normal;overflow-wrap:anywhere}
        nav{display:flex;gap:16px;font-size:14px}nav a{color:var(--accent);text-decoration:none}nav a:hover{text-decoration:underline}
        footer{padding:16px 24px;color:var(--muted);font-size:12px}
        """;

    private static string IndexPage(IReadOnlyList<ExportItem> items, IReadOnlyList<ExportField> fields, string title, bool[] hasImage)
    {
        var html = new StringBuilder(Head(title));
        html.Append(CultureInfo.InvariantCulture, $"""
            <body>
            <header><h1>{E(title)}</h1><span class="count" id="count" data-unit="{E(L.T("photo(s)"))}">{L.F("{0} photo(s)", items.Count)}</span>
            <input type="search" id="q" placeholder="{E(L.T("Rechercher dans les photos…"))}" autofocus></header>
            <main><div class="grid" id="grid">
            """);
        for (var i = 0; i < items.Count; i++)
        {
            var values = ExportFields.Values(items[i], fields).ToList();
            var searchable = string.Join(" ", values.Select(v => v.Value).Append(items[i].FileName));
            html.Append(CultureInfo.InvariantCulture, $"<a class=\"card\" href=\"photos/{PageName(i)}\" data-text=\"{E(searchable)}\">");
            html.Append(hasImage[i]
                ? $"<div class=\"thumb\"><img src=\"vignettes/{ImageName(i)}\" alt=\"{E(AltOf(items[i]))}\" loading=\"lazy\"></div>"
                : $"<div class=\"thumb\">{E(L.T("aperçu indisponible"))}</div>");
            html.Append("<div class=\"info\">");
            var name = values.FirstOrDefault(v => v.Field.Key == "name").Value;
            html.Append("<b>").Append(E(name ?? items[i].FileName)).Append("</b>");
            foreach (var (field, value) in values.Where(v => v.Field.Key != "name").Take(3))
            {
                html.Append("<p>").Append(E(field.LongText ? ContactSheet.Shorten(value) : value.ReplaceLineEndings(" · "))).Append("</p>");
            }
            html.Append("</div></a>\n");
        }
        html.Append(CultureInfo.InvariantCulture, $"""
            </div><p class="none" id="none">{E(L.T("Aucune photo ne correspond."))}</p></main>
            <footer>{E(L.F("Exporté par PhotoDeepView le {0}. Cette page fonctionne hors ligne.", ContactSheet.Today()))}</footer>
            <script>{Script}</script>
            </body></html>
            """);
        return html.ToString();
    }

    /// <summary>Recherche dans la page : tous les mots, sans tenir compte des accents ni des majuscules.</summary>
    private const string Script = """
        (function(){
          var fold=function(s){return s.normalize('NFD').replace(/[̀-ͯ]/g,'').toLowerCase();};
          var cards=[].slice.call(document.querySelectorAll('.card'));
          cards.forEach(function(c){c._t=fold(c.getAttribute('data-text')||'');});
          var q=document.getElementById('q'),count=document.getElementById('count'),none=document.getElementById('none');
          function run(){
            var words=fold(q.value).split(/\s+/).filter(Boolean),shown=0;
            cards.forEach(function(c){var ok=words.every(function(w){return c._t.indexOf(w)>=0;});c.style.display=ok?'':'none';if(ok)shown++;});
            count.textContent=shown+' / '+cards.length+' '+count.getAttribute('data-unit');
            none.style.display=shown?'none':'block';
            try{history.replaceState(null,'',q.value?'#'+encodeURIComponent(q.value):location.pathname);}catch(e){}
          }
          if(location.hash.length>1){try{q.value=decodeURIComponent(location.hash.slice(1));}catch(e){}}
          q.addEventListener('input',run);
          if(q.value)run();
        })();
        """;

    private static string PhotoPage(IReadOnlyList<ExportItem> items, int i, IReadOnlyList<ExportField> fields, string title, bool hasImage)
    {
        var item = items[i];
        var html = new StringBuilder(Head($"{item.FileName} — {title}"));
        html.Append("<body><header><nav><a href=\"../index.html\">← ").Append(E(title)).Append("</a>");
        if (i > 0) html.Append(CultureInfo.InvariantCulture, $"<a href=\"{PageName(i - 1)}\">‹ {E(L.T("Précédente"))}</a>");
        if (i < items.Count - 1) html.Append(CultureInfo.InvariantCulture, $"<a href=\"{PageName(i + 1)}\">{E(L.T("Suivante"))} ›</a>");
        html.Append(CultureInfo.InvariantCulture, $"</nav><span class=\"count\">{i + 1} / {items.Count}</span></header>");
        html.Append("<main class=\"photo\"><div>");
        html.Append(hasImage
            ? $"<img src=\"../images/{ImageName(i)}\" alt=\"{E(AltOf(item))}\">"
            : $"<div class=\"missing\">{E(L.T("aperçu indisponible"))}</div>");
        html.Append("</div><dl>");
        foreach (var (field, value) in ExportFields.Values(item, fields))
        {
            html.Append("<dt>").Append(E(field.Label)).Append("</dt><dd>").Append(Multiline(value)).Append("</dd>");
        }
        html.Append("</dl></main></body></html>");
        return html.ToString();
    }
}
