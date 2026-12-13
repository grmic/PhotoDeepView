using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace PhotoDeepView.Core.Updates;

/// <summary>Numéro de version « 1.2.0 » ou « 1.2.0-beta.1 », comparable (une préversion passe avant la version finale).</summary>
public sealed record AppVersion(int Major, int Minor, int Patch, string? PreRelease) : IComparable<AppVersion>
{
    public bool IsPreRelease => PreRelease is not null;

    public static AppVersion? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimStart('v', 'V');
        var plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];
        string? pre = null;
        var dash = s.IndexOf('-');
        if (dash >= 0)
        {
            pre = s[(dash + 1)..];
            s = s[..dash];
            if (pre.Length == 0) pre = null;
        }
        var parts = s.Split('.');
        if (parts.Length is < 1 or > 3) return null;
        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return null;
        }
        return new AppVersion(numbers[0], numbers[1], numbers[2], pre);
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null) return 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (PreRelease is null) return other.PreRelease is null ? 0 : 1;
        if (other.PreRelease is null) return -1;
        return ComparePreRelease(PreRelease, other.PreRelease);
    }

    /// <summary>Comparaison SemVer des préversions : « beta.2 » &lt; « beta.10 » &lt; « rc.1 ».</summary>
    private static int ComparePreRelease(string a, string b)
    {
        var x = a.Split('.');
        var y = b.Split('.');
        for (var i = 0; i < Math.Min(x.Length, y.Length); i++)
        {
            var xn = int.TryParse(x[i], NumberStyles.None, CultureInfo.InvariantCulture, out var xi);
            var yn = int.TryParse(y[i], NumberStyles.None, CultureInfo.InvariantCulture, out var yi);
            var c = (xn, yn) switch
            {
                (true, true) => xi.CompareTo(yi),
                (true, false) => -1,
                (false, true) => 1,
                _ => string.CompareOrdinal(x[i], y[i]),
            };
            if (c != 0) return Math.Sign(c);
        }
        return x.Length.CompareTo(y.Length);
    }

    public override string ToString() => PreRelease is null ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{PreRelease}";
}

/// <summary>Résultat d'une vérification : la version la plus récente publiée, et si elle est plus récente que celle installée.</summary>
public sealed record UpdateInfo(AppVersion Current, AppVersion? Latest, string? Url, DateTimeOffset? PublishedAt)
{
    public bool IsNewer => Latest is not null && Latest.CompareTo(Current) > 0;
}

/// <summary>
/// Vérifie, uniquement quand l'utilisateur le demande, s'il existe une version plus récente sur la page Releases de GitHub.
/// Une seule requête en lecture (liste publique des versions), sans aucune donnée personnelle ; rien n'est téléchargé ni installé.
/// </summary>
public static class UpdateChecker
{
    public const string ReleasesApi = "https://api.github.com/repos/grmic/PhotoDeepView/releases?per_page=30";
    public const string ReleasesPage = "https://github.com/grmic/PhotoDeepView/releases";

    public static async Task<UpdateInfo> CheckAsync(HttpClient http, AppVersion current, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
        // Nom générique du logiciel (GitHub exige un User-Agent) : aucune information sur l'utilisateur.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("PhotoDeepView", current.ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Pick(json.RootElement, current);
    }

    /// <summary>
    /// Choisit la version la plus récente parmi les versions publiées. Les préversions ne sont proposées
    /// qu'à qui utilise déjà une préversion.
    /// </summary>
    public static UpdateInfo Pick(JsonElement releases, AppVersion current)
    {
        AppVersion? best = null;
        string? url = null;
        DateTimeOffset? published = null;
        if (releases.ValueKind != JsonValueKind.Array) return new UpdateInfo(current, null, null, null);
        foreach (var release in releases.EnumerateArray())
        {
            if (Bool(release, "draft")) continue;
            var version = AppVersion.TryParse(Text(release, "tag_name"));
            if (version is null) continue;
            if ((version.IsPreRelease || Bool(release, "prerelease")) && !current.IsPreRelease) continue;
            if (best is not null && version.CompareTo(best) <= 0) continue;
            best = version;
            url = Text(release, "html_url");
            published = DateTimeOffset.TryParse(Text(release, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;
        }
        // Seules les pages de ce dépôt sont ouvertes, quoi que contienne la réponse.
        if (url is null || !url.StartsWith(ReleasesPage + "/", StringComparison.Ordinal)) url = ReleasesPage;
        return new UpdateInfo(current, best, url, published);
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}
