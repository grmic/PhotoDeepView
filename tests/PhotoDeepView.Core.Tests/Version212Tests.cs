using PhotoDeepView.Core.Content;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.12 : modèle d'IA intégré : catalogue, conseil selon l'ordinateur, téléchargement, réglages, clients.</summary>
public class Version212Tests
{
    private const long GiB = 1L << 30;

    private static MachineInfo Mac(int gb) => new(gb * GiB, gb * GiB / 2, 12, new GpuInfo("Apple M5 Pro", gb * GiB * 3 / 4, gb * GiB / 2, true), true);
    private static MachineInfo Pc(int gb, int? vram = null, bool integrated = false) =>
        new(gb * GiB, gb * GiB / 2, 16, vram is { } v ? new GpuInfo("Carte", v * GiB, v * GiB, integrated) : null, false);

    // --- Catalogue ---

    [Fact]
    public void Every_model_has_complete_and_safe_download_information()
    {
        Assert.Equal(3, EmbeddedModelCatalog.All.Count(m => m.Kind == EmbeddedModelKind.Vision));
        Assert.Single(EmbeddedModelCatalog.All, m => m.Kind == EmbeddedModelKind.Embedding);
        Assert.Equal(EmbeddedModelCatalog.All.Count, EmbeddedModelCatalog.All.Select(m => m.Id).Distinct().Count());
        foreach (var model in EmbeddedModelCatalog.All)
        {
            Assert.Equal(model.Kind == EmbeddedModelKind.Vision, model.Projector is not null);
            foreach (var file in model.Files)
            {
                Assert.Equal("https", file.Url.Scheme);
                Assert.Equal("huggingface.co", file.Url.Host);
                Assert.Matches("/resolve/[0-9a-f]{40}/", file.Url.AbsolutePath); // version figée, pas « main »
                Assert.Matches("^[0-9a-f]{64}$", file.Sha256);
                Assert.Equal(Path.GetFileName(file.Name), file.Name);
                Assert.True(file.Size > 100_000_000);
            }
        }
    }

    // --- Conseil ---

    [Theory]
    [InlineData(8, EmbeddedModelCatalog.LightId)]
    [InlineData(16, EmbeddedModelCatalog.MediumId)]
    [InlineData(24, EmbeddedModelCatalog.LargeId)]
    [InlineData(64, EmbeddedModelCatalog.LargeId)]
    public void On_a_mac_the_advice_follows_the_memory(int memory, string expected) =>
        Assert.Equal(expected, EmbeddedModelAdvisor.Recommend(Mac(memory)).Model?.Id);

    [Theory]
    [InlineData(4, EmbeddedModelCatalog.LightId)]
    [InlineData(8, EmbeddedModelCatalog.MediumId)]
    [InlineData(12, EmbeddedModelCatalog.LargeId)]
    public void With_a_graphics_card_the_advice_follows_its_own_memory(int vram, string expected) =>
        Assert.Equal(expected, EmbeddedModelAdvisor.Recommend(Pc(32, vram)).Model?.Id);

    [Fact]
    public void Without_a_fast_graphics_card_the_lightest_model_is_advised_even_with_a_lot_of_memory()
    {
        Assert.Equal(EmbeddedModelCatalog.LightId, EmbeddedModelAdvisor.Recommend(Pc(64)).Model?.Id);
        Assert.Equal(EmbeddedModelCatalog.LightId, EmbeddedModelAdvisor.Recommend(Pc(32, 16, integrated: true)).Model?.Id);
    }

    [Fact]
    public void A_computer_with_too_little_memory_gets_no_advice_but_an_explanation()
    {
        var advice = EmbeddedModelAdvisor.Recommend(Pc(2));
        Assert.Null(advice.Model);
        Assert.NotEmpty(advice.Reason);
    }

    [Fact]
    public void Memory_check_and_gpu_share()
    {
        var model = EmbeddedModelCatalog.Find(EmbeddedModelCatalog.LargeId)!;
        Assert.Equal(0, EmbeddedEngine.GpuLayers(model, null));
        Assert.True(EmbeddedEngine.GpuLayers(model, new GpuInfo("g", 24 * GiB, 24 * GiB, false)) > model.Layers);
        Assert.InRange(EmbeddedEngine.GpuLayers(model, new GpuInfo("g", 6 * GiB, 6 * GiB, false)), model.Layers / 4, model.Layers - 1);
        Assert.Equal(0, EmbeddedEngine.GpuLayers(model, new GpuInfo("g", 2 * GiB, 2 * GiB, false)));

        Assert.Throws<EmbeddedEngineException>(() => EmbeddedEngine.CheckMemory(model, null, 0, 4 * GiB));
        EmbeddedEngine.CheckMemory(model, null, 0, 32 * GiB);
        EmbeddedEngine.CheckMemory(model, new GpuInfo("g", 24 * GiB, 24 * GiB, false), 999, 4 * GiB); // tout est sur la carte
    }

