using ImageMagick;
using ImageMagick.Drawing;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Nature;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.10 : distinguer une vraie photo d'une illustration, d'un dessin, d'une capture d'écran, d'un document ou d'une image IA.</summary>
public class Version210Tests
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    private static MetadataEntry E(string tag, string value, string directory = "Exif IFD0") => new(directory, tag, value);

    [Theory]
    [InlineData("Une plage au coucher du soleil.\nMots-clés : plage, soleil\nNATURE: photo", ImageNature.Photo)]
    [InlineData("Un logo rouge.\n**Nature :** illustration", ImageNature.Illustration)]
    [InlineData("Aquarelle d'un port.\nnature: painting.", ImageNature.Drawing)]
    [InlineData("A chat window.\nNATURE: screenshot", ImageNature.Screenshot)]
    [InlineData("Facture scannée.\n- NATURE: document", ImageNature.Document)]
    [InlineData("Un dragon.\nNATURE: ai", ImageNature.AiGenerated)]
    public void The_nature_line_is_removed_from_the_description_and_read(string answer, ImageNature expected)
    {
        var (text, nature) = NatureAnswer.Split(answer);
        Assert.Equal(expected, nature);
        Assert.DoesNotContain("nature", text, StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(text));
    }

    [Fact]
    public void Descriptions_without_a_nature_line_are_kept_as_they_are()
    {
        const string plain = "La nature est belle au printemps : des fleurs partout.";
        Assert.Equal((plain, (ImageNature?)null), NatureAnswer.Split(plain));
        var (text, nature) = NatureAnswer.Split("Un chat.\nNATURE: sculpture");
        Assert.Equal("Un chat.", text); // ligne retirée, mot inconnu : pas d'indice
        Assert.Null(nature);
        Assert.Contains("NATURE:", PromptBuilder.Build("fr"));
        Assert.Contains("NATURE:", PromptBuilder.Build("en", "Describe briefly."));
    }

    [Fact]
    public void Metadata_clues_recognise_cameras_raw_files_creators_and_generators()
    {
        NatureClue? Classify(string path, params MetadataEntry[] entries) => NatureFromMetadata.Classify(path, entries);

        var camera = Classify("/p/a.jpg", E("Make", "FUJIFILM"), E("Model", "X-T5"), E("Exposure Time", "1/250 sec", "Exif SubIFD"));
        Assert.Equal(ImageNature.Photo, camera!.Nature);
        Assert.Equal("camera:FUJIFILM X-T5", camera.Reason);
        Assert.Equal(ImageNature.Photo, Classify("/p/a.NEF")!.Nature);

        Assert.Equal(ImageNature.AiGenerated, Classify("/p/a.jpg",
            E("Iptc4xmpExt:DigitalSourceType", "http://cv.iptc.org/newscodes/digitalsourcetype/trainedAlgorithmicMedia", "XMP"))!.Nature);
        Assert.Equal(ImageNature.Illustration, Classify("/p/a.png", E("Software", "Procreate 5.2"))!.Nature);
        Assert.Equal(ImageNature.Drawing, Classify("/p/a.jpg", E("xmp:CreatorTool", "Rebelle 7", "XMP"))!.Nature);
        Assert.Equal(ImageNature.AiGenerated, Classify("/p/a.png",
            E("Textual Data", "parameters: a castle, Steps: 30, Sampler: Euler a, CFG scale: 7", "PNG-tEXt"))!.Nature);
        Assert.Equal(ImageNature.AiGenerated, Classify("/p/a.png", E("Software", "Midjourney"))!.Nature);
        Assert.Equal(ImageNature.Screenshot, Classify("/p/Capture d'écran 2026-05-01 à 10.12.33.png")!.Nature);
        Assert.Equal(ImageNature.Screenshot, Classify("/p/x.png", E("exif:UserComment", "Screenshot", "XMP"))!.Nature);
        var screen = Classify("/p/x.png", E("Image Width", "2560", "PNG-IHDR"), E("Image Height", "1440", "PNG-IHDR"));
        Assert.Equal(ImageNature.Screenshot, screen!.Nature);
        Assert.True(screen.Confidence < Natures.AiConfidence); // le modèle d'IA peut le contredire
        Assert.Equal(ImageNature.Document, Classify("/p/scan.jpg", E("Make", "EPSON"), E("Model", "Perfection V600"))!.Nature);

        Assert.Null(Classify("/p/a.jpg"));
        Assert.Null(Classify("/p/a.jpg", E("Software", "Frescobaldi 3"))); // mot entier seulement
        // Un appareil photo l'emporte sur un logiciel de retouche.
        Assert.Equal(ImageNature.Photo, Classify("/p/a.jpg", E("Make", "Canon"), E("Model", "EOS R5"), E("F-Number", "f/2.8", "Exif SubIFD"),
            E("Software", "Adobe Photoshop Lightroom Classic"))!.Nature);
    }

    [Fact]
    public void C2pa_credentials_declaring_ai_content_are_found()
    {
        var bytes = "\xFF\xD8...jumb...c2pa...c2pa.actions...digitalSourceType http://cv.iptc.org/newscodes/digitalsourcetype/trainedAlgorithmicMedia"u8;
        Assert.Equal(new C2paProbe.Result(true, true), C2paProbe.Scan(bytes));
        Assert.Equal(new C2paProbe.Result(true, false), C2paProbe.Scan("...c2pa.actions... digitalCapture"u8));
        Assert.Equal(new C2paProbe.Result(false, false), C2paProbe.Scan("trainedAlgorithmicMedia without manifest"u8));
        var clue = NatureFromMetadata.Classify("/p/a.jpg", [E("Make", "Canon"), E("Model", "R5"), E("ISO Speed Ratings", "100", "Exif SubIFD")],
            new C2paProbe.Result(true, true));
        Assert.Equal(ImageNature.AiGenerated, clue!.Nature);
    }

    [Fact]
    public void Clues_are_combined_and_agreement_raises_the_confidence()
    {
        var meta = new NatureClue(ImageNature.Photo, 0.85, NatureSource.Metadata, "camera:X");
        var ai = new NatureClue(ImageNature.Illustration, Natures.AiConfidence, NatureSource.Ai, "ai:m");
        var look = new NatureClue(ImageNature.Illustration, 0.55, NatureSource.Analysis, "flat");
        Assert.Equal(meta, Natures.Combine(meta, ai));
        var both = Natures.Combine(ai, look)!;
        Assert.Equal(ImageNature.Illustration, both.Nature);
        Assert.Equal(0.9, both.Confidence, 3);
        Assert.Null(Natures.Combine(null, new NatureClue(ImageNature.Unknown, 1, NatureSource.Ai, "")));
    }

    private static string FlatDrawing(TempFolder tmp, string name)
    {
        using var image = new MagickImage(MagickColors.White, 800, 600);
        new Drawables()
            .FillColor(MagickColors.SkyBlue).Rectangle(0, 0, 800, 250)
            .FillColor(MagickColors.Gold).Circle(620, 120, 680, 120)
            .FillColor(MagickColors.ForestGreen).Rectangle(0, 400, 800, 600)
            .FillColor(MagickColors.Firebrick).Rectangle(150, 250, 400, 450)
            .StrokeColor(MagickColors.Black).StrokeWidth(4).FillColor(MagickColors.Transparent).Rectangle(150, 250, 400, 450)
            .Draw(image);
        var path = Path.GetFullPath(Path.Combine(tmp.Path, name)); // séparateurs de Windows, comme le scanner
        image.Write(path, MagickFormat.Png);
        return path;
    }

    private static string TextPage(TempFolder tmp, string name)
    {
        using var image = new MagickImage(MagickColors.White, 600, 800);
        var lines = new Drawables().FillColor(MagickColors.Black);
        for (var y = 60; y < 760; y += 22) lines.Rectangle(50, y, 50 + 400 + (y * 7 % 100), y + 6);
        lines.Draw(image);
        var path = Path.GetFullPath(Path.Combine(tmp.Path, name)); // séparateurs de Windows, comme le scanner
        image.Write(path, MagickFormat.Png);
        return path;
    }

    [Fact]
    public async Task The_local_analysis_tells_flat_drawings_and_text_pages_from_photos()
    {
        using var tmp = new TempFolder();
        var analyzer = new ColorAnalyzer();
        var ct = TestContext.Current.CancellationToken;

        var drawing = (await analyzer.AnalyzeWithLookAsync(FlatDrawing(tmp, "dessin.png"), ct)).Look;
        Assert.Equal(ImageNature.Illustration, drawing?.Nature);
        Assert.Equal(ImageNature.Document, (await analyzer.AnalyzeWithLookAsync(TextPage(tmp, "page.png"), ct)).Look?.Nature);

        foreach (var photo in new[] { "astronaut.jpg", "cameraman.jpg" })
        {
            var look = (await analyzer.AnalyzeWithLookAsync(Asset(photo), ct)).Look;
            Assert.True(look is null || look.Nature == ImageNature.Photo, $"{photo} : {look}");
        }
        Assert.Equal(ImageNature.Photo, (await analyzer.AnalyzeWithLookAsync(Asset("astronaut.jpg"), ct)).Look?.Nature);
    }

    [Fact]
    public void Natures_are_stored_with_their_clues_and_a_hand_choice_is_never_replaced()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(new PhotoRecord { Path = "/p/a.png", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        var id = db.GetByPath("/p/a.png")!.Id;
        Assert.Equal(NatureInfo.None, db.GetNature(id));
        Assert.False(db.HasNatureCheck(id));

        db.SetNatureClues(id, null, new NatureClue(ImageNature.Illustration, 0.55, NatureSource.Analysis, "flat"));
        Assert.True(db.HasNatureCheck(id));
        Assert.Equal(ImageNature.Illustration, db.GetNature(id).Nature);
        Assert.Equal(NatureSource.Analysis, db.GetNature(id).Source);

        // La description de l'IA perd sa ligne « NATURE: », qui devient un indice plus sûr que l'analyse.
        Assert.True(db.SetAiDescription(id, "Un dessin au crayon.\nNATURE: drawing", "fr", "qwen", "p", null));
        Assert.Equal("Un dessin au crayon.", db.GetById(id)!.Description);
        var info = db.GetNature(id);
        Assert.Equal((ImageNature.Drawing, NatureSource.Ai, "qwen"), (info.Nature, info.Source, info.AiModel));
        Assert.Contains("qwen", Natures.Describe(info), StringComparison.Ordinal);

        db.SetNatureByUser(id, ImageNature.Photo);
        db.SetNatureClues(id, new NatureClue(ImageNature.AiGenerated, 0.97, NatureSource.Metadata, "c2pa"), null);
        db.SetAiNature(id, ImageNature.Screenshot, "autre");
        Assert.Equal((ImageNature.Photo, NatureSource.User, true), (db.GetNature(id).Nature, db.GetNature(id).Source, db.GetNature(id).UserEdited));

        db.SetNatureByUser(id, null); // retour au classement automatique
        Assert.Equal((ImageNature.AiGenerated, false), (db.GetNature(id).Nature, db.GetNature(id).UserEdited));
        Assert.Equal(1, db.CountByNature()[ImageNature.AiGenerated]);
    }

    [Fact]
    public void The_filter_language_finds_natures_in_french_and_english()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        long Add(string name)
        {
            db.UpsertPhoto(new PhotoRecord { Path = "/p/" + name, Sha256 = name, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
            return db.GetByPath("/p/" + name)!.Id;
        }
        var photo = Add("a.jpg");
        var drawing = Add("b.png");
        var unknown = Add("c.png");
        db.SetNatureClues(photo, new NatureClue(ImageNature.Photo, 0.85, NatureSource.Metadata, "camera:X"), null);
        db.SetNatureByUser(drawing, ImageNature.Drawing);

        IReadOnlyList<long> Run(string language, string query)
        {
            using var _ = L.Use(language);
            return db.RunFilter(FilterQuery.Parse(query)).Ids.Order().ToList();
        }
        Assert.Equal([photo], Run("fr", "? nature:photo"));
        Assert.Equal([drawing], Run("fr", "? nature:peinture"));
        Assert.Equal([drawing, unknown], Run("fr", "? pas nature:photo"));
        Assert.Equal([unknown], Run("fr", "? nature:inconnue"));
        Assert.Equal([drawing], Run("en", "? kind:drawing"));
        Assert.Equal([photo], Run("en", "? nature:photograph and type:jpeg"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? nature:sculpture"));
    }

    [Fact]
    public void A_hand_chosen_nature_is_part_of_the_human_work_backup()
    {
        using var tmp = new TempFolder();
        using var source = new PhotoDatabase(Path.Combine(tmp.Path, "a.db"));
        source.UpsertPhoto(new PhotoRecord { Path = "/p/a.jpg", Sha256 = "s1", SizeBytes = 5, ModifiedUtc = DateTimeOffset.UnixEpoch });
        source.SetNatureByUser(source.GetByPath("/p/a.jpg")!.Id, ImageNature.Screenshot);
        var file = HumanWorkFile.Parse(source.ExportHumanWork().ToJson());
        Assert.Equal("screenshot", file.Photos.Single().Nature);

        using var target = new PhotoDatabase(Path.Combine(tmp.Path, "b.db"));
        target.UpsertPhoto(new PhotoRecord { Path = "/q/a.jpg", Sha256 = "s1", SizeBytes = 5, ModifiedUtc = DateTimeOffset.UnixEpoch });
        target.ApplyHumanWork(file);
        var info = target.GetNature(target.GetByPath("/q/a.jpg")!.Id);
        Assert.Equal((ImageNature.Screenshot, true), (info.Nature, info.UserEdited));
    }

    private sealed class NatureVision(string answer) : IVisionClient
    {
        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default) => Task.FromResult(answer);
    }

    private sealed class PngPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        public async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) => new(await File.ReadAllBytesAsync(path, ct), "image/png");
    }

    [Fact]
    public async Task Indexing_classifies_new_and_already_indexed_images()
    {
        using var tmp = new TempFolder();
        Directory.CreateDirectory(Path.Combine(tmp.Path, "photos"));
        var drawing = FlatDrawing(tmp, "photos/dessin.png");
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;

        // Passe rapide, sans IA : l'analyse locale suffit pour un dessin en aplats.
        await new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new PngPreparer(), null, new VisionSettings(), null, new ColorAnalyzer())
            .RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);
        var id = db.GetByPath(drawing)!.Id;
        Assert.Equal(ImageNature.Illustration, db.GetNature(id).Nature);

        // Photo indexée avant la 2.10 : sa nature est cherchée à la prochaine indexation.
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(tmp.Path, "pdv.db")};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM photo_nature;";
            cmd.ExecuteNonQuery();
        }
        Assert.False(db.HasNatureCheck(id));

        // Avec l'IA : la ligne « NATURE: » est retirée de la description et l'emporte sur l'analyse.
        var vision = new NatureVision("Une maison rouge dessinée.\nMots-clés : maison, dessin\nNATURE: drawing");
        await new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new PngPreparer(), vision,
                new VisionSettings { Model = "qwen3-vl" }, null, new ColorAnalyzer())
            .RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);
        Assert.True(db.HasNatureCheck(id));
        var stored = db.GetById(id)!;
        Assert.DoesNotContain("NATURE", stored.Description, StringComparison.Ordinal);
        Assert.EndsWith("Mots-clés : maison, dessin", stored.Description, StringComparison.Ordinal);
        Assert.Equal((ImageNature.Drawing, NatureSource.Ai), (db.GetNature(id).Nature, db.GetNature(id).Source));
    }

    [Fact]
    public void A_version_29_database_gets_the_nature_table()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        using (new PhotoDatabase(path)) { }
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DROP TABLE photo_nature; PRAGMA user_version = 29;";
            cmd.ExecuteNonQuery();
        }
        using var db = new PhotoDatabase(path);
        Assert.True(PhotoDatabase.SchemaVersion >= 30);
        Assert.Empty(db.CountByNature());
    }
}

