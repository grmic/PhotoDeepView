namespace PhotoDeepView.Core.Web;

/// <summary>
/// Règles d'un fichier robots.txt pour PhotoDeepView (groupe « PhotoDeepView », sinon « * ») : la règle Allow/Disallow
/// la plus longue qui correspond l'emporte (à égalité, Allow), avec les jokers « * » et « $ » (RFC 9309).
/// </summary>
public sealed class RobotsTxt
{
    public const string AgentToken = "PhotoDeepView";

    private readonly List<(bool Allow, string Pattern)> _rules;

    private RobotsTxt(List<(bool, string)> rules, TimeSpan? crawlDelay, IReadOnlyList<string> sitemaps)
    {
        _rules = rules;
        CrawlDelay = crawlDelay;
        Sitemaps = sitemaps;
    }

    /// <summary>Aucune règle (pas de robots.txt) : tout est permis.</summary>
    public static RobotsTxt AllowAll { get; } = new([], null, []);

    /// <summary>Tout est interdit (robots.txt inaccessible pour une raison d'autorisation, RFC 9309 § 2.3.1.4).</summary>
    public static RobotsTxt DisallowAll { get; } = new([(false, "/")], null, []);

    /// <summary>Délai demandé entre deux requêtes (« Crawl-delay »), s'il y en a un.</summary>
    public TimeSpan? CrawlDelay { get; }

    /// <summary>Adresses des plans du site (lignes « Sitemap: »).</summary>
    public IReadOnlyList<string> Sitemaps { get; }

    private sealed class Group
    {
        public List<string> Agents { get; } = [];
        public List<(bool Allow, string Pattern)> Rules { get; } = [];
        public TimeSpan? Delay { get; set; }
    }

    public static RobotsTxt Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return AllowAll;
        var groups = new List<Group>();
        var sitemaps = new List<string>();
        Group? current = null;
        var lastWasAgent = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine;
            var hash = line.IndexOf('#', StringComparison.Ordinal);
            if (hash >= 0) line = line[..hash];
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) continue;
            var key = line[..colon].Trim().ToLowerInvariant();
            var value = line[(colon + 1)..].Trim();
            if (key == "user-agent")
            {
                if (current is null || !lastWasAgent)
                {
                    current = new Group();
                    groups.Add(current);
                }
                current.Agents.Add(value.ToLowerInvariant());
                lastWasAgent = true;
                continue;
            }
            lastWasAgent = false;
            switch (key)
            {
                case "allow" or "disallow" when current is not null:
                    if (value.Length > 0) current.Rules.Add((key == "allow", value));
                    break;
                case "crawl-delay" when current is not null:
                    if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                        && seconds >= 0)
                    {
                        current.Delay = TimeSpan.FromSeconds(Math.Min(seconds, 60));
                    }
                    break;
                case "sitemap":
                    if (value.Length > 0) sitemaps.Add(value);
                    break;
            }
        }

        var token = AgentToken.ToLowerInvariant();
        var mine = groups.Where(g => g.Agents.Any(a => a != "*" && a.Length > 0 && token.StartsWith(a, StringComparison.Ordinal))).ToList();
        if (mine.Count == 0) mine = groups.Where(g => g.Agents.Contains("*")).ToList();
        var rules = mine.SelectMany(g => g.Rules).ToList();
        var delay = mine.Select(g => g.Delay).FirstOrDefault(d => d is not null);
        return new RobotsTxt(rules, delay, sitemaps);
    }

    /// <summary>Vrai si la page (chemin + requête, ex. « /galerie?page=2 ») peut être lue.</summary>
    public bool IsAllowed(string pathAndQuery)
    {
        if (string.IsNullOrEmpty(pathAndQuery)) pathAndQuery = "/";
        if (pathAndQuery.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase)) return true;
        var bestLength = -1;
        var allowed = true;
        foreach (var (allow, pattern) in _rules)
        {
            if (!Matches(pattern, pathAndQuery)) continue;
            if (pattern.Length > bestLength || (pattern.Length == bestLength && allow))
            {
                bestLength = pattern.Length;
                allowed = allow;
            }
        }
        return allowed;
    }

    /// <summary>Correspondance d'un motif robots.txt (préfixe, « * » = n'importe quoi, « $ » final = fin du chemin).</summary>
    internal static bool Matches(string pattern, string path)
    {
        var anchored = pattern.EndsWith('$');
        if (anchored) pattern = pattern[..^1];
        var regex = "^" + string.Join(".*", pattern.Split('*').Select(System.Text.RegularExpressions.Regex.Escape)) + (anchored ? "$" : string.Empty);
        try
        {
            return System.Text.RegularExpressions.Regex.IsMatch(path, regex, System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(100));
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return true; // motif piégé : prudence, la règle s'applique
        }
    }
}
