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

    /// <summary>Refuse d'abord le schéma JSON (400), comme un serveur qui ne sait pas l'imposer, puis répond.</summary>
    private sealed class SchemaRefusingHandler : HttpMessageHandler
    {
        public List<JsonNode> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
            Bodies.Add(body);
            return body["response_format"] is not null
                ? new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = new StringContent("{\"error\":\"response_format\"}") }
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"choices":[{"message":{"content":"{}"}}]}""", Encoding.UTF8, "application/json"),
                };
        }
    }

    private static readonly ChatOptions ShortJson = new(MaxTokens: 700, Temperature: 0.1, RepeatPenalty: 1.15,
        JsonSchema: new JsonObject { ["type"] = "object" }, SchemaName: "inventaire");

    [Fact]
    public async Task OpenAi_compatible_sends_length_limit_and_schema_and_falls_back_without_schema()
    {
        var handler = new SchemaRefusingHandler();
        var settings = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234") };
        var client = VisionClientFactory.Create(new HttpClient(handler), settings);

        Assert.Equal("{}", await client.DescribeAsync(Image, "Inventaire", ShortJson, TestContext.Current.CancellationToken));

        Assert.Equal(2, handler.Bodies.Count);
        var first = handler.Bodies[0];
        Assert.Equal(700, (int)first["max_tokens"]!);
        Assert.Equal(0.1, (double)first["temperature"]!);
        Assert.Equal(1.15, (double)first["repeat_penalty"]!);
        Assert.Equal("json_schema", (string?)first["response_format"]!["type"]);
        Assert.Equal("inventaire", (string?)first["response_format"]!["json_schema"]!["name"]);
        Assert.Null(handler.Bodies[1]["response_format"]);
        Assert.Equal(700, (int)handler.Bodies[1]["max_tokens"]!);
    }

    [Fact]
    public async Task Ollama_sends_options_and_format_schema()
    {
        var handler = new FakeHandler("""{"message":{"role":"assistant","content":"{}"}}""");
        var client = new OllamaVisionClient(new HttpClient(handler), new VisionSettings());

        await client.DescribeAsync(Image, "Inventaire", ShortJson, TestContext.Current.CancellationToken);

        Assert.Equal(700, (int)handler.Body!["options"]!["num_predict"]!);
        Assert.Equal(1.15, (double)handler.Body["options"]!["repeat_penalty"]!);
        Assert.Equal("object", (string?)handler.Body["format"]!["type"]);

        await client.DescribeAsync(Image, "Décris", TestContext.Current.CancellationToken);
        Assert.Null(handler.Body!["options"]);
        Assert.Null(handler.Body["format"]);
    }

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
    public async Task Ollama_attaches_the_image_only_to_the_first_user_message()
    {
        var handler = new FakeHandler("""{"message":{"role":"assistant","content":"Composition en diagonale."}}""");
        var client = new OllamaVisionClient(new HttpClient(handler), new VisionSettings());

        await client.ChatAsync(Image,
            [ChatTurn.User("Décris"), ChatTurn.Assistant("Un phare."), ChatTurn.User("Critique la composition")],
            TestContext.Current.CancellationToken);

        var messages = handler.Body!["messages"]!.AsArray();
        Assert.Equal(3, messages.Count);
        Assert.NotNull(messages[0]!["images"]);
        Assert.Null(messages[1]!["images"]);
        Assert.Null(messages[2]!["images"]);
        Assert.Equal("assistant", (string?)messages[1]!["role"]);
    }

    [Fact]
    public async Task Chat_session_keeps_history_and_exposes_last_exchange()
    {
        var handler = new FakeHandler("""{"choices":[{"message":{"content":"Belle lumière rasante."}}]}""");
        var settings = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234") };
        var preparer = new StubPreparer();
        var session = new PhotoChatSession(VisionClientFactory.Create(new HttpClient(handler), settings), preparer,
            new Models.PhotoRecord { Id = 1, Path = "/p/IMG3456.jpg", Sha256 = "x" });

        await session.SendAsync("Décris", TestContext.Current.CancellationToken);
        await session.SendAsync("Donne une critique artistique", TestContext.Current.CancellationToken);

        Assert.Equal(4, session.Turns.Count);
        Assert.Equal(1, preparer.Calls); // l'image n'est préparée qu'une fois
        Assert.Equal(("Donne une critique artistique", "Belle lumière rasante."), session.LastExchange);
        var messages = handler.Body!["messages"]!.AsArray();
        Assert.Equal(4, messages.Count);
        Assert.Equal("system", (string?)messages[0]!["role"]);
        Assert.Contains(PhotoChatSession.OffTopicMarker, (string?)messages[0]!["content"]);
        Assert.NotNull(messages[1]!["content"]![1]!["image_url"]); // l'image va au premier message de l'utilisateur
        Assert.Equal("Donne une critique artistique", (string?)messages[3]!["content"]);
    }

    [Fact]
    public async Task Off_topic_questions_are_flagged_and_left_out_of_the_conversation()
    {
        var handler = new FakeHandler("""{"choices":[{"message":{"content":"[HORS_SUJET] Je ne réponds qu'aux questions sur la photo."}}]}""");
        var settings = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234") };
        var session = new PhotoChatSession(VisionClientFactory.Create(new HttpClient(handler), settings), new StubPreparer(),
            new Models.PhotoRecord { Id = 1, Path = "/p/IMG3456.jpg", Sha256 = "x" });

        var answer = await session.SendAsync("Quelle est la capitale de la Suisse ?", TestContext.Current.CancellationToken);

        Assert.True(answer.OffTopic);
        Assert.Equal("Je ne réponds qu'aux questions sur la photo.", answer.Text);
        Assert.Empty(session.Turns);
        Assert.Null(session.LastExchange);
    }

    [Theory]
    [InlineData("[HORS_SUJET] Question sans rapport avec la photo.", true, "Question sans rapport avec la photo.")]
    [InlineData("**[HORS_SUJET]** Question sans rapport.", true, "Question sans rapport.")]
    [InlineData("<think>La question porte sur la géographie.</think>\n[hors sujet] : Désolé.", true, "Désolé.")]
    [InlineData("[HORS_SUJET]", true, ChatAnswer.DefaultOffTopicText)]
    [InlineData("Cette photo a probablement été prise en Suisse, près du lac Léman.", false, "Cette photo a probablement été prise en Suisse, près du lac Léman.")]
    [InlineData("Le sujet est hors champ à gauche.", false, "Le sujet est hors champ à gauche.")]
    public void Off_topic_marker_is_recognized_only_at_the_start(string raw, bool offTopic, string text)
    {
        var answer = ChatAnswer.Parse(raw);
        Assert.Equal(offTopic, answer.OffTopic);
        Assert.Equal(text, answer.Text);
    }

    [Fact]
    public async Task Custom_chat_prompt_keeps_the_off_topic_rule()
    {
        var handler = new FakeHandler("""{"choices":[{"message":{"content":"Belle photo."}}]}""");
        var settings = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234") };
        var session = new PhotoChatSession(VisionClientFactory.Create(new HttpClient(handler), settings), new StubPreparer(),
            new Models.PhotoRecord { Id = 1, Path = "/p/IMG3456.jpg", Sha256 = "x" }, "Tu es un critique photo exigeant.");

        await session.SendAsync("Ton avis ?", TestContext.Current.CancellationToken);

        var system = (string?)handler.Body!["messages"]![0]!["content"];
        Assert.StartsWith("Tu es un critique photo exigeant.", system);
        Assert.Contains(PhotoChatSession.OffTopicMarker, system);
        Assert.DoesNotContain("assistant photo de PhotoDeepView", system);
        Assert.Equal(PhotoChatSession.SystemPrompt, PhotoChatSession.BuildSystemPrompt("  "));
    }

    [Fact]
    public void Custom_description_prompt_gets_framing_and_keywords_only_when_missing()
    {
        Assert.Equal(PromptBuilder.Default("fr"), PromptBuilder.Build("fr", null));
        Assert.Equal(PromptBuilder.Default("en"), PromptBuilder.Build("en", " "));

        var bare = PromptBuilder.Build("fr", "Décris la photo en une phrase.");
        Assert.StartsWith("Décris la photo en une phrase.", bare);
        Assert.Contains("cadrage", bare);
        Assert.Contains("« Mots-clés : »", bare);

        Assert.Contains("« Sujet principal : »", bare);
        Assert.True(bare.IndexOf("Sujet principal", StringComparison.Ordinal) < bare.IndexOf("Mots-clés", StringComparison.Ordinal));

        const string complete = "Décris la photo, son cadrage, son sujet principal, et termine par « Mots-clés : » puis 5 mots.";
        // 2.10 : la ligne « NATURE: » est toujours demandée, sauf si la consigne la demande déjà.
        Assert.Equal(complete + "\n" + PromptBuilder.NatureInstruction(french: true), PromptBuilder.Build("fr", complete));
        Assert.Equal(complete + " NATURE: x", PromptBuilder.Build("fr", complete + " NATURE: x"));
        Assert.Contains("NATURE:", PromptBuilder.Default("fr"));

        var english = PromptBuilder.Build("en", "Describe the photo briefly.");
        Assert.Contains("framing", english);
        Assert.Contains("Keywords:", english);
        Assert.Contains("Main subject:", english);
        Assert.Contains("Sujet principal", PromptBuilder.Default("fr"));
        Assert.Contains("Main subject", PromptBuilder.Default("de"));
    }

    [Fact]
    public void System_prompt_keeps_legitimate_photo_questions()
    {
        // Le pays ou le lieu d'une photo, ou la photographie en général, sont des questions légitimes.
        Assert.Contains("le pays", PhotoChatSession.SystemPrompt);
        Assert.Contains("la photographie en général", PhotoChatSession.SystemPrompt);
        Assert.Contains("En cas de doute, réponds normalement", PhotoChatSession.SystemPrompt);
    }

    [Fact]
    public void FindFileNames_extracts_image_names_from_a_message()
    {
        var names = PhotoChatSession.FindFileNames("J'aimerais une critique artistique de l'image IMG3456.Jpg et de « vacances_2024.CR3 ».");
        Assert.Equal(["IMG3456.Jpg", "vacances_2024.CR3"], names);
    }

    private sealed class StubPreparer : IImagePreparer
    {
        public int Calls { get; private set; }
        public bool CanPrepare(string path) => true;
        public Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Image);
        }
    }

    [Fact]
    public void Prompt_is_french_by_default_and_follows_other_languages()
    {
        Assert.Contains("en français", PromptBuilder.Build(new VisionSettings().Language));
        Assert.Contains("in German", PromptBuilder.Build("de"));
    }
}
