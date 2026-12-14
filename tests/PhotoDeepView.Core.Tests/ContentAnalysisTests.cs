using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>Analyse détaillée du contenu : inventaire des éléments visibles, stockage, protection des corrections, recherche.</summary>
public class ContentAnalysisTests
{
    private const string NudeDescription =
        "Photographie artistique en noir et blanc d'une femme allongée sur un drap, la lumière rasante sculpte son corps.\n"
        + "Sujet principal : femme allongée\nMots-clés : femme, noir et blanc, lumière, drap, corps";

    private const string NudeAnswer = """
        <think>Je regarde l'image.</think>
        ```json
        {"personnes": ["Femme"], "corps": ["visage", "seins", "mains", "jambes"], "vetements": ["nu"],
         "animaux": [], "nature": "", "lieu": ["intérieur", "studio"], "inconnu": ["drap"]}
        ```
        """;

    private static PhotoRecord Photo(string path, string description) => new()
    {
        Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch,
        Description = description, Status = PhotoStatus.Described,
    };

    private sealed class PngPreparer : IImagePreparer
    {
        public int Calls { get; private set; }
        public bool CanPrepare(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

        public async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default)
        {
            Calls++;
            return new(await File.ReadAllBytesAsync(path, ct), "image/png");
        }
    }