/// <summary>2.10.1 : les photos déjà indexées sont classées sans relire leurs fichiers.</summary>
public class Version2101Tests
{
    [Fact]
    public void Already_indexed_photos_are_classified_from_stored_metadata_without_their_files()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        long Add(string path, params MetadataEntry[] entries)
        {
            db.UpsertPhoto(new PhotoRecord { Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
            var id = db.GetByPath(path)!.Id;
            db.ReplaceMetadata(id, entries);
            return id;
        }
        // Les fichiers n'existent pas : seules les métadonnées de la base sont lues.
        var camera = Add("/absent/a.jpg", new("Exif IFD0", "Make", "Canon"), new("Exif IFD0", "Model", "EOS R5"), new("Exif SubIFD", "ISO Speed Ratings", "200"));
        var drawing = Add("/absent/b.png", new MetadataEntry("PNG-tEXt", "Software", "Procreate"));
        var raw = Add("/absent/c.CR3");
        var nothing = Add("/absent/d.jpg", new MetadataEntry("JPEG", "Image Width", "800"));
        db.SetNatureByUser(nothing, ImageNature.Document); // déjà classée : pas touchée

        Assert.Equal(3, db.ClassifyNaturesFromStoredMetadata(TestContext.Current.CancellationToken, batchSize: 2));
        Assert.Equal(ImageNature.Photo, db.GetNature(camera).Nature);
        Assert.Equal(ImageNature.Illustration, db.GetNature(drawing).Nature);
        Assert.Equal(ImageNature.Photo, db.GetNature(raw).Nature);
        Assert.Equal(ImageNature.Document, db.GetNature(nothing).Nature);
        Assert.True(db.HasNatureCheck(camera));
        Assert.Equal(0, db.ClassifyNaturesFromStoredMetadata(TestContext.Current.CancellationToken)); // une seule fois

        // L'avis du modèle s'ajoute ensuite comme d'habitude.
        db.SetAiNature(drawing, ImageNature.Drawing, "qwen");
        Assert.Equal(ImageNature.Drawing, db.GetNature(drawing).Nature);
    }
}

/// <summary>2.10.2 : analyse d'image proposée pour les photos sans indice, réglages qui ne se perdent plus.</summary>
public class Version2102Tests
{
    [Fact]
    public void Undetermined_photos_are_listed_once_and_the_image_analysis_is_remembered()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        long Add(string path, params MetadataEntry[] entries)
        {
            db.UpsertPhoto(new PhotoRecord { Path = path, Sha256 = path, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
            var id = db.GetByPath(path)!.Id;
            db.ReplaceMetadata(id, entries);
            return id;
        }
        var camera = Add("/absent/a.jpg", new("Exif IFD0", "Make", "Canon"), new("Exif IFD0", "Model", "EOS R5"), new("Exif SubIFD", "ISO Speed Ratings", "200"));
        var plain = Add("/absent/b.jpg", new MetadataEntry("JPEG", "Image Width", "800"));
        var flat = Add("/absent/c.jpg", new MetadataEntry("JPEG", "Image Width", "800"));
        var chosen = Add("/absent/d.jpg");
        db.SetNatureByUser(chosen, ImageNature.Drawing);
        db.ClassifyNaturesFromStoredMetadata(TestContext.Current.CancellationToken);

        Assert.Equal([plain, flat], db.IdsWithUndeterminedNature());

        db.SetNatureLook(plain, null); // rien de net : noté pour ne pas recommencer
        db.SetNatureLook(flat, new NatureClue(ImageNature.Illustration, 0.5, NatureSource.Analysis, "look:flat"));

        Assert.Empty(db.IdsWithUndeterminedNature());
        Assert.Equal(ImageNature.Unknown, db.GetNature(plain).Nature);
        Assert.Equal(ImageNature.Illustration, db.GetNature(flat).Nature);
        Assert.Equal(ImageNature.Photo, db.GetNature(camera).Nature);
        Assert.Equal(ImageNature.Drawing, db.GetNature(chosen).Nature);
    }

    [Fact]
    public void An_unreadable_settings_file_is_kept_aside_instead_of_being_overwritten()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "settings.json");
        File.WriteAllText(path, "{ \"QuickPassThreads\": 6, ");
        var store = new Core.Settings.SettingsStore(path);

