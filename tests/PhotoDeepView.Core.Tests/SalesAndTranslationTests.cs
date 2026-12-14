using System.Globalization;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Sales;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Translation;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>v1.9 : tirages et ventes, descriptions en plusieurs langues.</summary>
public class SalesAndTranslationTests
{
    private sealed class ScriptedVision(string answer) : IVisionClient
    {
        public List<(PreparedImage? Image, string Prompt)> Calls { get; } = [];

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default)
        {
            Calls.Add((image, turns[^1].Content));
            return Task.FromResult(answer);
        }
    }

    private static long Add(PhotoDatabase db, string path, string? description = null) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = description,
            Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });

    [Fact]
    public void Prints_and_sales_are_saved_edited_summed_and_exported()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Un lac.");
        var b = Add(db, "/p/b.jpg");
        var print = db.SavePrintRecord(new PrintRecord { PhotoId = a, Kind = PrintKind.Print, Date = new DateOnly(2024, 5, 2), Format = "30 × 40 cm", Support = "Photo Rag", Quantity = 3 });
        var sale = db.SavePrintRecord(new PrintRecord
        {
            PhotoId = a, Kind = PrintKind.Sale, Date = new DateOnly(2025, 3, 14), Format = "30 × 40 cm", EditionNumber = 3, EditionSize = 10,
            Price = 450m, Currency = "chf", Client = "  A. Martin ", Place = "Galerie du Lac",
        });
        db.SavePrintRecord(new PrintRecord { PhotoId = b, Kind = PrintKind.Sale, Date = new DateOnly(2025, 6, 1), Price = 120.5m, Currency = "EUR" });
        db.SavePrintRecord(new PrintRecord { PhotoId = b, Kind = PrintKind.Sale, Date = new DateOnly(2024, 1, 1), Price = 80m, Currency = "CHF" });
        Assert.Throws<ArgumentException>(() => db.SavePrintRecord(new PrintRecord { PhotoId = a, Quantity = 0 }));
        Assert.Throws<ArgumentException>(() => db.SavePrintRecord(new PrintRecord { PhotoId = a, Price = -1 }));

        var records = db.GetPrintRecords(a);
        Assert.Equal([sale, print], records.Select(r => r.Id));
        Assert.Equal("CHF", records[0].Currency);
        Assert.Equal("A. Martin", records[0].Client);
        Assert.Equal("3/10", records[0].EditionLabel);
        Assert.Equal("Vente · 2025-03-14 · 30 × 40 cm · 3/10 · 450 CHF · Galerie du Lac · A. Martin", records[0].Summary(CultureInfo.GetCultureInfo("fr")));

        db.SavePrintRecord(records[0] with { Price = 500m });
        Assert.Equal(500m, db.GetPrintRecords(a)[0].Price);

        var summary = SalesSummary.From(db.GetPrintRecords());
        Assert.Equal(3, summary.Prints);
        Assert.Equal(3, summary.Sales);
        Assert.Equal(2, summary.PhotosSold);
        Assert.Equal(580m, summary.RevenueByCurrency["CHF"]);
        Assert.Equal(120.5m, summary.RevenueByCurrency["EUR"]);
        Assert.Equal([2025, 2024], summary.ByYear.Select(y => y.Year));
        Assert.Equal(500m, summary.ByYear[0].Revenue["CHF"]);
        Assert.Contains("Galerie du Lac", db.GetPrintFieldValues("place"));
        Assert.Throws<ArgumentOutOfRangeException>(() => db.GetPrintFieldValues("note; DROP TABLE photos"));

        using (Localization.L.Use("fr"))
        {
            var item = ExportItem.Collect(db, [a]).Single();
            var prints = ExportFields.All.Single(f => f.Key == "prints").Value(item);
            Assert.Contains("Galerie du Lac", prints);
            // Confidentialité : ni prix ni acheteur dans l'attribut ordinaire, seulement dans celui à cocher exprès.
            Assert.DoesNotContain("500", prints);
            Assert.DoesNotContain("Martin", prints);
            var privateValue = ExportFields.All.Single(f => f.Key == "prints-private").Value(item);
            Assert.Contains("500 CHF", privateValue);
            Assert.Contains("A. Martin", privateValue);
            Assert.DoesNotContain("Tirage", privateValue);
        }

        // Le préréglage « Complet » n'exporte pas le suivi des tirages et ventes.
        var complete = ExportFields.Presets.Single(p => p.Name == "Complet").Keys;
        Assert.DoesNotContain("prints", complete);
        Assert.DoesNotContain("prints-private", complete);
        Assert.DoesNotContain("path", complete);
        Assert.Contains("description", complete);

        db.DeletePrintRecord(print);
        Assert.Single(db.GetPrintRecords(a));
        db.DeletePhotos([a]);
        Assert.Equal(2, db.GetPrintRecords().Count);
    }

    [Fact]
    public void Limited_editions_are_checked()
    {
        PrintRecord Sale(int no, int size = 3, string format = "A3") => new() { Kind = PrintKind.Sale, EditionNumber = no, EditionSize = size, Format = format };
        Assert.Empty(EditionCheck.Warnings([Sale(1), Sale(2)]));
        Assert.Contains(EditionCheck.Warnings([Sale(1), Sale(1)]), w => w.Contains("1/3", StringComparison.Ordinal));
        Assert.Contains(EditionCheck.Warnings([Sale(4)]), w => w.Contains("4/3", StringComparison.Ordinal));
        using (Localization.L.Use("fr"))
        {
            Assert.Contains(EditionCheck.Warnings([Sale(1), Sale(2), Sale(3)]), w => w.StartsWith("Édition épuisée : 3 sur 3", StringComparison.Ordinal));
        }
        Assert.Empty(EditionCheck.Warnings([Sale(1), Sale(1, format: "A2")]));   // deux formats, deux éditions
    }

    [Fact]
    public async Task Descriptions_are_translated_by_the_model_and_kept_up_to_date()
    {
        var vision = new ScriptedVision("<think>…</think>Translation: \"A lake at dawn.\nKeywords: lake, dawn\"");
        var text = await DescriptionTranslator.TranslateAsync(vision, "Un lac à l'aube.\nMots-clés : lac, aube", "en", TestContext.Current.CancellationToken);
        Assert.Equal("A lake at dawn.\nKeywords: lake, dawn", text);
        var call = Assert.Single(vision.Calls);
        Assert.Null(call.Image);
        Assert.Contains("into English", call.Prompt);
        Assert.Contains("Mots-clés : lac, aube", call.Prompt);
        Assert.Contains("into German", DescriptionTranslator.BuildPrompt("x", "de"));
        Assert.Contains("into French", DescriptionTranslator.BuildPrompt("x", "fr"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DescriptionTranslator.TranslateAsync(vision, " ", "en", TestContext.Current.CancellationToken));

        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Un lac à l'aube.\nMots-clés : lac, aube");
        var b = Add(db, "/p/b.jpg", "Une forêt.");
        var c = Add(db, "/p/c.jpg");
        Assert.Equal([a, b], db.PhotosToTranslate("en"));
        Assert.Equal([b], db.PhotosToTranslate("en", [b, c]));

        db.SaveTranslation(a, "EN", text, DescriptionTranslator.Hash(db.GetById(a)!.Description), "qwen", userEdited: false);
        Assert.Equal([b], db.PhotosToTranslate("en"));
        Assert.Equal("en", db.GetTranslations(a).Single().Language);
        Assert.Equal(1, db.CountTranslations("en"));
        // Recherche dans les traductions.
        Assert.Contains(db.Search("dawn"), p => p.Id == a);

        // La description change : la traduction est à refaire, sauf si elle a été corrigée à la main.
        db.UpdateByUser(a, "Un lac au lever du jour.", null, null, null, null, ColorMode.Unknown);
        Assert.Equal([a, b], db.PhotosToTranslate("en"));
        db.SaveTranslation(a, "en", "A lake (edited).", "old", null, userEdited: true);
        Assert.Equal([b], db.PhotosToTranslate("en"));
        Assert.Equal([a, b], db.PhotosToTranslate("en", includeEdited: true));

        using (Localization.L.Use("fr"))
        {
            Assert.Contains("[en] A lake (edited).", ExportFields.All.Single(f => f.Key == "translations").Value(ExportItem.Collect(db, [a]).Single()));
        }
        db.SaveTranslation(a, "en", " ", "x", null, false);
        Assert.Empty(db.GetTranslations(a));
    }
}