    /// <summary>Répond un inventaire JSON à la consigne d'analyse, une description sinon ; peut agir pendant la réponse.</summary>
    private sealed class InventoryVision(string inventory, Action? duringCall = null) : IVisionClient
    {
        public List<string> Prompts { get; } = [];

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            var prompt = turns[^1].Content;
            Prompts.Add(prompt);
            if (prompt.EndsWith(ContentAnalyzer.FormatRule, StringComparison.Ordinal))
            {
                duringCall?.Invoke();
                return Task.FromResult(inventory);
            }
            return Task.FromResult("Une femme allongée.\nSujet principal : femme\nMots-clés : femme");
        }
    }

    [Fact]
    public void Parses_the_inventory_in_category_order_and_ignores_empty_categories()
    {
        var groups = ContentAnalyzer.ParseAnswer(NudeAnswer)!;

        Assert.Equal(["Personnes", "Corps", "Vêtements et accessoires", "Lieu et architecture", "Inconnu"],
            groups.Select(g => g.Category));
        Assert.Equal(["femme"], groups[0].Items);
        Assert.Contains("seins", groups[1].Items);
        Assert.Null(ContentAnalyzer.ParseAnswer("Je ne peux pas répondre."));
        Assert.Null(ContentAnalyzer.ParseAnswer("{ pas du json }"));
        Assert.Empty(ContentAnalyzer.ParseAnswer("{\"personnes\": []}")!);
    }

    [Fact]
    public void Formatted_inventory_round_trips_and_free_lines_go_to_other()
    {
        var groups = ContentAnalyzer.ParseAnswer(NudeAnswer)!;
        var text = PhotoElements.Format(groups);

        Assert.StartsWith("Personnes : femme\nCorps : visage, seins, mains, jambes", text, StringComparison.Ordinal);
        Assert.Equal(text, PhotoElements.Format(PhotoElements.Parse(text)));

        var edited = PhotoElements.Parse("Corps : visage, Visage ; mains\n\nchat noir, réverbère");
        Assert.Equal(["visage", "mains"], edited[0].Items);
        Assert.Equal("Autres", edited[1].Category);
        Assert.Equal(["chat noir", "réverbère"], edited[1].Items);
    }

    [Fact]
    public void Stored_inventory_is_protected_once_corrected_by_hand()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = db.UpsertPhoto(Photo("/p/a.jpg", "Une femme."));
        var b = db.UpsertPhoto(Photo("/p/b.jpg", "Un chat."));
        Assert.Equal([a, b], db.IdsWithoutElements());
        Assert.Same(PhotoElements.None, db.GetElements(999));

        var groups = ContentAnalyzer.ParseAnswer(NudeAnswer)!;
        Assert.True(db.SetAiElements(a, groups, "qwen3-vl", db.GetElements(a).Stamp));
        var stored = db.GetElements(a);
        Assert.Equal("qwen3-vl", stored.Model);
        Assert.NotNull(stored.AnalyzedUtc);
        Assert.False(stored.UserEdited);
        Assert.Equal([b], db.IdsWithoutElements());

        // Repère périmé : quelqu'un a écrit entre-temps.
        Assert.False(db.SetAiElements(a, [new ElementGroup("Corps", ["pieds"])], "autre", expectedStamp: null));

        db.SetElementsByUser(a, PhotoElements.Parse("Corps : visage, poitrine"));
        var edited = db.GetElements(a);
        Assert.True(edited.UserEdited);
        Assert.False(db.SetAiElements(a, groups, "qwen3-vl", edited.Stamp));
        Assert.Equal("Corps : visage, poitrine", PhotoElements.Format(db.GetElements(a).Groups));
        Assert.True(db.SetAiElements(a, groups, "qwen3-vl", edited.Stamp, overwriteUserEdited: true));
        Assert.False(db.GetElements(a).UserEdited);

        // L'inventaire fait partie du texte cherchable et des embeddings.
        Assert.Contains("Éléments visibles : femme, visage, seins", db.GetSearchText([a])[a], StringComparison.Ordinal);
        Assert.Contains("seins", db.GetSearchableTexts().Single(t => t.PhotoId == a).Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Searching_a_body_part_finds_the_photo_through_its_inventory_and_synonyms()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var nude = db.UpsertPhoto(Photo("/p/nu.jpg", NudeDescription));
        db.UpsertPhoto(Photo("/p/rue.jpg", "Une rue animée sous la pluie.\nSujet principal : rue\nMots-clés : rue, pluie, passants"));
        var ct = TestContext.Current.CancellationToken;

        // Sans inventaire, la description ne dit pas « seins » : rien.
        Assert.Empty(await SemanticSearch.SearchAsync(db, null, "seins", 10, ct));

        Assert.True(db.SetAiElements(nude, ContentAnalyzer.ParseAnswer(NudeAnswer)!, "qwen3-vl", null));
        Assert.Equal([nude], db.ElementRanking("seins"));
        Assert.Equal([nude], db.ElementRanking("poitrine")); // synonyme

        foreach (var precision in new[] { SearchPrecision.Balanced, SearchPrecision.Precise, SearchPrecision.VeryPrecise })
        {
            var hits = await SemanticSearch.SearchAsync(db, null, "photos avec des seins", 10, ct, precision: precision);
            Assert.Equal(nude, Assert.Single(hits).PhotoId);
        }
        Assert.Equal(nude, Assert.Single(await SemanticSearch.SearchAsync(db, null, "poitrine", 10, ct)).PhotoId);
    }

    [Fact]
    public async Task A_sky_seen_only_in_the_inventory_does_not_beat_photos_of_the_sky()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var sky = db.UpsertPhoto(Photo("/p/ciel.jpg", "Un ciel d'orage.\nSujet principal : ciel d'orage\nMots-clés : ciel, nuages, orage"));
        var hiker = db.UpsertPhoto(Photo("/p/rando.jpg", "Un randonneur marche sur une crête.\nSujet principal : randonneur\nMots-clés : randonneur, montagne"));
        db.SetAiElements(hiker, [new ElementGroup("Personnes", ["homme"]), new ElementGroup("Nature et ciel", ["ciel", "montagne"])], "m", null);

        var hits = await SemanticSearch.SearchAsync(db, null, "photographies du ciel", 10, TestContext.Current.CancellationToken,
            precision: SearchPrecision.VeryPrecise);

        Assert.Equal(sky, Assert.Single(hits).PhotoId);
    }

    [Fact]
    public async Task Analyzer_reports_each_outcome_and_never_overwrites_an_edit_made_during_the_answer()
    {
        using var tmp = new TempFolder();
        var png = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Photo(png, "Une femme."));
        var missing = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "absente.png"), "x"));
        var raw = db.UpsertPhoto(Photo(tmp.File("photos/b.cr3", [1, 2, 3]), "x"));
        var settings = new VisionSettings { Model = "qwen3-vl" };
        var ct = TestContext.Current.CancellationToken;

        var analyzer = new ContentAnalyzer(db, new InventoryVision(NudeAnswer), new PngPreparer(), settings);
        Assert.Equal(AnalysisOutcome.Analyzed, await analyzer.AnalyzeAsync(id, false, ct));
        Assert.Contains("seins", db.GetElements(id).AllItems);
        Assert.Equal(ContentAnalyzer.BuildPrompt(), db.GetElementsPrompt(id));
        Assert.Equal(AnalysisOutcome.FileMissing, await analyzer.AnalyzeAsync(missing, false, ct));
        Assert.Equal(AnalysisOutcome.NotConvertible, await analyzer.AnalyzeAsync(raw, false, ct));
        Assert.Equal(AnalysisOutcome.NotFound, await analyzer.AnalyzeAsync(999, false, ct));
        Assert.Equal(AnalysisOutcome.Unreadable,
            await new ContentAnalyzer(db, new InventoryVision("Désolé."), new PngPreparer(), settings).AnalyzeAsync(id, false, ct));

        db.SetElementsByUser(id, PhotoElements.Parse("Corps : mains"));
        Assert.Equal(AnalysisOutcome.SkippedUserEdited, await analyzer.AnalyzeAsync(id, false, ct));

        // Confirmation d'écrasement, mais l'utilisateur corrige encore pendant la réponse : sa correction l'emporte.
        var editing = new InventoryVision(NudeAnswer, () => db.SetElementsByUser(id, PhotoElements.Parse("Corps : visage")));
        Assert.Equal(AnalysisOutcome.SkippedUserEdited,
            await new ContentAnalyzer(db, editing, new PngPreparer(), settings).AnalyzeAsync(id, overwriteUserEdited: true, ct));
        Assert.Equal("Corps : visage", PhotoElements.Format(db.GetElements(id).Groups));
    }

    [Fact]
    public async Task Indexing_can_analyze_content_with_the_image_already_prepared()
    {
        using var tmp = new TempFolder();
        var png = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new InventoryVision(NudeAnswer);
        var preparer = new PngPreparer();
        var ct = TestContext.Current.CancellationToken;

        var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), preparer, vision,
            new VisionSettings { Model = "qwen3-vl" }, null) { AnalyzeContent = true };
        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);

        var photo = db.GetByPath(png)!;
        Assert.Equal(2, vision.Prompts.Count); // description, puis inventaire
        Assert.Equal(1, preparer.Calls);       // une seule préparation de l'image
        Assert.Contains("seins", db.GetElements(photo.Id).AllItems);

        // Deuxième passage : déjà décrite et analysée, rien n'est redemandé au modèle.
        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);
        Assert.Equal(2, vision.Prompts.Count);

        // Sans l'option, l'indexation ne fait pas l'analyse.
        var other = tmp.File("photos2/b.png", TempFolder.TinyPng.Concat(new byte[] { 7 }).ToArray());
        var plain = new InventoryVision(NudeAnswer);
        await new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new PngPreparer(), plain,
            new VisionSettings(), null).RunAsync(Path.Combine(tmp.Path, "photos2"), null, ct);
        Assert.Single(plain.Prompts);
        Assert.Null(db.GetElements(db.GetByPath(other)!.Id).AnalyzedUtc);
    }

    [Fact]
    public void A_truncated_or_repetitive_answer_is_still_read_and_capped()
    {
        // Réponse coupée par la longueur maximale, au milieu d'une liste et d'un mot.
        var cut = ContentAnalyzer.ParseAnswer("""{"personnes": ["femme"], "corps": ["visage", "yeux", "Yeux", "bouche", "chev""")!;
        Assert.Equal(["Personnes", "Corps"], cut.Select(g => g.Category));
        Assert.Equal(["visage", "yeux", "bouche"], cut[1].Items);

        // Modèle parti en boucle : la même liste répétée des centaines de fois.
        var loop = "{\"corps\": [" + string.Join(", ", Enumerable.Repeat("\"mains\", \"bras\", \"dos\"", 300)) + "]}";
        Assert.Equal(["mains", "bras", "dos"], ContentAnalyzer.ParseAnswer(loop)!.Single().Items);
        var many = "{\"objets\": [" + string.Join(", ", Enumerable.Range(1, 50).Select(n => $"\"objet {n}\"")) + "]}";
        Assert.Equal(ContentAnalyzer.MaxItemsPerCategory, ContentAnalyzer.ParseAnswer(many)!.Single().Items.Count);

        Assert.Null(ContentAnalyzer.ParseAnswer("{ rien d'utile"));
    }

    [Fact]
    public async Task A_custom_analysis_prompt_is_sent_with_the_imposed_format_and_saved()
    {
        using var tmp = new TempFolder();
        var png = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Photo(png, "Une femme."));
        var vision = new InventoryVision(NudeAnswer);
        var settings = new VisionSettings { Model = "qwen3-vl", ElementsPrompt = "  Inventaire de nus artistiques : nomme tout.  " };

        Assert.Equal(AnalysisOutcome.Analyzed,
            await new ContentAnalyzer(db, vision, new PngPreparer(), settings).AnalyzeAsync(id, false, TestContext.Current.CancellationToken));
        var sent = vision.Prompts.Single();
        // La consigne de l'utilisateur, puis le format imposé par le programme : les clés restent lisibles.
        Assert.StartsWith("Inventaire de nus artistiques : nomme tout.", sent, StringComparison.Ordinal);
        Assert.EndsWith(ContentAnalyzer.FormatRule, sent, StringComparison.Ordinal);
        Assert.All(PhotoElements.Categories, c => Assert.Contains($"\"{c.Key}\"", ContentAnalyzer.FormatRule, StringComparison.Ordinal));
        Assert.Equal(sent, db.GetElementsPrompt(id));
        Assert.Contains("seins", db.GetElements(id).AllItems);

        // Consigne vide : celle par défaut, qui demande de nommer l'anatomie sans euphémisme et le type de nu.
        Assert.StartsWith(ContentAnalyzer.DefaultPrompt, ContentAnalyzer.BuildPrompt("   "), StringComparison.Ordinal);
        foreach (var word in new[] { "seins", "tétons", "fesses", "pubis", "sexe", "nu intégral", "nu partiel", "torse", "silhouette" })
        {
            Assert.Contains(word, ContentAnalyzer.DefaultPrompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Analysis_options_keep_the_answer_short_and_structured()
    {
        var o = ContentAnalyzer.Options;
        Assert.InRange(o.MaxTokens!.Value, 400, 1000);
        Assert.True(o.Temperature <= 0.2);
        Assert.True(o.RepeatPenalty > 1);
        var properties = o.JsonSchema!["properties"]!.AsObject();
        Assert.Equal(PhotoElements.Categories.Select(c => c.Key), properties.Select(p => p.Key));
        Assert.Equal(ContentAnalyzer.MaxItemsPerCategory, (int)properties["corps"]!["maxItems"]!);
        Assert.Contains("une seule fois", ContentAnalyzer.BuildPrompt(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unreadable_answer_marks_the_photo_as_failed_so_the_whole_base_run_skips_it()
    {
        using var tmp = new TempFolder();
        var png = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Photo(png, "Une femme."));
        var settings = new VisionSettings { Model = "qwen3-vl" };
        var ct = TestContext.Current.CancellationToken;

        var outcome = await new ContentAnalyzer(db, new InventoryVision("Je vois une femme, des mains, des mains, des mains"),
            new PngPreparer(), settings).AnalyzeAsync(id, false, ct);

        Assert.Equal(AnalysisOutcome.Unreadable, outcome);
        Assert.NotNull(db.GetElements(id).Error);
        Assert.Empty(db.IdsWithoutElements());                    // « toute la base » ne la reprend pas en boucle
        Assert.Equal([id], db.IdsWithoutElements(includeFailed: true));

        // Réessayée à la main (clic droit), une analyse réussie efface l'échec.
        Assert.Equal(AnalysisOutcome.Analyzed,
            await new ContentAnalyzer(db, new InventoryVision(NudeAnswer), new PngPreparer(), settings).AnalyzeAsync(id, false, ct));
        Assert.Null(db.GetElements(id).Error);
    }

    [Fact]
    public void Image_size_sent_to_the_model_is_bounded()
    {
        Assert.Equal(1536, new VisionSettings().EffectiveImageMaxSide);
        Assert.Equal(1536, new VisionSettings { ImageMaxSide = 0 }.EffectiveImageMaxSide);
        Assert.Equal(512, new VisionSettings { ImageMaxSide = 100 }.EffectiveImageMaxSide);
        Assert.Equal(4096, new VisionSettings { ImageMaxSide = 10000 }.EffectiveImageMaxSide);
        Assert.Equal(2048, new VisionSettings { ImageMaxSide = 2048 }.EffectiveImageMaxSide);
    }
}
