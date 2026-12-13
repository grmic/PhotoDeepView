using System.Text;
using ImageMagick;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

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
        CsvExporter.Write(stream, items, ["name", "path", "date", "camera", "gps", "color", "description", "unknown", "name"]);
        var bytes = stream.ToArray();
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]); // BOM : accents lus par Excel
        var text = Encoding.UTF8.GetString(bytes[3..]);
        Assert.StartsWith("Nom du fichier;Chemin complet;Date de prise de vue;Appareil;Position GPS;Rendu;Description\r\n", text);
        Assert.Contains("\"Une femme dit « bonjour ; salut »\nsur la plage.\"", text);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\"", text); // pas de formule exécutée par le tableur
        Assert.Contains("été.jpg;/p/été.jpg;2026-07-14 18:30;X-T5;;noir et blanc;", text);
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
        const string described = "Sujet principal : femme endormie\r\nPlan rapproché d'une femme.\n\nMots-clés : femme, grotte.";
        Assert.Equal("Plan rapproché d'une femme.", ExportFields.Description(described));
        Assert.Equal("femme endormie", ExportFields.Line(described, "Sujet principal"));
        Assert.Equal("femme, grotte", ExportFields.Line(described, "Mots-clés"));
        Assert.Equal(string.Empty, ExportFields.Description(null));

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

    [Fact]
    public void Chosen_attributes_come_from_the_record_lightroom_metadata_and_chat()
    {
        Assert.Equal(ExportFields.Default, ExportFields.Resolve(null).Select(f => f.Key));
        Assert.Equal(ExportFields.Default, ExportFields.Resolve(["inconnu"]).Select(f => f.Key));
        Assert.Equal(["lens", "name"], ExportFields.Resolve(["lens", "x", "name", "lens"]).Select(f => f.Key));
        Assert.All(ExportFields.Presets.SelectMany(p => p.Keys), k => Assert.NotNull(ExportFields.Find(k)));
        Assert.Equal(ExportFields.All.Count, ExportFields.All.Select(f => f.Key).Distinct().Count());

        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, "/p/plage.nef", "Sujet principal : surfeur\nUn surfeur sur une vague.\nMots-clés : surf, vague, océan.");
        db.ReplaceLightroomRefs(id, [new Models.LightroomReference("/lr/Voyages.lrcat", "/Volumes/Photos/2026/plage.nef", 7)
            { Match = Models.LightroomMatch.NameAndDate }]);
        db.ReplaceMetadata(id, [new Models.MetadataEntry("Exif SubIFD", "Lens Model", "XF 16-55mm"), new Models.MetadataEntry("Exif SubIFD", "F-Number", "f/2.8"),
            new Models.MetadataEntry("Exif IFD0", "Rating", "4")]);
        db.AddAnnotation(id, "Lieu probable", "Où est-ce ?", "Probablement Biarritz.", "qwen3-vl");
        var bare = Add(db, "/p/vide.jpg");

        var items = ExportItem.Collect(db, [id, bare], "Été");
        string V(string key, int n = 0) => ExportFields.Find(key)!.Value(items[n]);
        Assert.Equal("/lr/Voyages.lrcat", V("lr-catalog"));
        Assert.Equal("/Volumes/Photos/2026/plage.nef", V("lr-location"));
        Assert.StartsWith("même nom et même date", V("lr-match"));
        Assert.Equal("XF 16-55mm", V("lens"));
        Assert.Equal("f/2.8", V("aperture"));
        Assert.Equal("★★★★☆", V("rating"));
        Assert.Equal("surfeur", V("subject"));
        Assert.Equal("surf, vague, océan", V("keywords"));
        Assert.Equal("Un surfeur sur une vague.", V("description"));
        Assert.StartsWith("Lieu probable (qwen3-vl, ", V("chat"));
        Assert.EndsWith(") : Probablement Biarritz.", V("chat"));
        Assert.Equal("Été", V("collection"));
        Assert.Equal(Path.GetDirectoryName("/p/plage.nef"), V("folder"));

        // Un attribut vide n'est pas affiché.
        var fields = ExportFields.Resolve(["name", "lr-location", "chat", "lens"]);
        Assert.Equal(["name"], ExportFields.Values(items[1], fields).Select(v => v.Field.Key));
        Assert.Equal(4, ExportFields.Values(items[0], fields).Count());
    }

    [Fact]
    public async Task Html_site_is_self_contained_escaped_and_never_overwrites()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var path = Path.Combine(tmp.Path, $"photo{i}.jpg");
            using (var image = new MagickImage(MagickColors.Teal, 2400, 1600) { Format = MagickFormat.Jpeg }) image.Write(path);
            ids.Add(Add(db, path, i == 0 ? "Un <script>alert(1)</script> & « été »" : "Une photo."));
        }
        ids.Add(Add(db, Path.Combine(tmp.Path, "disparue.jpg"), "Fichier supprimé."));
        db.ReplaceLightroomRefs(ids[1], [new Models.LightroomReference("/lr/a.lrcat", "/Volumes/X/photo1.jpg", 3)]);
        var output = Path.Combine(tmp.Path, "export");
        Directory.CreateDirectory(output);
        var options = new HtmlExportOptions { Title = "Été: 2026", Fields = ["name", "date", "description", "lr-location"] };
        var ct = TestContext.Current.CancellationToken;
        var done = 0;

        var index = await HtmlExporter.CreateAsync(output, ExportItem.Collect(db, ids), options, new Progress<int>(n => done = n), ct);
        var again = await HtmlExporter.CreateAsync(output, ExportItem.Collect(db, ids), options, null, ct);

        var root = Path.GetDirectoryName(index)!;
        Assert.Equal("Été_ 2026", Path.GetFileName(root));
        Assert.Equal("Été_ 2026 (2)", Path.GetFileName(Path.GetDirectoryName(again)));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(root, "vignettes")).Length); // la photo disparue n'a pas d'image
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "photos")).Length);
        using (var large = new MagickImage(Path.Combine(root, "images", "0001.jpg"))) Assert.Equal(1600u, large.Width);
        using (var thumb = new MagickImage(Path.Combine(root, "vignettes", "0001.jpg"))) Assert.Equal(480u, thumb.Width);

        var html = await File.ReadAllTextAsync(index, ct);
        var page1 = await File.ReadAllTextAsync(Path.Combine(root, "photos", "0001.html"), ct);
        var page2 = await File.ReadAllTextAsync(Path.Combine(root, "photos", "0002.html"), ct);
        var page4 = await File.ReadAllTextAsync(Path.Combine(root, "photos", "0004.html"), ct);
        Assert.Contains("Content-Security-Policy", html);
        Assert.Contains("id=\"q\"", html);
        Assert.DoesNotContain("<script>alert", html + page1);
        Assert.Contains("Un &lt;script&gt;alert(1)&lt;/script&gt; &amp; « été »", page1);
        Assert.Contains("Emplacement dans Lightroom", page2);
        Assert.Contains("/Volumes/X/photo1.jpg", page2);
        Assert.DoesNotContain("Emplacement dans Lightroom", page1); // vide : pas affiché
        Assert.Contains("aperçu indisponible", page4);
        Assert.Contains("href=\"0003.html\"", page4);
        foreach (var file in Directory.GetFiles(root, "*.html", SearchOption.AllDirectories))
        {
            var text = await File.ReadAllTextAsync(file, ct);
            Assert.DoesNotMatch("(src|href)=\"(https?:)?//", text); // aucune ressource externe
        }
    }

    [Fact]
    public async Task Contact_sheet_and_csv_follow_the_chosen_attributes()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var path = Path.Combine(tmp.Path, "a.jpg");
        using (var image = new MagickImage(MagickColors.Orange, 300, 200) { Format = MagickFormat.Jpeg }) image.Write(path);
        var id = Add(db, path, "Une photo.");
        db.ReplaceLightroomRefs(id, [new Models.LightroomReference("/lr/a.lrcat", "/Volumes/X/a.jpg", 1)]);
        db.AddAnnotation(id, "Note", "?", new string('x', 600), "m");
        var items = ExportItem.Collect(db, [id]);
        var ct = TestContext.Current.CancellationToken;

        var pdf = Path.Combine(tmp.Path, "lr.pdf");
        await ContactSheet.CreateAsync(pdf, items, new ContactSheetOptions
        {
            Fields = ExportFields.Presets.First(p => p.Name == "Lightroom").Keys.Append("chat").ToList(),
            Description = ContactSheetDescription.Short,
        }, null, ct);
        Assert.Equal("%PDF", Encoding.ASCII.GetString((await File.ReadAllBytesAsync(pdf, ct))[..4]));

        using var stream = new MemoryStream();
        CsvExporter.Write(stream, items);
        var text = Encoding.UTF8.GetString(stream.ToArray()[3..]);
        Assert.StartsWith("Nom du fichier;Date de prise de vue;Personnes;Description;Mots-clés\r\n", text);
    }

    [Fact]
    public async Task Export_runs_while_indexing_waits_for_the_model()
    {
        using var tmp = new TempFolder();
        var dbPath = Path.Combine(tmp.Path, "pdv.db");
        using var db = new PhotoDatabase(dbPath);
        var ids = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var path = Path.Combine(tmp.Path, $"deja{i}.jpg");
            using (var image = new MagickImage(MagickColors.Orange, 200, 150) { Format = MagickFormat.Jpeg }) image.Write(path);
            ids.Add(Add(db, path, "Déjà indexée."));
        }
        tmp.File("photos/a.png", TempFolder.TinyPng);
        tmp.File("photos/b.png", TempFolder.TinyPng.Concat(new byte[] { 1 }).ToArray());
        var vision = new BlockingVision();
        var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new PngPreparer(), vision,
            new VisionSettings(), null);
        var ct = TestContext.Current.CancellationToken;
        var indexing = pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);

        // L'indexation attend le modèle : l'export, sur sa propre connexion, ne doit pas l'attendre.
        await vision.Called.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        using (var exportDb = new PhotoDatabase(dbPath))
        {
            var items = ExportItem.Collect(exportDb, ids);
            Assert.Equal(3, items.Count);
            using (var stream = new MemoryStream()) CsvExporter.Write(stream, items);
            var pdf = Path.Combine(tmp.Path, "planche.pdf");
            await ContactSheet.CreateAsync(pdf, items, new ContactSheetOptions { Title = "Pendant l'indexation" }, null, ct)
                .WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.True(File.Exists(pdf));
            var copy = await PhotoCopier.CopyAsync(items.Select(i => i.Photo.Path).ToList(), Path.Combine(tmp.Path, "copie"), false, null, ct)
                .WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.Equal(3, copy.Copied);
        }
        Assert.False(indexing.IsCompleted); // tout s'est fait pendant que l'indexation était en cours

        vision.Release.SetResult();
        await indexing.WaitAsync(TimeSpan.FromSeconds(30), ct);
        Assert.Equal(5, db.Search(string.Empty).Count);
    }

    private sealed class BlockingVision : Vision.IVisionClient
    {
        public TaskCompletionSource Called { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<string> ChatAsync(Imaging.PreparedImage? image, IReadOnlyList<Vision.ChatTurn> turns, CancellationToken ct = default)
        {
            Called.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return "Une photo.";
        }
    }

    private sealed class PngPreparer : Imaging.IImagePreparer
    {
        public bool CanPrepare(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        public async Task<Imaging.PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            new(await File.ReadAllBytesAsync(path, ct), "image/png");
    }
}
