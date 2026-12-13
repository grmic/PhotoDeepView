using System.Net;
using System.Text;
using System.Text.Json;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Updates;

namespace PhotoDeepView.Core.Tests;

public sealed class StatisticsAndUpdateTests
{
    private static PhotoRecord Photo(string path, int? year, string? camera, ColorMode mode, string? description = null, string? model = null) => new()
    {
        Path = path,
        Sha256 = path,
        SizeBytes = 1000,
        ModifiedUtc = DateTimeOffset.UnixEpoch,
        TakenAt = year is null ? null : new DateTimeOffset(year.Value, 6, 1, 12, 0, 0, TimeSpan.Zero),
        CameraModel = camera,
        ColorMode = mode,
        Description = description,
        DescriptionModel = model,
        Latitude = year == 2024 ? 46.5 : null,
        Longitude = year == 2024 ? 6.6 : null,
        Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
    };

    [Fact]
    public void Statistics_count_photos_by_year_camera_folder_format_and_rendering()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Path.GetFullPath(Path.Combine(tmp.Path, "Ete", "a.jpg"));
        var b = Path.GetFullPath(Path.Combine(tmp.Path, "Ete", "b.JPG"));
        var c = Path.GetFullPath(Path.Combine(tmp.Path, "Hiver", "c.raf"));
        var id = db.UpsertPhoto(Photo(a, 2024, "X-T5", ColorMode.Color, "Plage", "qwen"));
        db.UpsertPhoto(Photo(b, 2024, "X-T5", ColorMode.BlackAndWhite, "Dune", "qwen"));
        db.UpsertPhoto(Photo(c, null, null, ColorMode.Unknown));
        db.AddAnnotation(id, "Critique", "?", "Belle lumière", "qwen");

        using var _ = L.Use("fr");
        var s = db.GetStatistics();

        Assert.Equal(3, s.Photos);
        Assert.Equal(3000, s.TotalBytes);
        Assert.Equal(2, s.Described);
        Assert.Equal(2, s.WithGps);
        Assert.Equal(1, s.ChatAnswers);
        Assert.Equal([new StatisticsRow("2024", 2), new StatisticsRow("Date inconnue", 1)], s.ByYear);
        Assert.Equal(new StatisticsRow("X-T5", 2), s.ByCamera[0]);
        Assert.Contains(new StatisticsRow("(inconnu)", 1), s.ByCamera);
        Assert.Equal(2, s.ByFolder.Single(r => r.Label.EndsWith("Ete", StringComparison.Ordinal)).Count);
        Assert.Equal([new StatisticsRow("JPG", 2), new StatisticsRow("RAF", 1)], s.ByFormat);
        Assert.Contains(new StatisticsRow("Noir et blanc", 1), s.ByRendering);
        Assert.Contains(new StatisticsRow("Non déterminé", 1), s.ByRendering);
        Assert.Equal([new StatisticsRow("qwen", 2)], s.ByModel);
        Assert.Equal(2024, s.Oldest?.Year);
    }

    [Fact]
    public void Statistics_of_an_empty_database_are_zero()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var s = db.GetStatistics();
        Assert.Equal(0, s.Photos);
        Assert.Empty(s.ByYear);
        Assert.Null(s.Oldest);
    }

    [Theory]
    [InlineData("1.2.0", "1.3.0", -1)]
    [InlineData("v1.10.0", "1.9.9", 1)]
    [InlineData("1.3.0-beta.1", "1.3.0", -1)]
    [InlineData("1.3.0-beta.2", "1.3.0-beta.10", -1)]
    [InlineData("1.3.0-beta.10", "1.3.0-rc.1", -1)]
    [InlineData("1.2.0+abc", "1.2.0", 0)]
    public void Versions_compare_like_semver(string a, string b, int expected) =>
        Assert.Equal(expected, Math.Sign(AppVersion.TryParse(a)!.CompareTo(AppVersion.TryParse(b))));

    private const string Releases = """
        [
          {"tag_name":"v1.4.0-beta.1","prerelease":true,"draft":false,"html_url":"https://github.com/grmic/PhotoDeepView/releases/tag/v1.4.0-beta.1","published_at":"2027-01-10T10:00:00Z"},
          {"tag_name":"v1.3.0","prerelease":false,"draft":false,"html_url":"https://github.com/grmic/PhotoDeepView/releases/tag/v1.3.0","published_at":"2027-01-01T10:00:00Z"},
          {"tag_name":"v9.0.0","prerelease":false,"draft":true,"html_url":"https://github.com/grmic/PhotoDeepView/releases/tag/v9.0.0"},
          {"tag_name":"v1.2.0","prerelease":false,"draft":false,"html_url":"https://example.com/evil"}
        ]
        """;

    [Fact]
    public void Update_check_offers_the_newest_final_version_and_skips_drafts()
    {
        using var json = JsonDocument.Parse(Releases);
        var info = UpdateChecker.Pick(json.RootElement, AppVersion.TryParse("1.2.0")!);
        Assert.True(info.IsNewer);
        Assert.Equal("1.3.0", info.Latest!.ToString());
        Assert.Equal("https://github.com/grmic/PhotoDeepView/releases/tag/v1.3.0", info.Url);

        var beta = UpdateChecker.Pick(json.RootElement, AppVersion.TryParse("1.3.0-beta.1")!);
        Assert.Equal("1.4.0-beta.1", beta.Latest!.ToString());

        var upToDate = UpdateChecker.Pick(json.RootElement, AppVersion.TryParse("1.3.0")!);
        Assert.False(upToDate.IsNewer);
    }

    [Fact]
    public void Update_check_only_opens_pages_of_this_repository()
    {
        using var json = JsonDocument.Parse("""[{"tag_name":"v2.0.0","html_url":"https://example.com/evil"}]""");
        var info = UpdateChecker.Pick(json.RootElement, AppVersion.TryParse("1.2.0")!);
        Assert.Equal(UpdateChecker.ReleasesPage, info.Url);
    }

    [Fact]
    public async Task Update_check_sends_one_anonymous_get_to_github()
    {
        var handler = new RecordingHandler(Releases);
        using var http = new HttpClient(handler);
        var info = await UpdateChecker.CheckAsync(http, AppVersion.TryParse("1.2.0")!, TestContext.Current.CancellationToken);
        Assert.True(info.IsNewer);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("api.github.com", request.RequestUri!.Host);
        Assert.Equal("PhotoDeepView/1.2.0", request.Headers.UserAgent.ToString());
        Assert.Null(request.Headers.Authorization);
    }

    private sealed class RecordingHandler(string body) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