        var settings = store.Load();

        Assert.Equal(0, settings.QuickPassThreads);
        Assert.NotNull(store.LastBackup);
        Assert.Equal("{ \"QuickPassThreads\": 6, ", File.ReadAllText(store.LastBackup!));
    }

    [Fact]
    public void Concurrent_saves_never_lose_the_settings_file()
    {
        using var tmp = new TempFolder();
        var store = new Core.Settings.SettingsStore(Path.Combine(tmp.Path, "settings.json"));
        Parallel.For(1, 41, i => store.Save(new Core.Settings.AppSettings { QuickPassThreads = i }));

        var loaded = store.Load();
        Assert.Null(store.LastBackup);
        Assert.InRange(loaded.QuickPassThreads, 1, 40);
        store.Save(loaded with { QuickPassThreads = 3 });
        Assert.Equal(3, store.Load().QuickPassThreads);
    }
}

/// <summary>2.10.3 : une balise que MetadataExtractor ne sait pas décrire ne fait plus échouer toute la photo.</summary>
public class Version2103Tests
{
    private sealed class FragileDirectory : MetadataExtractor.Directory
    {
        public FragileDirectory() : base(new Dictionary<int, string> { [1] = "Fragile", [2] = "Fine" })
        {
            SetDescriptor(new Thrower(this));
        }