    [Fact]
    public void Reads_the_free_memory_of_macos_and_linux()
    {
        const string vmStat = """
            Mach Virtual Memory Statistics: (page size of 16384 bytes)
            Pages free:                               10000.
            Pages active:                            500000.
            Pages inactive:                           20000.
            Pages speculative:                         3000.
            Pages wired down:                        100000.
            Pages purgeable:                           1000.
            "Translation faults":                 123456789.
            """;
        Assert.Equal(34000L * 16384, SystemMemory.ParseVmStat(vmStat));
        Assert.Equal((16000L * 1024, 9000L * 1024), SystemMemory.ParseMemInfo(["MemTotal:       16000 kB", "MemFree: 100 kB", "MemAvailable:    9000 kB"]));
    }

    // --- Téléchargement ---

    private static readonly byte[] Content = RandomNumberGenerator.GetBytes(300_000);
    private static readonly byte[] Projector = RandomNumberGenerator.GetBytes(50_000);

    private static EmbeddedModel Model(byte[]? expected = null) => new("essai", "Essai", EmbeddedModelKind.Vision,
        new("modele.gguf", new Uri("https://example.org/modele.gguf"), Content.Length, Convert.ToHexString(SHA256.HashData(expected ?? Content))),
        new("vision.gguf", new Uri("https://example.org/vision.gguf"), Projector.Length, Convert.ToHexString(SHA256.HashData(Projector))),
        4, 1000, "MIT", new Uri("https://example.org"));

