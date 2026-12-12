using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

public class VisionClientTests
{
    private sealed class FakeHandler(string responseJson) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public JsonNode? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            };
        }
    }

    private static readonly PreparedImage Image = new([0xFF, 0xD8, 0xFF], "image/jpeg");

    [Fact]
    public async Task Ollama_sends_base64_image_and_reads_message_content()
    {
        var handler = new FakeHandler("""{"message":{"role":"assistant","content":"  Un phare breton.  "}}""");
        var settings = new VisionSettings { Endpoint = new Uri("http://192.168.1.20:11434/"), Model = "gemma3:12b" };
        var client = new OllamaVisionClient(new HttpClient(handler), settings);

        var text = await client.DescribeAsync(Image, "Décris", TestContext.Current.CancellationToken);

        Assert.Equal("Un phare breton.", text);
        Assert.Equal("http://192.168.1.20:11434/api/chat", handler.Request!.RequestUri!.ToString());
        Assert.Equal("gemma3:12b", (string?)handler.Body!["model"]);
        Assert.False((bool)handler.Body["stream"]!);
        Assert.Equal("/9j/", (string?)handler.Body["messages"]![0]!["images"]![0]);
    }

    [Fact]
    public async Task OpenAi_compatible_sends_data_url_and_bearer_key()
    {
        var handler = new FakeHandler("""{"choices":[{"message":{"role":"assistant","content":"Une forêt."}}]}""");
        var settings = new VisionSettings
        {
            Provider = VisionProvider.OpenAiCompatible,
            Endpoint = new Uri("http://localhost:1234"),
            Model = "qwen2.5-vl-7b-instruct",
            ApiKey = "secret",
        };
        var client = VisionClientFactory.Create(new HttpClient(handler), settings);

        var text = await client.DescribeAsync(Image, "Décris", TestContext.Current.CancellationToken);

        Assert.Equal("Une forêt.", text);
        Assert.Equal("http://localhost:1234/v1/chat/completions", handler.Request!.RequestUri!.ToString());
        Assert.Equal("Bearer secret", handler.Request.Headers.Authorization!.ToString());
        var content = handler.Body!["messages"]![0]!["content"]!;
        Assert.Equal("Décris", (string?)content[0]!["text"]);
        Assert.Equal("data:image/jpeg;base64,/9j/", (string?)content[1]!["image_url"]!["url"]);
    }

    [Fact]
    public void Prompt_is_french_by_default_and_follows_other_languages()
    {
        Assert.Contains("en français", PromptBuilder.Build(new VisionSettings().Language));
        Assert.Contains("in German", PromptBuilder.Build("de"));
    }
}