        public override string Name => "Olympus Camera Settings";
    }

    private sealed class Thrower(FragileDirectory directory) : MetadataExtractor.TagDescriptor<FragileDirectory>(directory)
    {
        // Comme les réglages Olympus vides : StringBuilder.Remove(Length - 2, 2) sur un texte vide.
        public override string? GetDescription(int tagType) =>
            tagType == 1 ? new System.Text.StringBuilder().Remove(-2, 2).ToString() : base.GetDescription(tagType);
    }

    [Fact]
    public void A_tag_whose_description_fails_keeps_its_raw_value()
    {
        var directory = new FragileDirectory();
        directory.Set(1, "0 0");
        directory.Set(2, "ok");
        var tags = directory.Tags.ToList();

        Assert.Throws<ArgumentOutOfRangeException>(() => tags[0].Description);
        Assert.Equal("0 0", PhotoMetadataReader.SafeDescription(directory, tags[0]));
        Assert.Equal("ok", PhotoMetadataReader.SafeDescription(directory, tags[1]));
    }
}

/// <summary>2.10.7 : le journal WAL ne garde plus la taille de son plus gros pic.</summary>
public class Version2107Tests
{
    [Fact]
    public void The_wal_journal_is_emptied_by_a_checkpoint()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(path))
        {
            for (var i = 0; i < 300; i++)
            {
                db.UpsertPhoto(new PhotoRecord { Path = $"/p/{i}.jpg", Sha256 = new string('a', 60) + i.ToString("D4"), SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = new string('x', 2000) });
            }
            Assert.True(new FileInfo(path + "-wal").Length > 0);
            Assert.True(db.CheckpointWal());
            Assert.True(db.CheckpointWal(truncate: true));
            Assert.Equal(0, new FileInfo(path + "-wal").Length);
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }
}

