using System.Text.Json.Nodes;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Publishing;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>
/// Le vrai moteur (LLamaSharp et ses bibliothèques natives) avec deux minuscules modèles aux poids aléatoires : ils n'écrivent que
/// du charabia, mais tout le chemin est parcouru (chargement, image, consigne, grammaire, réponse, déchargement).
/// </summary>
public class EmbeddedEngineTests
{
    private static readonly string Assets = Path.Combine(AppContext.BaseDirectory, "Assets");

    private static EmbeddedModelFile FileOf(string name) =>
        new(name, new Uri("https://example.org/" + name), new FileInfo(Path.Combine(Assets, "tiny-model", name)).Length, new string('0', 64));

    private static readonly EmbeddedModel Tiny = new("tiny-model", "Tiny", EmbeddedModelKind.Vision, FileOf("tiny-text.gguf"), FileOf("tiny-vision.gguf"),
        Layers: 1, WorkingMemory: 1 << 20, "MIT", new Uri("https://example.org"));

    private static EmbeddedEngine NewEngine(TempFolder temp, long available = 0) =>
        new(new EmbeddedModelManager(Assets), new CrashGuard(Path.Combine(temp.Path, "garde.txt")), () => (16L << 30, available));

    private static PreparedImage Photo() => new(File.ReadAllBytes(Path.Combine(Assets, "astronaut.jpg")), "image/jpeg");

    [Fact]
    public async Task Answers_about_an_image_then_about_text_only_with_the_same_loaded_model()
    {
        using var temp = new TempFolder();
        using var engine = NewEngine(temp);
        var token = TestContext.Current.CancellationToken;

        var first = await engine.ChatAsync(Tiny, Photo(), [ChatTurn.User("Décris cette photo.")], new ChatOptions(MaxTokens: 20), token);
        Assert.NotEmpty(first);
        Assert.InRange(engine.LastRun!.Tokens, 1, 20);
        Assert.True(engine.LastRun.Load > TimeSpan.Zero);

        await engine.ChatAsync(Tiny, null, [ChatTurn.System("Règle"), ChatTurn.User("Bonjour")], new ChatOptions(MaxTokens: 5), token);
        Assert.Equal(TimeSpan.Zero, engine.LastRun!.Load); // déjà en mémoire
        Assert.False(File.Exists(Path.Combine(temp.Path, "garde.txt")));
    }

    [Fact]
    public async Task The_answer_follows_the_requested_json_schema()
    {
        using var temp = new TempFolder();
        using var engine = NewEngine(temp);
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["notes"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["maxItems"] = 3 },
                ["ok"] = new JsonObject { ["type"] = "boolean" },
            },
        };
        for (var i = 0; i < 5; i++)
        {
            var answer = await engine.ChatAsync(Tiny, null, [ChatTurn.User("Note")], new ChatOptions(MaxTokens: 200, JsonSchema: schema),
                TestContext.Current.CancellationToken);
            var json = JsonNode.Parse(answer)!.AsObject();
            Assert.InRange(json["notes"]!.AsArray().Count, 0, 3);
            Assert.True(json["ok"]!.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False);
        }
    }

    /// <summary>Les schémas réels de l'application doivent être acceptés par le moteur (une grammaire refusée est une erreur native).</summary>
    [Fact]
    public async Task The_schemas_of_the_application_are_accepted_by_the_engine()
    {
        using var temp = new TempFolder();
        using var engine = NewEngine(temp);
        foreach (var schema in new[] { ContentAnalyzer.Options.JsonSchema!, PublishingTextWriter.Schema, Series.ExhibitionOrder.Schema })
        {
            var answer = await engine.ChatAsync(Tiny, null, [ChatTurn.User("Note")], new ChatOptions(MaxTokens: 30, JsonSchema: schema),
                TestContext.Current.CancellationToken);
            Assert.StartsWith("{", answer.TrimStart());
        }
    }

    [Fact]
    public async Task A_long_text_grows_the_context_and_an_endless_one_is_refused_without_breaking_the_engine()
    {
        using var temp = new TempFolder();
        using var engine = NewEngine(temp);
        var token = TestContext.Current.CancellationToken;
        var options = new ChatOptions(MaxTokens: 5);
        await engine.ChatAsync(Tiny, null, [ChatTurn.User(new string('a', 9000))], options, token);
        await Assert.ThrowsAsync<ArgumentException>(() => engine.ChatAsync(Tiny, null, [ChatTurn.User(new string('a', 20000))], options, token));
        // Chat : les échanges anciens sont laissés de côté, la dernière question passe.
        List<ChatTurn> chat = [ChatTurn.User("photo"), ChatTurn.Assistant(new string('b', 12000)), ChatTurn.User(new string('c', 5000)),
            ChatTurn.Assistant("d"), ChatTurn.User("dernière question")];
        await engine.ChatAsync(Tiny, null, chat, options, token);
    }

    [Fact]
    public async Task Stops_when_asked()
    {
        using var temp = new TempFolder();
        using var engine = NewEngine(temp);
        using var stop = new CancellationTokenSource();
        await engine.ChatAsync(Tiny, null, [ChatTurn.User("a")], new ChatOptions(MaxTokens: 1), TestContext.Current.CancellationToken);
        stop.CancelAfter(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (true) await engine.ChatAsync(Tiny, null, [ChatTurn.User("a")], new ChatOptions(MaxTokens: 5000), stop.Token);
        });
    }

    [Fact]
    public async Task Refuses_to_load_without_enough_free_memory()
    {
        using var temp = new TempFolder();
        using var engine = NewEngine(temp, available: 1000);
        var ex = await Assert.ThrowsAsync<EmbeddedEngineException>(() =>
            engine.ChatAsync(Tiny, null, [ChatTurn.User("a")], null, TestContext.Current.CancellationToken));
        Assert.Contains("mémoire", ex.Message);
    }

    [Fact]
    public async Task A_damaged_model_file_gives_a_clear_error_and_no_crash()
    {
        using var temp = new TempFolder();
        var folder = Directory.CreateDirectory(Path.Combine(temp.Path, Tiny.Id)).FullName;
        foreach (var file in Tiny.Files) File.WriteAllBytes(Path.Combine(folder, file.Name), new byte[file.Size]);
        using var engine = new EmbeddedEngine(new EmbeddedModelManager(temp.Path), new CrashGuard(Path.Combine(temp.Path, "garde.txt")), () => (16L << 30, 0));
        await Assert.ThrowsAsync<EmbeddedEngineException>(() =>
            engine.ChatAsync(Tiny, null, [ChatTurn.User("a")], null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Does_not_reload_by_itself_a_model_whose_loading_closed_the_application()
    {
        using var temp = new TempFolder();
        File.WriteAllText(Path.Combine(temp.Path, "garde.txt"), Tiny.Id); // laissé par un plantage
        using var engine = NewEngine(temp);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<EmbeddedEngineException>(() => engine.ChatAsync(Tiny, null, [ChatTurn.User("a")], null, token));
        engine.AllowRetry();
        await engine.ChatAsync(Tiny, null, [ChatTurn.User("a")], new ChatOptions(MaxTokens: 1), token);
    }

    [Fact]
    public void The_native_engine_loads_and_describes_this_computer()
    {
        var machine = NativeRuntime.DescribeMachine();
        Assert.InRange(machine.TotalMemory, 1L << 30, 1L << 42);
        Assert.InRange(machine.AvailableMemory, 1, machine.TotalMemory);
        NativeRuntime.EnsureReady(); // ne lève pas
    }
}
