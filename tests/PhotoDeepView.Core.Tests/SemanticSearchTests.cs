using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

public class SemanticSearchTests
{
    /// <summary>Faux modèle d'embeddings : sac de mots (racines de 4 lettres) projeté sur 64 dimensions.</summary>
    private sealed class BagOfWordsEmbedder : IEmbeddingClient
    {
        public string Model => "faux-embed";
        public int Calls { get; private set; }

        public Task<float[][]> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(texts.Select(Vector).ToArray());
        }

        private static float[] Vector(string text)
        {
            var v = new float[64];
            foreach (var w in FrenchStopWords.Significant(text.ToLowerInvariant()))
            {
                var root = w.Length > 4 ? w[..4] : w;
                v[(int)((uint)StringComparer.Ordinal.GetHashCode(root) % 64)] += 1;
            }
            return v;
        }
    }

    private static PhotoRecord Photo(string path, string description) => new()
    {
        Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch,
        Description = description, Status = PhotoStatus.Described,
    };

    [Fact]
    public async Task Finds_the_photo_matching_a_description_in_plain_words()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var rousse = db.UpsertPhoto(Photo("/p/1.jpg", "Une femme rousse, vue de dos, marche dans un champ de blé au coucher du soleil."));
        db.UpsertPhoto(Photo("/p/2.jpg", "Un chien noir court sur la plage."));
        db.UpsertPhoto(Photo("/p/3.jpg", "Portrait en gros plan d'un homme barbu qui sourit."));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(3, EmbeddingIndexer.CountPending(db, embedder.Model));
        Assert.Equal(3, await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct));
        Assert.Equal(0, EmbeddingIndexer.CountPending(db, embedder.Model));

        var hits = await SemanticSearch.SearchAsync(db, embedder, "C'est une femme avec des cheveux roux, elle est de dos", 10, ct);

        Assert.Equal(rousse, hits[0].PhotoId);
        Assert.True(hits[0].Similarity > 0.3f);
        Assert.True(hits[0].KeywordMatch); // « femme » et « dos » figurent dans la description
    }

    [Fact]
    public async Task Keywords_alone_work_without_an_embedding_model()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Photo("/p/1.jpg", "Un chien noir court sur la plage."));
        var eglise = db.UpsertPhoto(Photo("/p/2.jpg", "Une église romane au coucher du soleil."));

        var hits = await SemanticSearch.SearchAsync(db, null, "je cherche une eglise au soleil couchant", 10,
            TestContext.Current.CancellationToken);

        Assert.Equal(eglise, Assert.Single(hits).PhotoId);
        Assert.Null(hits[0].Similarity);
    }

    [Fact]
    public async Task Embeddings_are_refreshed_when_the_record_changes()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Photo("/p/1.jpg", "Un chien sur la plage."));
        db.UpsertPhoto(Photo("/p/2.jpg", "")); // rien à indexer
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);

        db.AddAnnotation(id, "Critique artistique", "Critique", "Belle lumière rasante.", "gemma3");
        Assert.Equal(1, EmbeddingIndexer.CountPending(db, embedder.Model));
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);
        Assert.Equal(0, EmbeddingIndexer.CountPending(db, embedder.Model));

        Assert.Equal(1, EmbeddingIndexer.CountPending(db, "autre-modele")); // changer de modèle oblige à tout recalculer
        db.DeletePhotos([id]);
        Assert.Empty(db.GetEmbeddings(embedder.Model)); // supprimé avec la photo
    }

    private sealed class FakeHandler(string json) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public JsonNode? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task Ollama_embed_request_and_response()
    {
        var handler = new FakeHandler("""{"embeddings":[[0.1,0.2],[0.3,0.4]]}""");
        var client = new EmbeddingClient(new HttpClient(handler), new EmbeddingSettings { Model = "bge-m3" }.Resolve(new VisionSettings()));

        var vectors = await client.EmbedAsync(["a", "b"], TestContext.Current.CancellationToken);

        Assert.Equal("/api/embed", handler.Request!.RequestUri!.AbsolutePath);
        Assert.Equal("bge-m3", (string?)handler.Body!["model"]);
        Assert.Equal(2, handler.Body["input"]!.AsArray().Count);
        Assert.Equal(0.4f, vectors[1][1]);
    }

    [Fact]
    public async Task OpenAi_compatible_embed_request_and_response_in_index_order()
    {
        var handler = new FakeHandler("""{"data":[{"index":1,"embedding":[9,9]},{"index":0,"embedding":[1,2]}]}""");
        var client = new EmbeddingClient(new HttpClient(handler), new EmbeddingSettings
        {
            SameServerAsVision = false, Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234"),
            Model = "text-embedding-nomic-embed-text-v1.5", ApiKey = "k",
        }.Resolve(new VisionSettings())); // serveur propre : celui du modèle vision (Ollama) est ignoré

        var vectors = await client.EmbedAsync(["a", "b"], TestContext.Current.CancellationToken);

        Assert.Equal("/v1/embeddings", handler.Request!.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal([1f, 2f], vectors[0]);
        Assert.Equal("search_query: x", SemanticText.AsQuery(client.Model, "x"));
    }

    [Fact]
    public void Vectors_round_trip_and_similarity_of_normalized_vectors()
    {
        var a = VectorMath.Normalize([3f, 4f]);
        Assert.Equal([0.6f, 0.8f], VectorMath.FromBytes(VectorMath.ToBytes(a)));
        Assert.Equal(1f, VectorMath.Similarity(a, a), 5);
        Assert.Equal(0f, VectorMath.Similarity(a, [1f, 2f, 3f]));
    }

    private sealed class RoutingHandler(Dictionary<string, (HttpStatusCode Status, string Json)> routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var (status, json) = routes.TryGetValue(request.RequestUri!.AbsolutePath, out var r) ? r : (HttpStatusCode.NotFound, "");
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task Lm_studio_lists_only_embedding_models()
    {
        var http = new HttpClient(new RoutingHandler(new()
        {
            ["/api/v0/models"] = (HttpStatusCode.OK, """
                {"data":[{"id":"qwen2.5-vl-7b","type":"vlm"},{"id":"text-embedding-nomic-embed-text-v1.5","type":"embeddings"},
                         {"id":"text-embedding-bge-m3","type":"embeddings"}]}
                """),
        }));
        var settings = new EmbeddingSettings { SameServerAsVision = false, Endpoint = new Uri("http://mac:1234") };

        var list = await EmbeddingServerProbe.ListModelsAsync(http, settings, TestContext.Current.CancellationToken);

        Assert.True(list.OnlyEmbeddings);
        Assert.Equal(["text-embedding-bge-m3", "text-embedding-nomic-embed-text-v1.5"], list.Models);
    }

    [Fact]
    public async Task Other_servers_list_all_models_with_embedding_models_first()
    {
        var http = new HttpClient(new RoutingHandler(new()
        {
            ["/api/tags"] = (HttpStatusCode.OK, """{"models":[{"name":"qwen2.5vl:7b"},{"name":"bge-m3:latest"},{"name":"gemma3:12b"}]}"""),
        }));
        var settings = new EmbeddingSettings { Model = "x" }.Resolve(new VisionSettings()); // Ollama par défaut

        var list = await EmbeddingServerProbe.ListModelsAsync(http, settings, TestContext.Current.CancellationToken);

        Assert.False(list.OnlyEmbeddings);
        Assert.Equal(["bge-m3:latest", "gemma3:12b", "qwen2.5vl:7b"], list.Models);
    }

    [Fact]
    public async Task Testing_a_model_reports_vector_size_or_a_clear_error()
    {
        var ok = new HttpClient(new RoutingHandler(new() { ["/api/embed"] = (HttpStatusCode.OK, """{"embeddings":[[0.1,0.2,0.3]]}""") }));
        var settings = new EmbeddingSettings { Model = "bge-m3" }.Resolve(new VisionSettings());
        Assert.Equal(3, await EmbeddingServerProbe.TestAsync(ok, settings, TestContext.Current.CancellationToken));

        var missing = new HttpClient(new RoutingHandler(new() { ["/api/embed"] = (HttpStatusCode.NotFound, """{"error":"model \"bge-m3\" not found"}""") }));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => EmbeddingServerProbe.TestAsync(missing, settings, TestContext.Current.CancellationToken));
        Assert.Contains("404", ex.Message);
        Assert.Contains("not found", ex.Message);
    }
}
