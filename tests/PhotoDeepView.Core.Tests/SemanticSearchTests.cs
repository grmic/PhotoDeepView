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

        /// <summary>Hachage stable d'une exécution à l'autre (GetHashCode est aléatoire par processus).</summary>
        private static int StableBucket(string s)
        {
            uint h = 2166136261;
            foreach (var c in s) h = (h ^ c) * 16777619;
            return (int)(h % 64);
        }

        private static float[] Vector(string text)
        {
            var v = new float[64];
            foreach (var w in FrenchStopWords.Significant(text.ToLowerInvariant()))
            {
                var root = w.Length > 4 ? w[..4] : w;
                v[StableBucket(root)] += 1;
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

    /// <summary>
    /// Cas réel : « femme nue » proposait ensuite, à 38 %, des femmes âgées habillées qui dansent « pieds nus ».
    /// </summary>
    [Fact]
    public async Task Barefoot_dressed_women_are_not_results_for_a_nude_woman()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var nue = db.UpsertPhoto(Photo("/p/1.jpg",
            "Une femme aux cheveux bouclés, vêtue d'un drapé en tissu ocre, pose devant un mur gris-bleu. Mots-clés : femme nue, drapé, portrait, corps humain"));
        var danse1 = db.UpsertPhoto(Photo("/p/2.jpg",
            "Une femme âgée, vêtue d'une jupe violette et d'un haut noir, pratique une danse expressive. Elle est pieds nus. Mots-clés : danse, femme, studio, pieds nus"));
        var danse2 = db.UpsertPhoto(Photo("/p/3.jpg",
            "Une femme âgée danse pieds nus dans un atelier aux murs blancs. Mots-clés : danse, femme, atelier, pieds nus"));
        var nu = db.UpsertPhoto(Photo("/p/4.jpg",
            "Nu artistique en noir et blanc : une femme nue allongée sur un drap. Mots-clés : nu, femme, noir et blanc"));
        db.UpsertPhoto(Photo("/p/5.jpg", "Un chien noir court sur la plage."));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);

        foreach (var client in new IEmbeddingClient?[] { embedder, null })
        {
            var hits = await SemanticSearch.SearchAsync(db, client, "femme nue", 10, ct);
            var ids = hits.Select(h => h.PhotoId).ToList();

            Assert.Equal(new[] { nu, nue }.Order(), ids.Take(2).Order());
            Assert.DoesNotContain(danse1, ids); // habillée : contredit « nue »
            Assert.DoesNotContain(danse2, ids); // « pieds nus » ne veut pas dire nue
        }
    }

    // Cas réel : « photographies du ciel » plaçait en tête des randonneurs dont le ciel n'est que le décor.
    private const string Hiker1 =
        "Un homme, les bras levés en signe de joie, se tient sur un versant herbeux au milieu d'un paysage alpin spectaculaire. "
        + "Derrière lui, des montagnes rocheuses et des glaciers dominent la scène. Le ciel est partiellement nuageux, avec des bleus "
        + "profonds contrastant avec les blancs des nuages.\n\nMots-clés : montagne, randonnée, glacier, cairn, ciel nuageux, joie, paysage";
    private const string Hiker2 =
        "Un homme souriant, vêtu d'un t-shirt clair, pose joyeusement avec les bras écartés sur un sentier rocailleux en montagne. "
        + "Derrière lui s'étend un paysage alpin avec des sommets enneigés sous un ciel nuageux.\n\nMots-clés : montagne, glacier, randonnée, nuageux, homme";
    private const string Sky1 =
        "Un ciel d'orage aux nuages sombres et tourmentés occupe presque toute l'image, au-dessus d'une étroite bande de plaine. "
        + "La lumière est dramatique.\nSujet principal : ciel d'orage\nMots-clés : ciel, nuages, orage, dramatique";
    private const string Sky2 =
        "Le ciel au coucher du soleil, strié de nuages roses et orangés. Aucun sujet au sol.\n\nMots-clés : ciel, nuages, coucher de soleil";

    // Deuxième cas réel : le ciel est dans la première phrase, mais seulement comme décor.
    private const string Festival =
        "Cette photographie en plan moyen montre une scène animée d'un festival médiéval ou renaissance en plein air, sous un ciel "
        + "bleu ensoleillé. Au premier plan, plusieurs hommes en costume d'époque participent à une démonstration d'escrime.\n"
        + "Mots-clés : festival médiéval, escrime, costumes, campagne, soleil, tentes, foule";
    private const string Meditation =
        "Une femme est assise en position de méditation ou de danse, les bras écartés, la tête levée vers le ciel, dans un espace "
        + "sombre et texturé. L'ambiance est mystique.\nMots-clés : méditation, danse, lumière, tatouage, mystère, féminin, corps";

    [Fact]
    public async Task Sky_photos_rank_before_hikers_with_sky_in_the_background()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var hiker1 = db.UpsertPhoto(Photo("/p/IMG_3551.jpg", Hiker1));
        var hiker2 = db.UpsertPhoto(Photo("/p/IMG_3552.jpg", Hiker2));
        var festival = db.UpsertPhoto(Photo("/p/_DSF9015.RAF", Festival));
        var meditation = db.UpsertPhoto(Photo("/p/_DSF0039.jpg", Meditation));
        long[] decor = [hiker1, hiker2, festival, meditation];
        var sky1 = db.UpsertPhoto(Photo("/p/1.jpg", Sky1));
        var sky2 = db.UpsertPhoto(Photo("/p/2.jpg", Sky2));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);
        var aiPlan = QueryInterpreter.ParseAnswer(
            """{"sujet":"ciel","criteres":["ciel"],"exclusions":[],"cadrage":null,"reformulation":"le ciel, sujet principal de la photo"}""",
            "photographies du ciel");

        foreach (var client in new IEmbeddingClient?[] { embedder, null })
        {
            foreach (var plan in new[] { null, aiPlan })
            {
                var hits = await SemanticSearch.SearchAsync(db, client, "photographies du ciel", 10, ct, plan);
                var ids = hits.Select(h => h.PhotoId).ToList();
                Assert.Equal(new[] { sky1, sky2 }.Order(), ids.Take(2).Order());
                Assert.All(hits.Take(2), h => Assert.True(h.SubjectMatch));
                Assert.All(hits.Where(h => decor.Contains(h.PhotoId)), h => Assert.False(h.SubjectMatch));
                Assert.True(hits[0].Relevance >= hits[^1].Relevance);
                if (plan is not null)
                {
                    // Le modèle a identifié le sujet « ciel » : les photos où le ciel n'est qu'un décor sont écartées.
                    Assert.Equal(2, hits.Count);
                }
                else
                {
                    // Sans le modèle : elles restent, mais nettement pénalisées.
                    Assert.All(hits.Where(h => decor.Contains(h.PhotoId)), h => Assert.True(h.Relevance <= 60, $"{h.PhotoId}: {h.Relevance}"));
                }
            }
        }
    }

    private const string HatWoman =
        "Une femme souriante, portant un grand chapeau de paille, pose joyeusement près d'un arbre aux branches noueuses. Elle se tient "
        + "au bord d'un lac calme, avec un paysage montagneux flou en arrière-plan, sous un ciel lumineux.\n"
        + "Mots-clés : femme, lac, narcisse, printemps, chapeau, montagne, nature, sourire, arbre, fleurs";
    private const string Hiker3530 =
        "Un homme souriant, équipé d'un sac à dos jaune et de bâtons de randonnée, pose sur un terrain rocailleux en pleine montagne. "
        + "La lumière est diffuse, suggérant un ciel couvert, sans ombres marquées.\n\n"
        + "Mots-clés : randonnée, glacier, montagne, cascade, randonnée alpine, équipement, nature sauvage, sourire";
    private const string Eclipse =
        "Cette photographie montre une éclipse partielle de la Lune, visible en tant que croissant rougeâtre dans un ciel nocturne "
        + "profondément noir. Aucune personne n'apparaît dans l'image.\n"
        + "Mots-clés : éclipse, lune, nuit, ciel, rouge, astronomie, phénomène, céleste, noir, croissant";

    [Fact]
    public async Task Precision_slider_filters_the_same_results_without_searching_again()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var hiker = db.UpsertPhoto(Photo("/p/IMG_3551.jpg", Hiker1));
        var festival = db.UpsertPhoto(Photo("/p/_DSF9015.RAF", Festival));
        var sky1 = db.UpsertPhoto(Photo("/p/1.jpg", Sky1));
        var sky2 = db.UpsertPhoto(Photo("/p/2.jpg", Sky2));
        // Cas réels du curseur : le ciel n'est qu'au détour d'une phrase, ou loin dans les mots-clés.
        var hat = db.UpsertPhoto(Photo("/p/_DSF3815.jpg", HatWoman));
        var hiker3530 = db.UpsertPhoto(Photo("/p/IMG_3530.jpg", Hiker3530));
        var eclipse = db.UpsertPhoto(Photo("/p/_DSF6700.RAF", Eclipse));
        db.UpsertPhoto(Photo("/p/3.jpg", "Un chien noir court sur la plage.\nMots-clés : chien, plage"));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);

        var all = await SemanticSearch.SearchAllAsync(db, embedder, "photographies du ciel", ct);
        var calls = embedder.Calls;
        IReadOnlyList<long> Ids(SearchPrecision p, IReadOnlySet<long>? confirmed = null) =>
            SemanticSearch.Filter(all, p, 50, confirmed).Select(h => h.PhotoId).ToList();

        var large = Ids(SearchPrecision.Large);
        var balanced = Ids(SearchPrecision.Balanced);
        var precise = Ids(SearchPrecision.Precise);
        var veryPrecise = Ids(SearchPrecision.VeryPrecise);
        Assert.Equal(calls, embedder.Calls); // aucun nouveau calcul
        Assert.Contains(hiker, large);
        Assert.Contains(festival, large);
        Assert.Equal(large.Count, all.Count(h => h.MaxPrecision is not null));
        Assert.True(large.Count >= balanced.Count && balanced.Count >= precise.Count && precise.Count >= veryPrecise.Count);
        // Précise : « ciel » dans le sujet ou les mots-clés ; pas « sous un ciel lumineux » ni « suggérant un ciel couvert ».
        Assert.Equal(new[] { sky1, sky2, hiker, eclipse }.Order(), precise.Order());
        Assert.DoesNotContain(hat, precise);
        Assert.DoesNotContain(hiker3530, precise);
        // Très précise : le ciel est le sujet (début de la description ou premiers mots-clés), pas un mot-clé parmi d'autres.
        Assert.Equal(new[] { sky1, sky2, eclipse }.Order(), veryPrecise.Order());
        // Validée par l'IA : toutes les photos de « Précise » relues ; avant la relecture, la liste « Précise ».
        Assert.Equal(precise, Ids(SearchPrecision.AiVerified));
        Assert.Equal(new[] { sky2, hiker }.Order(), Ids(SearchPrecision.AiVerified, new HashSet<long> { sky2, hiker, festival }).Order());
        Assert.Equal(100, SemanticSearch.Filter(all, SearchPrecision.Precise)[0].Relevance);
    }

    [Fact]
    public async Task Exclusions_from_the_plan_remove_photos_showing_them()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var hiker = db.UpsertPhoto(Photo("/p/IMG_3552.jpg", Hiker2));
        var sky = db.UpsertPhoto(Photo("/p/1.jpg", Sky1));
        var plan = new QueryPlan("paysage de montagne sans personne", null, ["montagne"], ["homme"], null, FromAi: true);
        db.UpsertPhoto(Photo("/p/3.jpg", "Un massif de montagne enneigé au lever du jour.\nMots-clés : montagne, neige, aube"));

        var hits = await SemanticSearch.SearchAsync(db, null, "paysage de montagne sans personne", 10,
            TestContext.Current.CancellationToken, plan);

        Assert.DoesNotContain(hiker, hits.Select(h => h.PhotoId));
        Assert.DoesNotContain(sky, hits.Select(h => h.PhotoId));
        Assert.Single(hits);
    }

    [Theory]
    [InlineData("Un ciel d'orage.\nSujet principal : ciel d'orage\nMots-clés : ciel", "ciel d'orage")]
    [InlineData("Un homme se tient sur un versant. Derrière lui, le ciel.\nMots-clés : montagne", "Un homme se tient sur un versant")]
    [InlineData("Un randonneur marche sous un ciel d'orage.", "Un randonneur marche")]
    [InlineData(Festival, "Cette photographie en plan moyen montre une scène animée d'un festival médiéval ou renaissance en plein air")]
    [InlineData(Meditation, "Une femme est assise en position de méditation ou de danse")]
    [InlineData("Le ciel au coucher du soleil, strié de nuages roses.", "Le ciel au coucher du soleil")]
    [InlineData("Mots-clés : ciel", null)]
    [InlineData("", null)]
    public void Subject_is_the_subject_line_or_the_first_sentence(string description, string? subject) =>
        Assert.Equal(subject, SemanticText.SubjectOf(description));

    [Fact]
    public void Query_interpreter_reads_the_model_answer_or_gives_up()
    {
        var plan = QueryInterpreter.ParseAnswer("""
            <think>L'utilisateur veut le ciel.</think>
            ```json
            {"sujet": "ciel", "criteres": ["ciel", "nuages"], "exclusions": ["personne"], "cadrage": "plan large",
             "reformulation": "un ciel nuageux"}
            ```
            """, "photographies du ciel sans personne");
        Assert.NotNull(plan);
        Assert.True(plan.FromAi);
        Assert.Equal("ciel", plan.Subject);
        Assert.Equal(["ciel", "nuages"], plan.Criteria);
        Assert.Equal(["personne"], plan.Exclusions);
        Assert.Equal("plan large", plan.Framing);
        Assert.Equal("ciel nuages plan large", plan.CriteriaText);
        Assert.Equal("un ciel nuageux", plan.SearchText);

        var subjectOnly = QueryInterpreter.ParseAnswer("""{"sujet":"chien","criteres":[],"cadrage":"null"}""", "un chien");
        Assert.Equal(["chien"], subjectOnly!.Criteria);
        Assert.Null(subjectOnly.Framing);
        Assert.Equal("un chien", subjectOnly.SearchText);

        Assert.Null(QueryInterpreter.ParseAnswer("Je ne sais pas.", "x"));
        Assert.Null(QueryInterpreter.ParseAnswer("{ pas du json }", "x"));
        Assert.Null(QueryInterpreter.ParseAnswer("""{"sujet":null,"criteres":[]}""", "x"));
        Assert.Contains("photographies du ciel", QueryInterpreter.BuildPrompt("photographies du ciel"));
    }

    private sealed class YesNoVision(params string[] answers) : IVisionClient
    {
        public int Calls { get; private set; }
        public List<PreparedImageMarker> Seen { get; } = [];

        public Task<string> ChatAsync(Imaging.PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            Seen.Add(new PreparedImageMarker(image is not null, turns[^1].Content));
            return Task.FromResult(answers[Calls++ % answers.Length]);
        }
    }

    public sealed record PreparedImageMarker(bool HasImage, string Prompt);

    private sealed class AnyPreparer : Imaging.IImagePreparer
    {
        public bool CanPrepare(string path) => true;
        public Task<Imaging.PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            Task.FromResult(new Imaging.PreparedImage([0xFF, 0xD8], "image/jpeg"));
    }

    [Fact]
    public async Task Visual_check_looks_at_each_image_and_reads_yes_or_no()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("a.jpg", [1]);
        var b = tmp.File("b.jpg", [1]);
        var c = tmp.File("c.jpg", [1]);
        var vision = new YesNoVision("OUI", "<think>Le ciel est en décor.</think>Non.", "Peut-être");
        var plan = new QueryPlan("le ciel", "ciel", ["ciel"], [], null, true);

        var verdicts = await VisualReranker.CheckAsync(vision, new AnyPreparer(), "photographies du ciel", plan,
            [(1, a), (2, b), (3, c), (4, Path.Combine(tmp.Path, "absente.jpg"))], null, TestContext.Current.CancellationToken);

        Assert.Equal([(1L, (bool?)true), (2L, false), (3L, null), (4L, null)], verdicts);
        Assert.Equal(3, vision.Calls); // pas d'appel pour un fichier introuvable
        Assert.All(vision.Seen, s => Assert.True(s.HasImage));
        Assert.Contains("« ciel »", vision.Seen[0].Prompt);
        Assert.Contains("décor", vision.Seen[0].Prompt);
        Assert.Equal(true, VisualReranker.ParseAnswer("**Oui**, c'est bien un ciel."));
        Assert.Equal(false, VisualReranker.ParseAnswer("No."));
    }

    [Theory]
    [InlineData("femme nue", "Une femme pieds nus, vêtue d'une robe.", 1, true)]
    [InlineData("femme nue", "Une femme danse pieds-nus.", 1, false)]
    [InlineData("femme nue", "Une femme nue, à peine vêtue d'un voile.", 2, false)]
    [InlineData("femme nue", "Nu féminin de dos.", 1, false)]
    [InlineData("visage en gros plan", "Gros plan sur le visage d'un enfant.", 2, false)]
    public void Criteria_ignore_misleading_idioms_and_spot_contradictions(string query, string text, int covered, bool contradicted)
    {
        var verdict = CriteriaCheck.Evaluate(query, text);
        Assert.Equal(covered, verdict.Covered);
        Assert.Equal(contradicted, verdict.Contradicted);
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
    public async Task Lm_studio_lists_all_models_with_embedding_models_first()
    {
        var http = new HttpClient(new RoutingHandler(new()
        {
            ["/api/v0/models"] = (HttpStatusCode.OK, """
                {"data":[{"id":"qwen2.5-vl-7b","type":"vlm"},{"id":"text-embedding-nomic-embed-text-v1.5","type":"embeddings"},
                         {"id":"bge-m3-8bit","type":"llm"},{"id":"a-mystery-model","type":"llm"}]}
                """),
        }));
        var settings = new EmbeddingSettings { SameServerAsVision = false, Endpoint = new Uri("http://mac:1234") };

        var list = await EmbeddingServerProbe.ListModelsAsync(http, settings, TestContext.Current.CancellationToken);

        Assert.True(list.TypedByServer);
        // Une version MLX de bge-m3 que LM Studio type « llm » reste proposée, mais pas en tête :
        // LM Studio la chargerait comme modèle de chat (« Failed to load LLM »).
        Assert.Equal(["text-embedding-nomic-embed-text-v1.5", "a-mystery-model", "bge-m3-8bit", "qwen2.5-vl-7b"], list.Models);
        Assert.Equal(["text-embedding-nomic-embed-text-v1.5"], list.Recognized);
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

        Assert.False(list.TypedByServer);
        Assert.Equal(["bge-m3:latest", "gemma3:12b", "qwen2.5vl:7b"], list.Models);
    }

    [Fact]
    public async Task Testing_a_model_reports_vector_size_or_a_clear_error()
    {
        var ok = new HttpClient(new RoutingHandler(new() { ["/api/embed"] = (HttpStatusCode.OK, """{"embeddings":[[0.1,0.2,0.3]]}""") }));
        var settings = new EmbeddingSettings { Model = "bge-m3" }.Resolve(new VisionSettings());
        Assert.Equal((3, false), await EmbeddingServerProbe.TestAsync(ok, settings, TestContext.Current.CancellationToken));

        var missing = new HttpClient(new RoutingHandler(new() { ["/api/embed"] = (HttpStatusCode.NotFound, """{"error":"model \"bge-m3\" not found"}""") }));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => EmbeddingServerProbe.TestAsync(missing, settings, TestContext.Current.CancellationToken));
        Assert.Contains("404", ex.Message);
        Assert.Contains("not found", ex.Message);
    }

    /// <summary>Requêtes reçues, dans l'ordre ; la réponse d'une route peut changer après un appel donné.</summary>
    private sealed class ScriptedHandler(Func<string, int, (HttpStatusCode Status, string Json)> respond) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Content is not null)
            {
                path += " " + await request.Content.ReadAsStringAsync(ct);
            }
            Calls.Add(path);
            var (status, json) = respond(request.RequestUri!.AbsolutePath, Calls.Count(c => c.StartsWith(request.RequestUri!.AbsolutePath, StringComparison.Ordinal)));
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private const string NoModelsLoaded =
        """{"error":"No models loaded. Please load a model in the developer page or use the 'lms load' command."}""";

    [Fact]
    public async Task Lm_studio_model_is_loaded_on_demand_then_the_request_is_retried()
    {
        var handler = new ScriptedHandler((path, n) => path switch
        {
            "/v1/embeddings" when n == 1 => (HttpStatusCode.BadRequest, NoModelsLoaded),
            "/v1/embeddings" => (HttpStatusCode.OK, """{"data":[{"index":0,"embedding":[0.5,0.5]}]}"""),
            "/api/v1/models/load" => (HttpStatusCode.OK, """{"type":"embedding","instance_id":"bge-m3","status":"loaded"}"""),
            _ => (HttpStatusCode.NotFound, ""),
        });
        var settings = new EmbeddingSettings { SameServerAsVision = false, Endpoint = new Uri("http://mac:1234"), Model = "bge-m3" };

        var (size, loaded) = await EmbeddingServerProbe.TestAsync(new HttpClient(handler), settings, TestContext.Current.CancellationToken);

        Assert.Equal(2, size);
        Assert.True(loaded);
        Assert.Equal(3, handler.Calls.Count);
        Assert.StartsWith("/api/v1/models/load", handler.Calls[1]);
        Assert.Contains("\"model\":\"bge-m3\"", handler.Calls[1]);
    }

    [Fact]
    public async Task Lm_studio_load_failure_gives_a_clear_message()
    {
        var oldVersion = new ScriptedHandler((path, _) => path == "/v1/embeddings"
            ? (HttpStatusCode.BadRequest, NoModelsLoaded)
            : (HttpStatusCode.NotFound, """{"error":"Unexpected endpoint or method."}"""));
        var settings = new EmbeddingSettings { SameServerAsVision = false, Endpoint = new Uri("http://mac:1234"), Model = "bge-m3" };

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            EmbeddingServerProbe.TestAsync(new HttpClient(oldVersion), settings, TestContext.Current.CancellationToken));
        Assert.Contains("n'est pas chargé", ex.Message);
        Assert.Contains("0.4", ex.Message);

        var unknown = new ScriptedHandler((path, _) => path == "/v1/embeddings"
            ? (HttpStatusCode.BadRequest, NoModelsLoaded)
            : (HttpStatusCode.NotFound, """{"error":"Model bge-m3 not found"}"""));
        ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            EmbeddingServerProbe.TestAsync(new HttpClient(unknown), settings, TestContext.Current.CancellationToken));
        Assert.Contains("exactement celui de la liste", ex.Message);
    }

    [Fact]
    public async Task Lm_studio_loading_an_embedding_model_as_a_chat_model_gives_advice()
    {
        // Cas réel : JIT activé, bge-m3 MLX typé « llm ».
        var handler = new ScriptedHandler((_, _) => (HttpStatusCode.BadRequest,
            """{"error":{"type":"model_load_failed","message":"Failed to load LLM 'bge-m3': Error: Failed to load model."}}"""));
        var settings = new EmbeddingSettings { SameServerAsVision = false, Endpoint = new Uri("http://mac:1234"), Model = "bge-m3" };

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() =>
            EmbeddingServerProbe.TestAsync(new HttpClient(handler), settings, TestContext.Current.CancellationToken));

        Assert.Contains("modèle de chat", ex.Message);
        Assert.Contains("GGUF", ex.Message);
        Assert.Single(handler.Calls); // pas de demande de chargement : le modèle a déjà été essayé
    }

    [Fact]
    public async Task Ollama_errors_never_trigger_an_lm_studio_load()
    {
        var handler = new ScriptedHandler((path, _) => path == "/api/embed"
            ? (HttpStatusCode.BadRequest, NoModelsLoaded)
            : (HttpStatusCode.OK, "{}"));
        var settings = new EmbeddingSettings { Model = "bge-m3" }.Resolve(new VisionSettings());

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            EmbeddingServerProbe.TestAsync(new HttpClient(handler), settings, TestContext.Current.CancellationToken));
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task Lm_studio_v1_list_types_embedding_models()
    {
        var http = new HttpClient(new RoutingHandler(new()
        {
            ["/api/v1/models"] = (HttpStatusCode.OK, """
                {"models":[{"type":"llm","key":"qwen/qwen3-vl-8b","loaded_instances":[]},
                           {"type":"embedding","key":"text-embedding-multilingual-x","loaded_instances":[]}]}
                """),
            ["/api/v0/models"] = (HttpStatusCode.OK, """{"data":[{"id":"ignored","type":"llm"}]}"""),
        }));
        var settings = new EmbeddingSettings { SameServerAsVision = false, Endpoint = new Uri("http://mac:1234") };

        var list = await EmbeddingServerProbe.ListModelsAsync(http, settings, TestContext.Current.CancellationToken);

        Assert.True(list.TypedByServer);
        Assert.Equal(["text-embedding-multilingual-x", "qwen/qwen3-vl-8b"], list.Models);
        Assert.Contains("text-embedding-multilingual-x", list.Recognized);
    }

    /// <summary>
    /// Petit jeu d'évaluation en français : la question de l'utilisateur doit placer la bonne photo en tête,
    /// même quand le sens global (ici simulé par un sac de mots grossier) hésite. Cas réel : « une femme nu »
    /// plaçait une femme âgée « pieds nus » faisant du yoga devant un tableau de « femme nue ».
    /// </summary>
    [Theory]
    [InlineData("une femme nu", "/p/nue.jpg")]
    [InlineData("femme aux cheveux roux de dos", "/p/rousse.jpg")]
    [InlineData("un chien noir sur la plage", "/p/chien.jpg")]
    [InlineData("église romane coucher de soleil", "/p/eglise.jpg")]
    [InlineData("cherche visage en gros plan", "/p/visage.jpg")]
    [InlineData("je cherche une photo de montagne", "/p/montagne.jpg")]
    public async Task French_evaluation_set_puts_the_expected_photo_first(string query, string expected)
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Photo("/p/yoga.jpg", """
            Une femme âgée, pieds nus, exécute un mouvement de danse ou de yoga dans une pièce lumineuse. Elle porte une jupe violette.
            Mots-clés : danse, yoga, femme âgée, jupe violette, studio, lumière naturelle
            """));
        db.UpsertPhoto(Photo("/p/nue.jpg", """
            Peinture à l'huile représentant une femme nue aux longs cheveux roux, allongée contre une roche sombre près d'un lac.
            Mots-clés : femme nue, cheveux roux, lac, roche, peinture, académisme
            """));
        db.UpsertPhoto(Photo("/p/rousse.jpg", """
            Portrait d'une femme vue de dos, cheveux roux détachés sur un pull vert, devant un mur de pierre.
            Mots-clés : femme, cheveux roux, dos, portrait, automne
            """));
        db.UpsertPhoto(Photo("/p/chien.jpg", "Un chien noir court sur la plage au lever du jour.\nMots-clés : chien, plage, mer, matin"));
        db.UpsertPhoto(Photo("/p/eglise.jpg", "Une église romane au coucher du soleil, pierres dorées.\nMots-clés : église, roman, coucher de soleil"));
        // Cas réel : « gros plan » ne doit pas être confondu avec « premier plan », ni « plan » compter seul.
        db.UpsertPhoto(Photo("/p/montagne.jpg", """
            Un homme sur un sentier de montagne, entouré d'empilements de pierres. La roche au premier plan est rugueuse, un glacier en arrière-plan.
            Mots-clés : montagne, glacier, pierres empilées, randonnée, ciel nuageux
            """));
        db.UpsertPhoto(Photo("/p/falaise.jpg", """
            Un grimpeur en silhouette sur une falaise, la roche en premier plan est sombre et détaillée sous un ciel lumineux.
            Mots-clés : grimpeur, falaise, ciel, nuages, roche, aventure
            """));
        db.UpsertPhoto(Photo("/p/visage.jpg", """
            Portrait d'une femme d'âge mûr aux cheveux gris ondulés, regardant l'objectif. L'éclairage met en valeur les traits de son visage.
            Mots-clés : portrait, femme, cheveux gris, studio, fond noir
            """));
        db.UpsertPhoto(Photo("/p/nuit.jpg", "Une femme marche dans une rue la nuit sous la pluie.\nMots-clés : femme, nuit, pluie, rue"));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);

        var hits = await SemanticSearch.SearchAsync(db, embedder, query, 10, ct);

        Assert.Equal(expected, db.GetById(hits[0].PhotoId)!.Path);
        if (query == "une femme nu")
        {
            // « nuit » ne doit pas passer pour « nue » dans l'expression « femme nue ».
            Assert.DoesNotContain(hits, h => h.PhraseMatch && db.GetById(h.PhotoId)!.Path == "/p/nuit.jpg");
        }
    }

    [Fact]
    public void Keyword_forms_match_gender_and_plural_but_not_other_words()
    {
        Assert.Equal("nu", FrenchStopWords.Stem("nues"));
        Assert.Contains("nue", FrenchStopWords.Forms("nu"));
        Assert.Contains("nus", FrenchStopWords.Forms("nue"));
        Assert.DoesNotContain("nuit", FrenchStopWords.Forms("nu"));
        Assert.Equal("femme nue, cheveux roux", SemanticText.KeywordsOf("Une peinture.\nMots-clés : femme nue, cheveux roux"));
        Assert.Null(SemanticText.KeywordsOf("Sans ligne de mots-clés."));
    }

    [Fact]
    public async Task Ai_reranking_keeps_only_relevant_candidates_in_the_model_order()
    {
        var vision = new ScriptedVision("<think>La 2 est un tableau de nu…</think> Réponse : [2, 9, 2]");
        var ids = await AiReranker.RerankAsync(vision, "une femme nue", [(10, "yoga"), (20, "femme nue"), (30, "chien")],
            TestContext.Current.CancellationToken);

        Assert.Equal([20L], ids); // 9 hors liste et doublon ignorés
        Assert.Contains("« une femme nue »", vision.LastPrompt);
        Assert.Contains("[3] chien", vision.LastPrompt);
        Assert.Throws<InvalidOperationException>(() => AiReranker.ParseAnswer("Je ne sais pas.", 3));
    }

    [Fact]
    public void Multilingual_hint_for_embedding_models()
    {
        Assert.True(EmbeddingServerProbe.LooksMultilingual("bge-m3:latest"));
        Assert.True(EmbeddingServerProbe.LooksMultilingual("text-embedding-multilingual-e5-large"));
        Assert.False(EmbeddingServerProbe.LooksMultilingual("text-embedding-nomic-embed-text-v1.5"));
    }

    private sealed class ScriptedVision(string answer) : IVisionClient
    {
        public string LastPrompt { get; private set; } = string.Empty;

        public Task<string> ChatAsync(Imaging.PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
        {
            Assert.Null(image);
            LastPrompt = turns[^1].Content;
            return Task.FromResult(answer);
        }
    }

    [Fact]
    public void Request_wording_is_removed_and_expressions_kept_whole()
    {
        Assert.Equal("visage en gros plan", FrenchStopWords.StripRequest("cherche visage en gros plan"));
        Assert.Equal("femme aux cheveux roux", FrenchStopWords.StripRequest("Je cherche une photo de femme aux cheveux roux"));
        Assert.Equal("chien sur la plage", FrenchStopWords.StripRequest("montre-moi des images avec chien sur la plage"));
        Assert.Equal("cherche", FrenchStopWords.StripRequest("cherche")); // jamais vide

        var (expressions, words, synonyms) = FrenchLexicon.Terms("visage en gros plan");
        Assert.Equal(["gros plan"], expressions);
        Assert.Equal(["visage"], words); // « plan » n'est pas cherché seul
        Assert.Contains("portrait", synonyms);
    }

    [Fact]
    public async Task Relevance_follows_the_displayed_order()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Photo("/p/1.jpg", "Portrait en gros plan d'un visage d'homme."));
        db.UpsertPhoto(Photo("/p/2.jpg", "Un visage dans la foule."));
        db.UpsertPhoto(Photo("/p/3.jpg", "Une montagne au premier plan."));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);

        var hits = await SemanticSearch.SearchAsync(db, embedder, "visage en gros plan", 10, ct);

        Assert.Equal(100, hits[0].Relevance);
        Assert.Equal(hits.Select(h => h.Relevance).OrderDescending(), hits.Select(h => h.Relevance));
    }

    /// <summary>
    /// Cas réel : « cherche visage en gros plan » plaçait en tête une danseuse en plan large dont la description dit
    /// seulement « son visage est détendu ». Une photo qui remplit les deux critères (visage ET gros plan) doit passer devant.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Photos_meeting_every_criterion_come_first(bool withEmbeddings)
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Photo("/p/danseuse.jpg", """
            Une danseuse en robe ample tourbillonne dans une grande salle à structure en bois. Son visage est détendu, les yeux fermés.
            En arrière-plan, une autre personne est assise sur un tabouret. Mots-clés : danse, robe, mouvement, studio, noir et blanc
            """));
        db.UpsertPhoto(Photo("/p/tatouages.jpg", """
            Une femme vue de profil, tatouages sur les bras et le dos, devant un mur bleu. Son visage est tourné vers le mur.
            Mots-clés : femme, tatouages, profil, bleu
            """));
        db.UpsertPhoto(Photo("/p/portrait.jpg", """
            Portrait en plan serré d'un homme âgé : le visage occupe tout le cadre, rides et barbe blanche très détaillées.
            Mots-clés : portrait, gros plan, visage, homme âgé, barbe
            """));
        var embedder = new BagOfWordsEmbedder();
        var ct = TestContext.Current.CancellationToken;
        if (withEmbeddings) await EmbeddingIndexer.UpdateAsync(db, embedder, null, ct);

        var hits = await SemanticSearch.SearchAsync(db, withEmbeddings ? embedder : null, "cherche visage en gros plan", 10, ct);

        Assert.Equal("/p/portrait.jpg", db.GetById(hits[0].PhotoId)!.Path);
        if (!withEmbeddings)
        {
            // Mots-clés seuls : les photos qui n'ont que « visage » ne sont pas proposées.
            Assert.Single(hits);
        }
    }

    [Fact]
    public void Description_prompt_asks_for_the_framing()
    {
        Assert.Contains("gros plan", Vision.PromptBuilder.Build("fr"));
        Assert.Contains("close-up", Vision.PromptBuilder.Build("en"));
    }
}