/// <summary>2.10.8 : fichiers vides ou abîmés signalés une fois, puis plus relus tant qu'ils ne changent pas.</summary>
public class Version2108Tests
{
    [Fact]
    public async Task Empty_or_zeroed_files_are_reported_once_then_skipped_until_they_change()
    {
        using var tmp = new TempFolder();
        var empty = Path.Combine(tmp.Path, "vide.jpg");
        var zeros = Path.Combine(tmp.Path, "zeros.RAF");
        var good = Path.Combine(tmp.Path, "bonne.jpg");
        await File.WriteAllBytesAsync(empty, [], TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(zeros, new byte[200_000], TestContext.Current.CancellationToken);
        using (var image = new MagickImage(MagickColors.Red, 32, 24) { Format = MagickFormat.Jpeg })
        {
            await File.WriteAllBytesAsync(good, image.ToByteArray(), TestContext.Current.CancellationToken);
        }
        var zeroBytes = await File.ReadAllBytesAsync(zeros, TestContext.Current.CancellationToken);

        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var pipeline = new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null,
            new VisionSettings(), null);
        List<IndexingProgress> Run()
        {
            var reports = new List<IndexingProgress>();
            IndexingPipeline.RunParallelAsync([pipeline], [empty, zeros, good], new Sync(reports.Add),
                TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            return reports;
        }

        var first = Run();
        Assert.Equal(2, first.Count(r => r.Error is not null));
        Assert.Contains(first, r => r.CurrentPath == empty && r.Error!.Contains("0", StringComparison.Ordinal));
        Assert.DoesNotContain(first, r => r.Error is not null && r.Error.Contains("lecture ou d'écriture", StringComparison.Ordinal));
        Assert.Equal([DamagedFiles.Empty, DamagedFiles.Zeros], db.GetDamagedFiles().Select(d => d.Reason));
        Assert.NotNull(db.GetByPath(good));

        var second = Run();
        Assert.DoesNotContain(second, r => r.CurrentPath == empty || r.CurrentPath == zeros); // plus relus
        Assert.Equal(zeroBytes, await File.ReadAllBytesAsync(zeros, TestContext.Current.CancellationToken)); // jamais touché

        // Fichier remplacé par une bonne copie : relu, indexé, plus noté comme abîmé.
        File.Copy(good, zeros, overwrite: true);
        File.SetLastWriteTimeUtc(zeros, DateTime.UtcNow.AddMinutes(1));
        var third = Run();
        Assert.Contains(third, r => r.CurrentPath == zeros && r.Error is null);
        Assert.Equal([empty], db.GetDamagedFiles().Select(d => d.Path));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }

    private sealed class Sync(Action<IndexingProgress> action) : IProgress<IndexingProgress>
    {
        public void Report(IndexingProgress value)
        {
            lock (this) action(value);
        }
    }
}

/// <summary>2.10.11 : la passe rapide ne réécrit plus les liens Lightroom inchangés (rafales de « database is locked »).</summary>
public class Version21011Tests
{
    [Fact]
    public void Unchanged_lightroom_links_are_not_rewritten()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        using var db = new PhotoDatabase(path);
        var id = db.UpsertPhoto(new PhotoRecord { Path = "/p/a.jpg", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        LightroomReference[] refs = [new("/lr/a.lrcat", "/Volumes/G/a.jpg", 3) { Match = LightroomMatch.NameAndDate }];
        db.ReplaceLightroomRefs(id, refs);

        // data_version change, vu d'une autre connexion, à chaque écriture validée par une autre connexion.
        using var watcher = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False");
        watcher.Open();
        long Version()
        {
            using var cmd = watcher.CreateCommand();
            cmd.CommandText = "PRAGMA data_version;";
            return (long)cmd.ExecuteScalar()!;
        }
        var before = Version();
        db.ReplaceLightroomRefs(id, [new("/lr/a.lrcat", "/Volumes/G/a.jpg", 3) { Match = LightroomMatch.NameAndDate }]);
        Assert.Equal(before, Version()); // mêmes liens : aucune écriture

        db.ReplaceLightroomRefs(id, []);
        Assert.NotEqual(before, Version());
        Assert.Empty(db.GetLightroomRefs(id));
        db.ReplaceLightroomRefs(id, [refs[0], refs[0]]); // doublon fourni : un seul lien
        Assert.Single(db.GetLightroomRefs(id));
        watcher.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    }
}
