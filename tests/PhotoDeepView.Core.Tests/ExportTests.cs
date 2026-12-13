using System.Text;
using ImageMagick;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>v0.6 : export CSV, planche-contact PDF, copie des photos.</summary>
public class ExportTests
{
    private static long Add(PhotoDatabase db, string path, string? description = null, string sha = "x") =>
        db.UpsertPhoto(new Models.PhotoRecord
        {
            Path = path, Sha256 = sha + path, SizeBytes = 1234, ModifiedUtc = DateTimeOffset.UnixEpoch,
            TakenAt = new DateTimeOffset(2026, 7, 14, 18, 30, 0, TimeSpan.Zero), CameraModel = "X-T5", Description = description,
            ColorMode = Models.ColorMode.BlackAndWhite,
        });

    [Fact]
    public void Csv_has_one_escaped_line_per_photo_and_is_readable_by_a_french_spreadsheet()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/été.jpg", "Une femme dit « bonjour ; salut »\nsur la plage.");
        var b = Add(db, "/p/b.jpg", "=HYPERLINK(\"http://x\")");
        var items = ExportItem.Collect(db, [b, a, 999]);
        Assert.Equal(2, items.Count); // 999 n'existe pas
        Assert.Equal("b.jpg", items[0].FileName);

        using var stream = new MemoryStream();
        CsvExporter.Write(stream, items);
        var bytes = stream.ToArray();
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]); // BOM : accents lus par Excel
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.StartsWith("Fichier;Chemin;Date de prise de vue;", text);
        Assert.Contains("\"Une femme dit « bonjour ; salut »\nsur la plage.\"", text);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", text); // pas de formule exécutée par le tableur
        Assert.Contains("été.jpg;/p/été.jpg;2026-07-14 18:30;X-T5;;;noir et blanc;", text);
        Assert.Equal("-12.5", CsvExporter.Escape("-12.5")); // un nombre négatif reste un nombre
    }

    [Fact]
    public async Task Contact_sheet_is_a_pdf_even_when_a_file_is_missing()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ids = new List<long>();
        for (var i = 0; i < 14; i++)
        {
            var path = Path.Combine(tmp.Path, $"photo{i}.jpg");
            using (var image = new MagickImage(i % 2 == 0 ? MagickColors.Orange : MagickColors.SteelBlue, 300, 200) { Format = MagickFormat.Jpeg }) image.Write(path);
            ids.Add(Add(db, path, i == 0 ? new string('a', 400) : "Une photo."));
        }
        ids.Add(Add(db, Path.Combine(tmp.Path, "disparue.jpg"), "Fichier supprimé du disque."));
        var output = Path.Combine(tmp.Path, "planche.pdf");
        var done = 0;

        await ContactSheet.CreateAsync(output, ExportItem.Collect(db, ids), new ContactSheetOptions { Title = "Été 2026", Columns = 4 },
            new Progress<int>(n => done = n), TestContext.Current.CancellationToken);

        var pdf = await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.True(pdf.Length > 5000);
        Assert.Equal(2, new ContactSheetOptions { Columns = 1 }.EffectiveColumns);
        Assert.EndsWith("…", ContactSheet.Shorten(new string('a', 50) + " " + new string('b', 300)));
    }

    [Fact]
    public async Task Full_descriptions_flow_over_several_pages_without_the_subject_line()
    {
        Assert.Equal("Plan rapproché d'une femme.\nMots-clés : femme, grotte.",
            ContactSheet.DescriptionText("Sujet principal : femme endormie\r\nPlan rapproché d'une femme.\n\nMots-clés : femme, grotte."));
        Assert.Equal(string.Empty, ContactSheet.DescriptionText(null));

        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ids = new List<long>();
        var longText = "Sujet principal : danse\n" + string.Join(" ", Enumerable.Repeat("Une femme danse dans une salle lumineuse.", 120));
        for (var i = 0; i < 6; i++)
        {
            var path = Path.Combine(tmp.Path, $"p{i}.jpg");
            using (var image = new MagickImage(MagickColors.Orange, 300, 200) { Format = MagickFormat.Jpeg }) image.Write(path);
            ids.Add(Add(db, path, longText));
        }
        var output = Path.Combine(tmp.Path, "complete.pdf");
        await ContactSheet.CreateAsync(output, ExportItem.Collect(db, ids),
            new ContactSheetOptions { Title = "Atelier danse", Columns = 2, Description = ContactSheetDescription.Full },
            cancellationToken: TestContext.Current.CancellationToken);
        var pdf = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken));
        Assert.True(System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type\s*/Page\b").Count > 1); // plusieurs pages
    }

    [Fact]
    public async Task Copy_never_overwrites_and_brings_sidecars_along()
    {
        using var tmp = new TempFolder();
        var source = Path.Combine(tmp.Path, "source");
        var other = Path.Combine(tmp.Path, "autre");
        var target = Path.Combine(tmp.Path, "export");
        Directory.CreateDirectory(source);
        Directory.CreateDirectory(other);
        Directory.CreateDirectory(target);
        var raw = Path.Combine(source, "IMG_1.CR3");
        await File.WriteAllTextAsync(raw, "raw", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(source, "IMG_1.xmp"), "xmp", TestContext.Current.CancellationToken);
        var sameName = Path.Combine(other, "IMG_1.CR3");
        await File.WriteAllTextAsync(sameName, "autre raw", TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(raw, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        await File.WriteAllTextAsync(Path.Combine(target, "IMG_1.CR3"), "déjà là", TestContext.Current.CancellationToken);

        var result = await PhotoCopier.CopyAsync([raw, sameName, Path.Combine(source, "absente.jpg")], target, includeSidecars: true,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Copied);
        Assert.Equal(2, result.Renamed);
        Assert.Equal(1, result.Missing);
        Assert.Equal(1, result.Sidecars);
        Assert.Empty(result.Errors);
        Assert.Equal("déjà là", await File.ReadAllTextAsync(Path.Combine(target, "IMG_1.CR3"), TestContext.Current.CancellationToken));
        Assert.Equal("raw", await File.ReadAllTextAsync(Path.Combine(target, "IMG_1 (2).CR3"), TestContext.Current.CancellationToken));
        Assert.Equal("xmp", await File.ReadAllTextAsync(Path.Combine(target, "IMG_1 (2).xmp"), TestContext.Current.CancellationToken));
        Assert.Equal("autre raw", await File.ReadAllTextAsync(Path.Combine(target, "IMG_1 (3).CR3"), TestContext.Current.CancellationToken));
        Assert.Equal(new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc), File.GetLastWriteTimeUtc(Path.Combine(target, "IMG_1 (2).CR3")));
        Assert.True(File.Exists(raw)); // la source n'est jamais touchée
    }

    [Fact]
    public void Closing_the_database_leaves_no_wal_file()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(path))
        {
            for (var i = 0; i < 50; i++) Add(db, $"/p/{i}.jpg", new string('x', 2000));
        }
        PhotoDatabase.CloseAll(path);

        Assert.False(File.Exists(path + "-wal") && new FileInfo(path + "-wal").Length > 0);
        using var again = new PhotoDatabase(path);
        Assert.Equal(50, again.Search(string.Empty).Count);
    }
}
