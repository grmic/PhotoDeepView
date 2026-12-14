using System.Net;
using System.Text;
using ImageMagick;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

public class SettingsAndThumbnailTests
{
    [Fact]
    public void Settings_round_trip_through_json()
    {
        using var tmp = new TempFolder();
        var store = new SettingsStore(Path.Combine(tmp.Path, "sub", "settings.json"));
        var settings = new AppSettings
        {
            Vision = new VisionSettings
            {
                Provider = VisionProvider.OpenAiCompatible,
                Endpoint = new Uri("http://192.168.1.20:1234"),
                Model = "gemma-3-12b",
                Language = "en",
            },
            ShowThumbnails = false,
            ThumbnailSize = 96,
            PhotoFolder = "/Users/zem/Pictures",
            LightroomPathMappings = new() { [@"D:\Photos"] = "/Volumes/Photos" },
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(settings.Vision, loaded.Vision);
        Assert.False(loaded.ShowThumbnails);
        Assert.Equal(96, loaded.ThumbnailSize);
        Assert.Equal("/Volumes/Photos", loaded.LightroomPathMappings[@"D:\Photos"]);
        Assert.Contains("\"OpenAiCompatible\"", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void Missing_or_corrupt_settings_give_defaults_that_follow_the_system_language()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "settings.json");

        Assert.Equal(string.Empty, new SettingsStore(path).Load().UiLanguage); // langue du système
        File.WriteAllText(path, "{ pas du json");
        var loaded = new SettingsStore(path).Load();
        Assert.Equal("fr", loaded.Vision.Language);
        Assert.True(loaded.ShowThumbnails);
    }

    [Fact]
    public async Task Thumbnail_is_created_once_then_read_from_cache()
    {
        using var tmp = new TempFolder();
        using var source = new MagickImage(MagickColors.Coral, 3000, 2000) { Format = MagickFormat.Jpeg };
        var path = tmp.File("a.jpg", source.ToByteArray());
        var photo = new PhotoRecord { Path = path, Sha256 = new string('a', 64) };
        var cache = new ThumbnailCache(Path.Combine(tmp.Path, "thumbs"), size: 128);
        var ct = TestContext.Current.CancellationToken;

        var first = await cache.GetOrCreateAsync(photo, ct);
        File.Delete(path); // la vignette doit maintenant venir du cache
        var second = await cache.GetOrCreateAsync(photo, ct);

        Assert.Equal(first, second);
        using var thumb = new MagickImage(first);
        Assert.Equal((128u, 85u), (thumb.Width, thumb.Height));
    }

    private sealed class JsonHandler(string json) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Uri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }

    [Fact]
    public async Task Probe_lists_ollama_models()
    {
        var handler = new JsonHandler("""{"models":[{"name":"qwen2.5vl:7b"},{"name":"gemma3:12b"}]}""");
        var models = await VisionServerProbe.ListModelsAsync(new HttpClient(handler), new VisionSettings(),
            TestContext.Current.CancellationToken);

        Assert.Equal(["gemma3:12b", "qwen2.5vl:7b"], models);
        Assert.Equal("http://localhost:11434/api/tags", handler.Uri!.ToString());
    }

    [Fact]
    public async Task Probe_lists_openai_compatible_models()
    {
        var handler = new JsonHandler("""{"object":"list","data":[{"id":"qwen2.5-vl-7b-instruct"}]}""");
        var settings = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234") };

        var models = await VisionServerProbe.ListModelsAsync(new HttpClient(handler), settings, TestContext.Current.CancellationToken);

        Assert.Equal(["qwen2.5-vl-7b-instruct"], models);
        Assert.Equal("http://localhost:1234/v1/models", handler.Uri!.ToString());
    }
}