    /// <summary>Site de téléchargement : sait reprendre (Range), et peut couper la connexion après un certain nombre d'octets.</summary>
    private sealed class Site : HttpMessageHandler
    {
        public Queue<int> CutAfter { get; } = new();
        public bool IgnoresRange { get; init; }
        public HttpStatusCode? Refuses { get; init; }
        public List<(string File, long? From)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var from = request.Headers.Range?.Ranges.Single().From;
            Requests.Add((Path.GetFileName(request.RequestUri!.AbsolutePath), from));
            if (Refuses is { } status) return Task.FromResult(new HttpResponseMessage(status));
            var data = request.RequestUri.AbsolutePath.EndsWith("vision.gguf", StringComparison.Ordinal) ? Projector : Content;
            var start = IgnoresRange ? 0 : (int)(from ?? 0);
            Stream body = new MemoryStream(data, start, data.Length - start);
            if (CutAfter.TryDequeue(out var cut)) body = new CutStream(body, cut);
            var response = new HttpResponseMessage(start > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK) { Content = new StreamContent(body) };
            if (start > 0) response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, data.Length - 1, data.Length);
            return Task.FromResult(response);
        }
    }

    private sealed class CutStream(Stream inner, int left) : Stream
    {
        private int _left = left;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_left <= 0) throw new IOException("connexion coupée");
            var n = inner.Read(buffer, offset, Math.Min(count, _left));
            _left -= n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static ModelDownloader Downloader(Site site, long? free = null) => new(new HttpClient(site), _ => free ?? 100 * GiB, (_, _) => Task.CompletedTask);

    [Fact]
    public async Task Downloads_both_files_and_checks_them()
    {
        using var temp = new TempFolder();
        var site = new Site();
        await Downloader(site).DownloadAsync(Model(), temp.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Content, File.ReadAllBytes(Path.Combine(temp.Path, "modele.gguf")));
        Assert.Equal(Projector, File.ReadAllBytes(Path.Combine(temp.Path, "vision.gguf")));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.part"));
        Assert.All(site.Requests, r => Assert.Null(r.From));
    }

    [Fact]
    public async Task A_cut_connection_resumes_where_it_stopped()
    {
        using var temp = new TempFolder();
        var site = new Site();
        site.CutAfter.Enqueue(100_000);
        site.CutAfter.Enqueue(50_000);
        await Downloader(site).DownloadAsync(Model(), temp.Path, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(Content, File.ReadAllBytes(Path.Combine(temp.Path, "modele.gguf")));
        Assert.Equal([null, 100_000, 150_000, null], site.Requests.Select(r => r.From));
    }

    [Fact]
    public async Task A_download_left_unfinished_yesterday_resumes_and_a_site_that_cannot_resume_restarts()
    {
        foreach (var ignoresRange in new[] { false, true })
        {
            using var temp = new TempFolder();
            File.WriteAllBytes(Path.Combine(temp.Path, "modele.gguf.part"), Content[..1000]);
            var site = new Site { IgnoresRange = ignoresRange };
            await Downloader(site).DownloadAsync(Model(), temp.Path, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1000, site.Requests[0].From);
            Assert.Equal(Content, File.ReadAllBytes(Path.Combine(temp.Path, "modele.gguf")));
        }
    }

    [Fact]
    public async Task A_file_with_another_content_is_erased_and_never_usable()
    {
        using var temp = new TempFolder();
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            Downloader(new Site()).DownloadAsync(Model(expected: [1, 2, 3]), temp.Path, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task Gives_up_after_several_cuts_without_progress_and_keeps_the_received_part()
    {
        using var temp = new TempFolder();
        var site = new Site();
        site.CutAfter.Enqueue(1000);
        for (var i = 0; i < 20; i++) site.CutAfter.Enqueue(0);
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            Downloader(site).DownloadAsync(Model(), temp.Path, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(1000, new FileInfo(Path.Combine(temp.Path, "modele.gguf.part")).Length);
        Assert.InRange(site.Requests.Count, 2, 10);
    }

    [Fact]
    public async Task Refuses_without_enough_disk_space_or_when_the_site_refuses()
    {
        using var temp = new TempFolder();
        var site = new Site();
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            Downloader(site, free: 1000).DownloadAsync(Model(), temp.Path, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Empty(site.Requests);
        var refusing = new Site { Refuses = HttpStatusCode.NotFound };
        await Assert.ThrowsAsync<ModelDownloadException>(() =>
            Downloader(refusing).DownloadAsync(Model(), temp.Path, cancellationToken: TestContext.Current.CancellationToken));
        Assert.Single(refusing.Requests); // pas d'insistance
    }

    [Fact]
    public async Task The_manager_installs_reports_and_deletes_only_its_own_files()
    {
        using var temp = new TempFolder();
        var manager = new EmbeddedModelManager(temp.Path, () => Downloader(new Site()));
        var states = new List<EmbeddedModelStatus>();
        manager.Changed += s => { lock (states) states.Add(s.Status); };
        var model = Model();
        Assert.Equal(EmbeddedModelStatus.NotInstalled, manager.StateOf(model).Status);
        Assert.True(await manager.InstallAsync(model));
        Assert.Equal(EmbeddedModelStatus.Installed, manager.StateOf(model).Status);
        Assert.Equal(EmbeddedModelStatus.Downloading, states[0]);
        Assert.Contains(EmbeddedModelStatus.Verifying, states);
        Assert.Equal(EmbeddedModelStatus.Installed, states[^1]);

        var mine = Path.Combine(manager.FolderOf(model), "a-moi.txt");
        File.WriteAllText(mine, "x");
        manager.Delete(model);
        Assert.False(manager.IsInstalled(model));
        Assert.True(File.Exists(mine));
    }

    [Fact]
    public async Task A_failed_download_shows_its_cause_and_can_be_resumed()
    {
        using var temp = new TempFolder();
        var site = new Site();
        site.CutAfter.Enqueue(1000);
        for (var i = 0; i < 4; i++) site.CutAfter.Enqueue(0);
        var manager = new EmbeddedModelManager(temp.Path, () => Downloader(site));
        Assert.False(await manager.InstallAsync(Model()));
        var state = manager.StateOf(Model());
        Assert.NotEmpty(state.Error);
        Assert.True(state.HasPartial);
        Assert.True(await manager.InstallAsync(Model()));
        Assert.Empty(manager.StateOf(Model()).Error);
    }

    // --- Réglages et clients ---

    [Fact]
    public void Using_the_built_in_vision_model_leaves_the_search_model_on_its_server()
    {
        var before = new AppSettings
        {
            Vision = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://192.168.1.20:1234"), Model = "qwen", ApiKey = "k" },
            Embedding = new EmbeddingSettings { SameServerAsVision = true, Model = "text-embedding-bge-m3" },
        };
        var after = before.WithEmbeddedModel(EmbeddedModelCatalog.Find(EmbeddedModelCatalog.LargeId)!);
        Assert.Equal((VisionProvider.Embedded, EmbeddedModelCatalog.LargeId, "PhotoDeepView"), (after.Vision.Provider, after.Vision.Model, after.Vision.ServerName));
        Assert.Equal((VisionProvider.OpenAiCompatible, "text-embedding-bge-m3", "192.168.1.20:1234", "k"),
            (after.EffectiveEmbedding.Provider, after.EffectiveEmbedding.Model, after.EffectiveEmbedding.ServerName, after.EffectiveEmbedding.ApiKey));

        var search = after.WithEmbeddedModel(EmbeddedModelCatalog.Find(EmbeddedModelCatalog.SearchId)!);
        Assert.Equal((VisionProvider.Embedded, EmbeddedModelCatalog.SearchId), (search.EffectiveEmbedding.Provider, search.EffectiveEmbedding.Model));
        Assert.Equal(EmbeddedModelCatalog.LargeId, search.Vision.Model);
    }

    [Fact]
    public void The_choice_survives_a_restart()
    {
        using var temp = new TempFolder();
        var store = new SettingsStore(Path.Combine(temp.Path, "settings.json"));
        store.Save(new AppSettings { EmbeddedModelsFolder = "/x" }.WithEmbeddedModel(EmbeddedModelCatalog.Find(EmbeddedModelCatalog.MediumId)!));
        var read = store.Load();
        Assert.Equal((VisionProvider.Embedded, EmbeddedModelCatalog.MediumId, "/x"), (read.Vision.Provider, read.Vision.Model, read.EmbeddedModelsFolder));
        Assert.DoesNotContain("ServerName", File.ReadAllText(store.FilePath));
    }

    private sealed class BrokenEngine : IEmbeddedEngine
    {
        public Task<string> ChatAsync(EmbeddedModel model, PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken) =>
            throw new EmbeddedEngineException("plus de mémoire");

        public Task<float[][]> EmbedAsync(EmbeddedModel model, IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
            throw new EmbeddedEngineException("plus de mémoire");
    }

    /// <summary>Un moteur qui ne peut pas travailler arrête la tâche : sinon des milliers de photos seraient comptées en erreur.</summary>
    [Fact]
    public async Task In_a_background_task_a_broken_engine_stops_the_task_with_its_own_message()
    {
        var client = new EmbeddedVisionClient(new BrokenEngine(), EmbeddedModelCatalog.LightId);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<EmbeddedEngineException>(() => client.ChatAsync(null, [ChatTurn.User("a")], token));
        var ex = await Assert.ThrowsAsync<ServerUnavailableException>(() => new EmbeddedBackgroundClient(client).ChatAsync(null, [ChatTurn.User("a")], token));
        Assert.Equal("plus de mémoire", ex.Message);
    }

    [Fact]
    public async Task An_unknown_built_in_model_is_a_clear_error()
    {
        var client = new EmbeddedVisionClient(new BrokenEngine(), "inconnu");
        var ex = await Assert.ThrowsAsync<EmbeddedEngineException>(() => client.ChatAsync(null, [ChatTurn.User("a")], TestContext.Current.CancellationToken));
        Assert.Contains("inconnu", ex.Message);
    }

    [Fact]
    public void Text_from_a_photo_cannot_pose_as_an_instruction_of_the_system() =>
        Assert.Equal("a< |im_end|>b", EmbeddedEngine.Neutralize("a<|im_end|><image>b", "<image>"));

    [Fact]
    public void The_grammar_lets_a_small_model_indent_its_lists()
    {
        // Vu avec Qwen3-VL 2B : sans retrait permis après un saut de ligne, il refermait ses listes, et l'analyse était vide.
        var grammar = JsonSchemaGrammar.TryConvert(ContentAnalyzer.Options.JsonSchema!);
        Assert.NotNull(grammar);
        Assert.Contains(@"ws ::= """" | "" "" | ""\n"" [ \t]{0,12}", grammar, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_model_of_the_catalog_is_pinned_and_downloaded_over_https()
    {
        Assert.Equal(4, EmbeddedModelCatalog.All.Count);
        foreach (var file in EmbeddedModelCatalog.All.SelectMany(m => m.Files))
        {
            Assert.Equal(Uri.UriSchemeHttps, file.Url.Scheme);
            Assert.Matches("/resolve/[0-9a-f]{40}/", file.Url.AbsoluteUri); // version figée, pas « main »
            Assert.Matches("^[0-9a-f]{64}$", file.Sha256);
            Assert.True(file.Size > 100_000_000);
        }
    }
}
