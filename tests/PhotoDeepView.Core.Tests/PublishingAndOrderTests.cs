using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Publishing;
using PhotoDeepView.Core.Series;
using PhotoDeepView.Core.Similarity;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>v1.7 : textes de publication et ordre d'exposition.</summary>
public class PublishingAndOrderTests
{
    private sealed class ScriptedVision(string answer) : IVisionClient
    {
        public List<(PreparedImage? Image, string Prompt, ChatOptions? Options)> Calls { get; } = [];

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
            ChatAsync(image, turns, null, cancellationToken);

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken = default)
        {
            Calls.Add((image, turns[^1].Content, options));
            return Task.FromResult(answer);
        }
    }

    private sealed class StubPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => true;
        public Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            Task.FromResult(new PreparedImage([1, 2, 3], "image/jpeg"));
    }

    private static long Add(PhotoDatabase db, string path, string? description = null) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = description,
            Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });

    [Fact]
    public async Task Publishing_texts_are_written_by_the_model_from_the_image_and_what_is_known()
    {
        var vision = new ScriptedVision("""
            <think>réflexion</think>
            Voici : {"legende": "Les vignes de Lavaux au coucher du soleil.", "reseaux": "Fin de journée dans les vignes.\n#lavaux #suisse",
            "alt": "Image de rangées de vignes en terrasses au-dessus d'un lac, sous un ciel orangé #lavaux"}
            """);
        var photo = new PhotoRecord { Path = "/p/vignes.jpg", Sha256 = "x", Description = "Vignes en terrasses au-dessus du Léman.\nMots-clés : vigne, lac", TakenAt = new DateTimeOffset(2025, 9, 6, 19, 0, 0, TimeSpan.Zero) };
        var draft = await PublishingTextWriter.WriteAsync(vision, new StubPreparer(),
            new PublishContext(photo, ["Lavaux", "vigne"], ["Anne"]), "fr", "ton sobre, mentionner l'exposition « Terrasses »",
            TestContext.Current.CancellationToken);

        Assert.Equal("Les vignes de Lavaux au coucher du soleil.", draft.Caption);
        Assert.Contains("#lavaux", draft.Social);
        Assert.Equal("Rangées de vignes en terrasses au-dessus d'un lac, sous un ciel orangé", draft.AltText);
        var call = Assert.Single(vision.Calls);
        Assert.NotNull(call.Image);
        Assert.NotNull(call.Options?.JsonSchema);
        Assert.Contains("Vignes en terrasses", call.Prompt);
        Assert.Contains("Lavaux, vigne", call.Prompt);
        Assert.Contains("Anne", call.Prompt);
        Assert.Contains("6 septembre 2025", call.Prompt);
        Assert.Contains("exposition « Terrasses »", call.Prompt);
        Assert.Contains("en français", call.Prompt);
        Assert.Contains("en English", PublishingTextWriter.BuildPrompt(new PublishContext(photo, [], []), "en", null));

        await Assert.ThrowsAsync<InvalidDataException>(() => PublishingTextWriter.WriteAsync(new ScriptedVision("je ne sais pas"),
            new StubPreparer(), new PublishContext(photo, [], []), "fr", null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Alt_text_is_short_and_plain()
    {
        var alt = PublishingTextWriter.CleanAlt("photo of " + string.Join(" ", Enumerable.Repeat("a small boat on a calm lake", 20)));
        Assert.StartsWith("A small boat", alt);
        Assert.True(alt.Length <= PublishingTextWriter.AltTextMaxLength + 1);
        Assert.EndsWith("…", alt);
        Assert.Equal("Un chat", PublishingTextWriter.CleanAlt("Photographie d'un chat #chat"));
    }

    [Fact]
    public async Task Publishing_texts_are_saved_per_language_and_exported()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, Path.Combine(tmp.Path, "a.jpg"), "Un lac.");
        db.SavePublishText(id, PublishKinds.AltText, "fr", "  Un lac entre des montagnes. ", "qwen");
        db.SavePublishText(id, PublishKinds.AltText, "EN", "A lake between mountains.", "qwen");
        db.SavePublishText(id, PublishKinds.Caption, "fr", "Le lac.", null);
        db.SavePublishText(id, PublishKinds.Caption, "fr", "Le lac, le matin.", null);
        Assert.Throws<ArgumentOutOfRangeException>(() => db.SavePublishText(id, "titre", "fr", "x", null));

        var texts = db.GetPublishTexts(id);
        Assert.Equal(3, texts.Count);
        Assert.Equal("Le lac, le matin.", texts.Single(t => t.Kind == PublishKinds.Caption).Text);
        Assert.Equal("Un lac entre des montagnes.", texts.Single(t => t.Kind == PublishKinds.AltText && t.Language == "fr").Text);
        Assert.Equal(1, db.CountPhotosWithPublishTexts());

        var item = Assert.Single(ExportItem.Collect(db, [id]));
        using (Localization.L.Use("en"))
        {
            Assert.Equal("A lake between mountains.", ExportFields.All.Single(f => f.Key == "pub-alt").Value(item));
        }
        using (Localization.L.Use("fr"))
        {
            Assert.Equal("Un lac entre des montagnes.", ExportFields.All.Single(f => f.Key == "pub-alt").Value(item));
            Assert.Equal("Le lac, le matin.", ExportFields.All.Single(f => f.Key == "pub-caption").Value(item));
            Assert.Equal(string.Empty, ExportFields.All.Single(f => f.Key == "pub-social").Value(item));
        }

        db.SavePublishText(id, PublishKinds.Caption, "fr", "   ", null);
        Assert.DoesNotContain(db.GetPublishTexts(id), t => t.Kind == PublishKinds.Caption);
        db.DeletePhotos([id]);
        Assert.Equal(0, db.CountPhotosWithPublishTexts());
        await Task.CompletedTask;
    }

    private static OrderPhoto Photo(long id, float[]? signature = null, string? description = null) =>
        new(id, $"p{id}.jpg", description ?? $"Photo {id}.\nMots-clés : a, b", [], signature, null);

    [Fact]
    public async Task The_model_proposes_an_order_that_always_keeps_every_photo_once()
    {
        var photos = Enumerable.Range(1, 5).Select(i => Photo(i * 10)).ToList();
        var vision = new ScriptedVision("""{"ordre": [3, "5", 3, 9, 1], "explication": "On part du lac, on finit en montagne."}""");
        var proposal = await ExhibitionOrder.AskAsync(vision, photos, "fr", "Mairie, 30 × 40", "commencer par le lac",
            TestContext.Current.CancellationToken);

        Assert.Equal([30L, 50, 10, 20, 40], proposal.PhotoIds);
        Assert.True(proposal.FromAi);
        Assert.Equal("On part du lac, on finit en montagne.", proposal.Explanation);
        var call = Assert.Single(vision.Calls);
        Assert.Null(call.Image);
        Assert.Contains("1. p10.jpg : Photo 10.", call.Prompt);
        Assert.DoesNotContain("Mots-clés : a, b", call.Prompt);
        Assert.Contains("Mairie, 30 × 40", call.Prompt);
        Assert.Contains("commencer par le lac", call.Prompt);

        Assert.Null(ExhibitionOrder.Parse("""{"ordre": [], "explication": ""}""", photos));
        Assert.Null(ExhibitionOrder.Parse("pas de JSON", photos));
        await Assert.ThrowsAsync<InvalidOperationException>(() => ExhibitionOrder.AskAsync(vision,
            Enumerable.Range(1, ExhibitionOrder.MaxPhotosForAi + 1).Select(i => Photo(i)).ToList(), "fr", null, null,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Visual_flow_follows_the_closest_image_and_keeps_photos_without_signature()
    {
        // Signatures d'images unies : plus la luminosité est proche, plus les photos se ressemblent.
        float[] Sig(float level)
        {
            var v = (byte)(level * 255);
            var rgb = new byte[32 * 32 * 3];
            for (var i = 0; i < rgb.Length; i += 3)
            {
                rgb[i] = v;
                rgb[i + 1] = (byte)(v / 2 + (i / 3 % 32) * 2);
                rgb[i + 2] = (byte)(255 - v);
            }
            return ImageSignature.FromRgb(rgb, 32, 32);
        }
        var photos = new List<OrderPhoto> { Photo(1, Sig(0.1f)), Photo(2, Sig(0.9f)), Photo(3), Photo(4, Sig(0.15f)), Photo(5, Sig(0.8f)) };
        var proposal = ExhibitionOrder.VisualFlow(photos);
        Assert.False(proposal.FromAi);
        Assert.Equal(1, proposal.PhotoIds[0]);
        Assert.Equal(4, proposal.PhotoIds[1]);
        Assert.Equal(3, proposal.PhotoIds[^1]);
        Assert.Equal(photos.Select(p => p.Id).Order(), proposal.PhotoIds.Order());
    }

    [Fact]
    public void Series_photos_come_with_description_keywords_and_signature_in_series_order()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "A.\nMots-clés : lac");
        var b = Add(db, "/p/b.jpg", "B.");
        db.SyncKeywords();
        var series = db.CreateSeries("Expo", [b, a]);
        var photos = db.GetOrderPhotos(series);
        Assert.Equal([b, a], photos.Select(p => p.Id));
        Assert.Equal(["lac"], photos[1].Keywords);
        Assert.Equal("b.jpg", photos[0].FileName);
    }
}
