using ImageMagick;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>
/// 2.11 : toute la base dans la liste (plus de limite à 2000), ordre au choix, fichiers ignorés par l'indexation.
/// Cas réel : 70 376 fichiers dont les 2000 derniers indexés étaient des boutons de logiciels (node_modules, Altova…) ;
/// la liste ne montrait qu'eux et les vraies photos n'y entraient jamais.
/// </summary>
public class Version211Tests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PhotoRecord Photo(string path, int i, DateTimeOffset? taken = null) => new()
    {
        Path = path,
        Sha256 = i.ToString("x64"),
        ModifiedUtc = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(i),
        TakenAt = taken,
    };

    // --- A : plus de limite ---

    [Fact]
    public void The_whole_database_is_listed_not_only_the_2000_most_recently_indexed()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        for (var i = 0; i < 2600; i++) db.UpsertPhoto(Photo(Path.Combine(tmp.Path, $"IMG_{i:0000}.jpg"), i));

        var all = db.SearchIds(string.Empty, ResultsOrder.IndexedDesc);
        Assert.Equal(2600, all.Count);
        Assert.Equal(2600, all.Distinct().Count());
        Assert.Equal(2600, db.CountPhotos());
        // La plus ancienne indexée est bien atteignable (avant : jamais affichée au-delà de 2000).
        Assert.Equal(db.GetByPath(Path.Combine(tmp.Path, "IMG_0000.jpg"))!.Id, all[^1]);

        // Une recherche aussi renvoie tout ce qui correspond.
        Assert.Equal(2600, db.SearchIds("IMG_", ResultsOrder.IndexedDesc).Count);
        Assert.Equal(10, db.SearchIds("IMG_250", ResultsOrder.IndexedDesc).Count); // IMG_2500 à IMG_2509
    }

    // --- B : ordre ---

    [Fact]
    public void The_list_can_be_ordered_by_capture_date_folder_or_indexing_date()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var day = new DateTimeOffset(2024, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var b = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "b", "x.jpg"), 1, day.AddDays(2)));
        var a = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "a", "z.jpg"), 2, day));
        var noDate = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "A", "y.png"), 3)); // date du fichier : 2020
        var c = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "c", "w.jpg"), 4, day.AddDays(1)));

        Assert.Equal([b, c, a, noDate], db.SearchIds(string.Empty, ResultsOrder.TakenDesc));
        // Par dossier, sans tenir compte des majuscules (« A » et « a » ensemble).
        Assert.Equal([noDate, a, b, c], db.SearchIds(string.Empty, ResultsOrder.Folder));
        Assert.Equal([c, noDate, a, b], db.SearchIds(string.Empty, ResultsOrder.IndexedDesc));
        // Ordre par défaut : la prise de vue.
        Assert.Equal(ResultsOrder.TakenDesc, new AppSettings().ResultsOrder);
    }

    // --- C : fichiers ignorés ---

    private static void Png(string path, int width, int height)
    {
        MagickSecurity.Apply();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var image = new MagickImage(MagickColors.SteelBlue, (uint)width, (uint)height) { Format = MagickFormat.Png };
        image.Write(path);
    }

    [Fact]
    public void The_scanner_skips_development_and_software_folders_but_never_the_chosen_folder()
    {
        using var tmp = new TempFolder();
        var root = tmp.Path;
        tmp.File("setup.exe"); // dans le dossier choisi : il reste parcouru
        var kept = new[]
        {
            tmp.File("photo.jpg"),
            tmp.File(Path.Combine("Vacances", "plage.jpg")),
            tmp.File(Path.Combine("Vacances", "Soir", "coucher.jpg")),
        };
        tmp.File(Path.Combine("Tools", "Node", "node_modules", "pkg", "button_bg.png"));
        tmp.File(Path.Combine("Myapps", "Altova", "XMLSpy.exe"));
        tmp.File(Path.Combine("Myapps", "Altova", "images", "toolbar.png")); // sous un dossier de logiciel : ignoré
        tmp.File(Path.Combine("Myapps", "Altova", "buttons.png"));
        tmp.File(Path.Combine("Lib", "plugin.dll"));
        tmp.File(Path.Combine("Lib", "skins", "x.png")); // sous-dossier d'un dossier de logiciel : ignoré aussi
        tmp.File(Path.Combine("Apps", "Viewer.app", "Contents", "icon.png"));
        tmp.File(Path.Combine("NODE_MODULES", "a.png")); // majuscules sans importance

        var found = new PhotoScanner(true, new ScanRules()).Scan(root, Ct).ToList();
        Assert.Equal(kept.Order(StringComparer.OrdinalIgnoreCase), found.Order(StringComparer.OrdinalIgnoreCase));

        // Sans règles : tout, comme avant.
        Assert.Equal(9, new PhotoScanner(true).Scan(root, Ct).Count());
        // Règles désactivées par l'utilisateur.
        var none = new ScanRules { ExcludedFolderNames = [], SkipSoftwareFolders = false, MinImageSide = 0 };
        Assert.Equal(9, new PhotoScanner(true, none).Scan(root, Ct).Count());
        // Liste personnelle : seul « Vacances » est ignoré.
        var own = new ScanRules { ExcludedFolderNames = ["vacances"], SkipSoftwareFolders = false };
        var ownFound = new PhotoScanner(true, own).Scan(root, Ct).ToList();
        Assert.DoesNotContain(ownFound, p => p.Contains("Vacances", StringComparison.Ordinal));
        Assert.Contains(ownFound, p => p.Contains("node_modules", StringComparison.Ordinal));
    }

    [Fact]
    public void Paths_coming_from_folder_watching_follow_the_same_rules()
    {
        using var tmp = new TempFolder();
        tmp.File("tool.exe");
        tmp.File(Path.Combine("Altova", "XMLSpy.exe"));
        var checker = new ScanRules().CheckerFor([tmp.Path]);

        Assert.False(checker.Excludes(tmp.File("photo.jpg"))); // le dossier choisi contient un .exe : jamais écarté
        Assert.False(checker.Excludes(tmp.File(Path.Combine("2024", "Mai", "a.jpg"))));
        Assert.True(checker.Excludes(tmp.File(Path.Combine("Altova", "images", "b.png"))));
        Assert.True(checker.Excludes(tmp.File(Path.Combine("x", "node_modules", "y", "c.png"))));
        Assert.True(checker.Excludes(tmp.File(Path.Combine("$RECYCLE.BIN", "d.jpg"))));
        Assert.False(ScanRules.None.CheckerFor([tmp.Path]).Excludes(tmp.File(Path.Combine("node_modules", "e.png"))));
    }

    private static IndexingPipeline Pipeline(PhotoDatabase db, ScanRules? rules, IEnumerable<string> roots) =>
        new(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null,
            new VisionSettings { Endpoint = new Uri("http://mac:1234/"), Model = "qwen" }, null)
        {
            Rules = rules,
            RuleChecker = rules?.CheckerFor(roots),
        };

    [Fact]
    public async Task Small_images_and_ignored_folders_are_not_indexed_but_raw_files_and_photos_are()
    {
        using var tmp = new TempFolder();
        var icon = Path.Combine(tmp.Path, "icons", "button.png");
        var thumb = Path.Combine(tmp.Path, "small.png");
        var photo = Path.Combine(tmp.Path, "photo.png");
        var limit = Path.Combine(tmp.Path, "exact.png");
        var ignored = Path.Combine(tmp.Path, "node_modules", "big.png");
        Png(icon, 32, 32);
        Png(thumb, 299, 120);
        Png(photo, 640, 480);
        Png(limit, 300, 200);
        Png(ignored, 800, 600);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var pipeline = Pipeline(db, new ScanRules(), [tmp.Path]);

        await IndexingPipeline.RunParallelAsync([pipeline], [icon, thumb, photo, limit, ignored], null, Ct);

        Assert.NotNull(db.GetByPath(photo));
        Assert.NotNull(db.GetByPath(limit)); // 300 px : la limite est incluse
        Assert.Null(db.GetByPath(icon));
        Assert.Null(db.GetByPath(thumb));
        Assert.Null(db.GetByPath(ignored)); // donné directement (surveillance) : écarté quand même
        Assert.Equal(2, pipeline.SkippedByRules);

        // Les RAW ne sont jamais écartés pour leur taille (l'aperçu peut être petit).
        Assert.False(new ScanRules().IsTooSmall("a.CR3", 160, 120));
        Assert.True(new ScanRules().IsTooSmall("a.jpg", 160, 120));
        Assert.False(new ScanRules().IsTooSmall("a.jpg", null, 120)); // dimensions inconnues : gardée
        Assert.False(new ScanRules { MinImageSide = 0 }.IsTooSmall("a.jpg", 16, 16));

        // Sans règles (Paramètres vidés) : tout est indexé.
        using var db2 = new PhotoDatabase(Path.Combine(tmp.Path, "pdv2.db"));
        await IndexingPipeline.RunParallelAsync([Pipeline(db2, null, [tmp.Path])], [icon, thumb, ignored], null, Ct);
        Assert.NotNull(db2.GetByPath(icon));
        Assert.NotNull(db2.GetByPath(ignored));
    }

    [Fact]
    public async Task Photos_already_indexed_that_the_rules_now_exclude_are_found_for_the_trash()
    {
        using var tmp = new TempFolder();
        var icon = Path.Combine(tmp.Path, "icon.png");
        var photo = Path.Combine(tmp.Path, "photo.png");
        var module = Path.Combine(tmp.Path, "app", "node_modules", "bg.png");
        var software = Path.Combine(tmp.Path, "Altova", "images", "t.png");
        Png(icon, 48, 48);
        Png(photo, 1024, 768);
        Png(module, 640, 480);
        Png(software, 640, 480);
        tmp.File(Path.Combine("Altova", "XMLSpy.exe"));
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        // Indexées avant la 2.11 (sans règles).
        await IndexingPipeline.RunParallelAsync([Pipeline(db, null, [tmp.Path])], [icon, photo, module, software], null, Ct);
        Assert.Equal(4, db.CountPhotos());

        var rules = new ScanRules();
        var found = db.FindExcludedByRules(rules, rules.CheckerFor([tmp.Path]), Ct);
        var expected = new[] { icon, module, software }.Select(p => db.GetByPath(p)!.Id).Order();
        Assert.Equal(expected, found.Order());

        // À la corbeille : retirées de la liste, restaurables, fichiers intacts.
        Assert.Equal(3, db.MoveToTrash(found, "Exclue par les règles d'indexation"));
        Assert.Equal([db.GetByPath(photo)!.Id], db.SearchIds(string.Empty));
        Assert.True(File.Exists(icon) && File.Exists(module) && File.Exists(software));
        Assert.Equal(3, db.CountTrash());
    }

    [Fact]
    public void Rules_are_on_by_default_and_the_user_has_the_last_word()
    {
        using var tmp = new TempFolder();
        var file = Path.Combine(tmp.Path, "settings.json");
        // Réglages d'une version précédente : les règles par défaut s'appliquent.
        File.WriteAllText(file, """{ "ShowThumbnails": true }""");
        var old = new SettingsStore(file).Load();
        Assert.Contains("node_modules", old.ExcludedFolderNames);
        Assert.True(old.SkipSoftwareFolders);
        Assert.Equal(300, old.MinImageSide);
        Assert.Equal(ResultsOrder.TakenDesc, old.ResultsOrder);

        // Liste vidée, dossiers de logiciels et taille désactivés : gardé tel quel.
        var store = new SettingsStore(file);
        store.Save(old with
        {
            ExcludedFolderNames = [],
            SkipSoftwareFolders = false,
            MinImageSide = 0,
            ResultsOrder = ResultsOrder.Folder,
        });
        var mine = new SettingsStore(file).Load();
        Assert.Empty(mine.ExcludedFolderNames);
        Assert.False(mine.SkipSoftwareFolders);
        Assert.Equal(0, mine.MinImageSide);
        Assert.Equal(ResultsOrder.Folder, mine.ResultsOrder);
        Assert.Equal(ScanRules.None.MinImageSide, mine.ScanRules.MinImageSide);
        Assert.Empty(mine.ScanRules.ExcludedFolderNames);
    }
}
