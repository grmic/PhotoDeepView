using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using ImageMagick;
using PhotoDeepView.App;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.App.Views;
using PhotoDeepView.Core;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

// Captures d'écran de la documentation, sans écran : base de démonstration dans un dossier temporaire,
// fenêtres rendues par Avalonia.Headless + Skia, enregistrées dans docs/images.
// PDV_LANG=en : captures de l'interface anglaise (docs/images/en), base de démonstration en anglais.
var english = Environment.GetEnvironmentVariable("PDV_LANG") == "en";
if (english)
{
    PhotoDeepView.Core.Localization.L.SetLanguage("en");
    var culture = System.Globalization.CultureInfo.GetCultureInfo("en");
    System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
    System.Globalization.CultureInfo.CurrentUICulture = culture;
    PhotoDeepView.App.Resources.Strings.Culture = culture;
}
var output = Path.GetFullPath(args.Length > 0 ? args[0] : english ? Path.Combine("docs", "images", "en") : Path.Combine("docs", "images"));
Directory.CreateDirectory(output);
string N(string french) => english ? EnglishName(french) : french;
var summer = english ? "Summer 2026" : "Été 2026";
var work = Path.Combine(Path.GetTempPath(), "pdv-captures-" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(work);
// Données de l'application isolées (réglages, base par défaut, vignettes) : rien n'est écrit chez l'utilisateur.
Environment.SetEnvironmentVariable("XDG_DATA_HOME", work);
Environment.SetEnvironmentVariable("HOME", work);

var dataFolder = Path.Combine(work, "PhotoDeepView");
var photos = Path.Combine(work, "Photos");
await BuildDemoDatabaseAsync(photos, Path.Combine(dataFolder, "photodeepview.db"), english);
new PhotoDeepView.Core.Settings.SettingsStore(Path.Combine(dataFolder, "settings.json")).Save(new PhotoDeepView.Core.Settings.AppSettings
{
    PhotoFolders = [new PhotoDeepView.Core.Settings.PhotoFolderSetting(photos)],
    Vision = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://localhost:1234"), Model = "qwen/qwen3-vl-8b", Language = english ? "en" : "fr" },
    UiLanguage = english ? "en" : "fr",
});

AppBuilder.Configure<App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var vm = new MainViewModel();
var main = new MainWindow { DataContext = vm, Width = 1280, Height = 800 };
main.Show();
Pump(40);
if (vm.Results.Count > 0) vm.SelectedItem = vm.Results.FirstOrDefault(r => r.FileName == N("astronaute.jpg")) ?? vm.Results[0];
Pump(60);
Save(main, "fenetre-principale.png");

// Mode grille, zoom moyen, deux photos sélectionnées.
vm.IsGridView = true;
vm.GridSize = 200;
Pump(80);
var list = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<ListBox>().First(l => l.Name == "ResultsList");
list.SelectedItems!.Add(vm.Results.First(r => r.FileName == N("photographe.jpg")));
Pump(20);
Save(main, "grille.png");
var realized = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(list).OfType<ListBoxItem>().Count();
Console.WriteLine($"grille : {realized} cases créées pour {vm.Results.Count} photos, {list.SelectedItems.Count} sélectionnée(s)");
// Contrôle de la virtualisation : 1 000 photos de plus, seules les cases visibles doivent exister.
var extra = Enumerable.Range(0, 1000).Select(i => new PhotoItemViewModel(vm.Results[i % 7].Photo)).ToList();
foreach (var item in extra) vm.Results.Add(item);
Pump(20);
Console.WriteLine($"grille virtualisée : {Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(list).OfType<ListBoxItem>().Count()} cases pour {vm.Results.Count} photos");
foreach (var item in extra) vm.Results.Remove(item);
vm.IsGridView = false;
Pump(20);

// Recherche par image : photos semblables au coucher de soleil (aucune attente sur le fil headless : on fait tourner la boucle).
var sunset = vm.Results.First(r => r.FileName == N("plage-coucher-de-soleil.jpg"));
var similar = vm.ShowSimilarAsync(sunset.Photo);
for (var i = 0; i < 200 && !similar.IsCompleted; i++)
{
    Thread.Sleep(20);
    Pump(5);
}
vm.SelectedItem = vm.Results.FirstOrDefault();
Pump(60);
Save(main, "photos-semblables.png");
Console.WriteLine("semblables : " + string.Join(", ", vm.Results.Select(r => $"{r.FileName} {r.Score}")));
vm.CloseSimilarCommand.Execute(null);
Pump(20);

var duplicates = new DuplicatesWindow(new DuplicatesViewModel(vm));
duplicates.Show(main);
Pump(60);
Save(duplicates, "doublons.png");
duplicates.Close();

var people = new PeopleWindow(new PeopleViewModel(vm));
people.Show(main);
Pump(60);
Save(people, "personnes.png");
Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(people).OfType<TabControl>().First().SelectedIndex = 1;
Pump(30);
Save(people, "personnes-a-confirmer.png");
people.Close();

// 2.3 : auto-complétion du nom (quelques personnes de plus, sans visage, pour la liste).
IReadOnlyList<Person> known;
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    foreach (var extraName in new[] { "Élodie Martin", "Marc Eliot", "Eloïse Dubois", "Paul Renaud" }) db.GetOrCreatePerson(extraName);
    known = db.GetPersons();
}
var namePrompt = new NamePromptWindow(known, string.Empty) { SizeToContent = SizeToContent.Manual, Height = 330 };
namePrompt.Show(main);
Pump(20);
Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(namePrompt, "el");
for (var i = 0; i < 10; i++)
{
    Thread.Sleep(20);
    Pump(5);
}
Save(namePrompt, "nommer-autocompletion.png");
namePrompt.Close();

// Séries et projets : une séance (les quatre paysages pris le même matin) et une série d'exposition.
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    var morning = new DateTimeOffset(2025, 7, 14, 7, 30, 0, TimeSpan.FromHours(2));
    string[] landscapes = [N("plage-coucher-de-soleil.jpg"), N("plage-coucher-de-soleil-web.jpg"), N("foret-brume.jpg"), N("montagne-neige.jpg")];
    for (var i = 0; i < landscapes.Length; i++)
    {
        var photo = db.GetByPath(Path.Combine(photos, landscapes[i]))!;
        db.UpsertPhoto(photo with { TakenAt = morning.AddMinutes(12 * i), Latitude = 46.49 + i * 0.001, Longitude = 6.74 });
    }
    db.CreateSeries(english ? "Exhibition “Portraits”" : "Exposition « Portraits »",
        [db.GetByPath(Path.Combine(photos, N("astronaute.jpg")))!.Id, db.GetByPath(Path.Combine(photos, N("photographe.jpg")))!.Id],
        english ? "Town hall, 30 × 40 cm prints" : "Mairie, tirages 30 × 40 cm");
}
var seriesWindow = new SeriesWindow(vm);
seriesWindow.Show(main);
for (var i = 0; i < 100 && seriesWindow.Tabs.SelectedIndex == 0 && i < 20; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Pump(40);
Save(seriesWindow, "series.png");
seriesWindow.Tabs.SelectedIndex = 1;
Pump(40);
var proposalsList = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(seriesWindow).OfType<ListBox>().LastOrDefault();
if (proposalsList is not null && proposalsList.ItemCount > 0) proposalsList.SelectedIndex = 0;
Pump(20);
Save(seriesWindow, "seances.png");
seriesWindow.Close();
var importWindow = new ImportArchiveWindow(new PhotoDeepView.Core.Backup.ArchiveManifest
{
    AppVersion = "1.5.0", Schema = PhotoDatabase.SchemaVersion, CreatedUtc = new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero),
    Platform = "macOS", DatabaseName = "PhotoDeepView-Photos.db", Photos = 12480,
    Roots = [new("/Users/michel/Pictures", 11200), new("/Volumes/Archives/Scans", 1280)],
}, vm.DatabasePath, Path.Combine(work, "demo.pdvarchive"), vm);
importWindow.Show(main);
Pump(30);
Save(importWindow, "import-archive.png");
importWindow.Close();

var export = new ExportWindow(ExportKind.ContactSheet, 2, vm.Results.Count, summer,
    ["name", "date", "people", "description", "lr-location"], 2);
export.Show(main);
Pump(20);
Save(export, "export.png");
export.Close();

// Statistiques et visionneuse (taille d'une fenêtre pour la capture, au lieu du plein écran).
var stats = new StatisticsWindow(vm.DatabasePath) { Height = 900 };
stats.Show(main);
for (var i = 0; i < 40 && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(stats).OfType<ProgressBar>().FirstOrDefault() is null; i++)
{
    Thread.Sleep(50);
    Pump(5);
}
Save(stats, "statistiques.png");
stats.Close();
var viewerStart = Math.Max(0, vm.Results.ToList().FindIndex(r => r.FileName == N("astronaute.jpg")));
var viewer = new ViewerWindow(vm.Results.Select(r => r.Photo).ToList(), viewerStart, play: false, seconds: 5)
{
    WindowState = WindowState.Normal, Width = 1280, Height = 800,
};
viewer.Show(main);
viewer.WindowState = WindowState.Normal;
for (var i = 0; i < 60 && Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(viewer).OfType<Image>().FirstOrDefault()?.Source is null; i++)
{
    Thread.Sleep(50);
    Pump(5);
}
Pump(10);
Save(viewer, "visionneuse.png");
viewer.Close();

// Paramètres (sans serveur d'IA ici : on affiche l'état d'une connexion réussie une fois la tentative terminée) et À propos.
var settingsVm = new SettingsViewModel(vm.Settings, MainViewModel.DataFolder, vm.DatabasePath, vm.GetExclusions());
var settingsWindow = new SettingsWindow { DataContext = settingsVm };
settingsWindow.Show(main);
Pump(120);
settingsVm.ConnectionStatus = PhotoDeepView.Core.Localization.L.F("Connecté. {0} modèle(s) disponible(s).", 3);
Pump(10);
Save(settingsWindow, "parametres.png");
settingsWindow.Close();

// 2.12 : modèles d'IA intégrés, sur un Mac de démonstration (16 Go). Le modèle « installé » est un fichier vide de la bonne taille.
var demoModels = new PhotoDeepView.Core.Embedded.EmbeddedModelManager(Path.Combine(work, "modeles"));
var demoModel = PhotoDeepView.Core.Embedded.EmbeddedModelCatalog.Find(PhotoDeepView.Core.Embedded.EmbeddedModelCatalog.MediumId)!;
Directory.CreateDirectory(demoModels.FolderOf(demoModel));
foreach (var file in demoModel.Files)
{
    using var empty = File.Create(demoModels.PathOf(demoModel, file));
    empty.SetLength(file.Size);
}
var modelsWindow = new EmbeddedModelsWindow(vm, _ => { }, () => (demoModel.Id, null),
    () => new PhotoDeepView.Core.Embedded.MachineInfo(16L << 30, 9L << 30, 10, null, AppleSilicon: true), demoModels) { Height = 780 };
modelsWindow.Show(main);
Pump(30);
Save(modelsWindow, "modeles-integres.png");
modelsWindow.Close();

var embeddedSettings = new SettingsViewModel(vm.Settings, MainViewModel.DataFolder, vm.DatabasePath, vm.GetExclusions());
var embeddedSettingsWindow = new SettingsWindow { DataContext = embeddedSettings };
embeddedSettingsWindow.Show(main);
embeddedSettings.UseEmbeddedModel(demoModel);
Pump(20);
embeddedSettings.ConnectionStatus = PhotoDeepView.Core.Localization.L.F("{0} modèle(s) intégré(s) installé(s) sur cet ordinateur.", 1);
Pump(5);
Save(embeddedSettingsWindow, "parametres-modele-integre.png");
embeddedSettingsWindow.Close();
var about = new AboutWindow();
about.Show(main);
Pump(20);
Save(about, "a-propos.png");
about.Close();

// Recherche par couleur (orange) et frise chronologique.
var colorWindow = new ColorSearchWindow(vm);
colorWindow.Show(main);
Pump(20);
var hexBox = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(colorWindow).OfType<TextBox>().First();
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    // La couleur principale du coucher de soleil de démonstration (les images de démonstration sont aléatoires).
    hexBox.Text = db.GetDominantColors(db.GetByPath(Path.Combine(photos, N("plage-coucher-de-soleil.jpg")))!.Id).First().Hex;
}
var colorTask = colorWindow.SearchAsync();
for (var i = 0; i < 60 && !colorTask.IsCompleted; i++)
{
    Thread.Sleep(20);
    Pump(5);
}
Pump(20);
Save(colorWindow, "recherche-couleur.png");
colorWindow.Close();
if (vm.Results.Count > 0) vm.SelectedItem = vm.Results[0];
Pump(60);
Save(main, "resultats-couleur.png");
Console.WriteLine("couleur : " + string.Join(", ", vm.Results.Select(r => $"{r.FileName} {r.Score}")));
var timelineWindow = new TimelineWindow(vm);
timelineWindow.Show(main);
for (var i = 0; i < 30; i++)
{
    Thread.Sleep(20);
    Pump(5);
}
Save(timelineWindow, "frise.png");
timelineWindow.Close();
vm.CloseSimilarCommand.Execute(null);
Pump(20);

// Textes de publication (enregistrés pour l'astronaute) et ordre d'exposition d'une série (transitions visuelles).
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    var astronautId = db.GetByPath(Path.Combine(photos, N("astronaute.jpg")))!.Id;
    var lang = english ? "en" : "fr";
    db.SavePublishText(astronautId, PhotoDeepView.Core.Publishing.PublishKinds.Caption, lang, english
        ? "Eileen Collins, the first woman to pilot the Space Shuttle, in her orange launch suit."
        : "Eileen Collins, première femme pilote de la navette spatiale, dans sa combinaison orange de lancement.", "qwen/qwen3-vl-8b");
    db.SavePublishText(astronautId, PhotoDeepView.Core.Publishing.PublishKinds.Social, lang, english
        ? "A smile before the countdown. Portrait of astronaut Eileen Collins, with the flag and a model of the shuttle behind her.\n#portrait #astronaut #space #nasa #history"
        : "Un sourire avant le compte à rebours. Portrait de l'astronaute Eileen Collins, avec le drapeau et une maquette de la navette derrière elle.\n#portrait #astronaute #espace #nasa #histoire", "qwen/qwen3-vl-8b");
    db.SavePublishText(astronautId, PhotoDeepView.Core.Publishing.PublishKinds.AltText, lang, english
        ? "Smiling woman in an orange spacesuit holding a white helmet, in front of an American flag and a model of the Space Shuttle."
        : "Femme souriante en combinaison spatiale orange tenant un casque blanc, devant un drapeau américain et une maquette de la navette spatiale.", "qwen/qwen3-vl-8b");
}
var publish = new PublishTextsWindow(vm, vm.Results.Where(r => r.FileName == N("astronaute.jpg") || r.FileName == N("photographe.jpg")).OrderBy(r => r.FileName != N("astronaute.jpg")).ToList());
publish.Show(main);
for (var i = 0; i < 20; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(publish, "textes-publication.png");
publish.Close();
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    db.CreateSeries(english ? "Book “Summer 2026”" : "Livre « Été 2026 »",
        db.Search(string.Empty).Where(p => !p.Path.Contains("web", StringComparison.Ordinal)).OrderBy(p => p.Path, StringComparer.Ordinal).Select(p => p.Id));
}
var orderSeries = vm.GetSeries().First(s => s.Name.StartsWith(english ? "Book" : "Livre", StringComparison.Ordinal));
var orderWindow = new ExhibitionOrderWindow(vm, orderSeries);
orderWindow.Show(main);
Pump(20);
var proposeTask = orderWindow.ProposeAsync(useAi: false);
for (var i = 0; i < 60 && !proposeTask.IsCompleted; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
for (var i = 0; i < 20; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(orderWindow, "ordre-exposition.png");
orderWindow.Close();

// Mots-clés hiérarchiques : une hiérarchie venue des métadonnées (comme celle de Lightroom), les mots-clés
// simples des descriptions la rejoignent.
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    void Tag(string file, params string[] paths) => db.ReplaceMetadata(db.GetByPath(Path.Combine(photos, N(file)))!.Id,
        [new PhotoDeepView.Core.Models.MetadataEntry("XMP", "lr:hierarchicalSubject", string.Join(';', paths))]);
    var places = english ? "Places|Brittany|beach" : "Lieux|Bretagne|plage";
    var mountain = english ? "Places|Alps|mountain" : "Lieux|Alpes|montagne";
    var landscape = english ? "Themes|Landscape" : "Thèmes|Paysage";
    var portrait = english ? "Themes|portrait" : "Thèmes|portrait";
    Tag("plage-coucher-de-soleil.jpg", places, landscape);
    Tag("plage-coucher-de-soleil-web.jpg", places, landscape);
    Tag("foret-brume.jpg", landscape);
    Tag("montagne-neige.jpg", mountain, landscape);
    Tag("astronaute.jpg", portrait);
    Tag("photographe.jpg", portrait);
    db.SyncKeywords();
}
var keywordsWindow = new KeywordsWindow(vm) { Height = 980 };
keywordsWindow.Show(main);
for (var i = 0; i < 40; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(keywordsWindow, "mots-cles.png");
keywordsWindow.Close();

// Vérification des fichiers : une photo sur un disque externe débranché, une autre déplacée hors de son dossier.
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    var model = db.GetByPath(Path.Combine(photos, N("foret-brume.jpg")))!;
    var drive = OperatingSystem.IsWindows() ? @"Q:\Archives 2019\" : "/Volumes/Archives 2019/";
    for (var i = 1; i <= 3; i++)
    {
        db.UpsertPhoto(model with { Id = 0, Path = drive + $"scan-{i:0000}.jpg", Sha256 = $"demo-offline-{i}" });
    }
    db.UpsertPhoto(model with { Id = 0, Path = Path.Combine(photos, english ? "old-harbour.jpg" : "vieux-port.jpg"), Sha256 = "demo-missing" });
}
var filesWindow = new FilesCheckWindow(vm);
filesWindow.Show(main);
for (var i = 0; i < 40; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(filesWindow, "verifier-fichiers.png");
filesWindow.Close();

// Tirages et ventes (une édition limitée de la montagne, un tirage de la plage) et traduction des descriptions.
PhotoDeepView.Core.Models.PhotoRecord mountainPhoto;
using (var db = new PhotoDatabase(vm.DatabasePath))
{
    mountainPhoto = db.GetByPath(Path.Combine(photos, N("montagne-neige.jpg")))!;
    var beachId = db.GetByPath(Path.Combine(photos, N("plage-coucher-de-soleil.jpg")))!.Id;
    var paper = "Hahnemühle Photo Rag";
    db.SavePrintRecord(new PhotoDeepView.Core.Sales.PrintRecord { PhotoId = mountainPhoto.Id, Kind = PhotoDeepView.Core.Sales.PrintKind.Print, Date = new DateOnly(2025, 2, 3), Format = "40 × 60 cm", Support = paper, Quantity = 3, Note = english ? "Proofs for the exhibition" : "Épreuves pour l'exposition" });
    db.SavePrintRecord(new PhotoDeepView.Core.Sales.PrintRecord { PhotoId = mountainPhoto.Id, Kind = PhotoDeepView.Core.Sales.PrintKind.Sale, Date = new DateOnly(2025, 3, 14), Format = "40 × 60 cm", Support = paper, EditionNumber = 1, EditionSize = 10, Price = 450m, Currency = "CHF", Client = "A. Martin", Place = english ? "Lakeside Gallery" : "Galerie du Lac" });
    db.SavePrintRecord(new PhotoDeepView.Core.Sales.PrintRecord { PhotoId = mountainPhoto.Id, Kind = PhotoDeepView.Core.Sales.PrintKind.Sale, Date = new DateOnly(2025, 6, 21), Format = "40 × 60 cm", Support = paper, EditionNumber = 2, EditionSize = 10, Price = 450m, Currency = "CHF", Client = "J. Weber", Place = english ? "Lakeside Gallery" : "Galerie du Lac" });
    db.SavePrintRecord(new PhotoDeepView.Core.Sales.PrintRecord { PhotoId = beachId, Kind = PhotoDeepView.Core.Sales.PrintKind.Sale, Date = new DateOnly(2026, 5, 9), Format = "30 × 45 cm", Support = english ? "dibond" : "dibond", Price = 280m, Currency = "CHF", Place = english ? "Photo fair, Lausanne" : "Salon photo, Lausanne" });
}
var printsWindow = new PrintsWindow(vm, mountainPhoto);
printsWindow.Show(main);
for (var i = 0; i < 20; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(printsWindow, "tirages-ventes.png");
printsWindow.Close();
var salesWindow = new SalesWindow(vm);
salesWindow.Show(main);
for (var i = 0; i < 20; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(salesWindow, "ventes.png");
salesWindow.Close();
var translateWindow = new TranslateWindow(vm);
translateWindow.Show(main);
for (var i = 0; i < 20; i++)
{
    Thread.Sleep(30);
    Pump(5);
}
Save(translateWindow, "traduire.png");
translateWindow.Close();

// 2.0 : un site web indexé (image copiée dans le cache, reliée à son original) et le filtre « Emplacements ».
{
    var siteUrl = new Uri("https://www.exemple.ch/");
    var cache = PhotoDeepView.Core.Web.WebSiteIndexer.SiteCacheFolder(vm.DatabasePath, siteUrl);
    var webFile = Path.Combine(PhotoDeepView.Core.Web.WebImageDownloader.FolderFor(cache, new Uri(siteUrl, "/images/coucher.jpg")), N("coucher-de-soleil.jpg"));
    Directory.CreateDirectory(Path.GetDirectoryName(webFile)!);
    using (var resized = new MagickImage(Path.Combine(photos, N("plage-coucher-de-soleil.jpg"))))
    {
        resized.Resize(900, 600);
        resized.Quality = 80;
        resized.Write(webFile);
    }
    using (var db = new PhotoDatabase(vm.DatabasePath))
    {
        var siteId = db.SaveWebSite(siteUrl.AbsoluteUri, siteUrl.Host, cache, 200);
        Task.Run(() => new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null, new VisionSettings(), null)
        {
            Fingerprinter = new VisualFingerprinter(),
        }.RunAsync(Path.GetDirectoryName(webFile)!)).GetAwaiter().GetResult();
        var webPhoto = db.GetByPath(webFile)!;
        db.SetAiDescription(webPhoto.Id, english ? "Sunset over the sea, orange sky.\nKeywords: sunset, sea." : "Coucher de soleil sur la mer, ciel orangé.\nMots-clés : coucher de soleil, mer.",
            english ? "en" : "fr", "qwen/qwen3-vl-8b", "", null);
        db.SaveWebImage(webPhoto.Id, siteId, new Uri(siteUrl, "/images/coucher.jpg").AbsoluteUri,
            [new Uri(siteUrl, english ? "/portfolio/seascapes.html" : "/portfolio/marines.html").AbsoluteUri], english ? "Sunset on the beach" : "Coucher de soleil sur la plage");
        db.MarkWebSiteCrawled(siteId, 12);
        PhotoDeepView.Core.Web.WebOriginalMatcher.MatchAndSave(db, [webPhoto.Id]);
    }
    vm.RefreshLocations();
    vm.ShowWebSiteImages(vm.GetWebSites()[0], withoutOriginalOnly: false);
    Pump(60);
    Save(main, "fiche-image-web.png");

    var sitesWindow = new WebSitesWindow(vm);
    sitesWindow.Show(main);
    Pump(40);
    Save(sitesWindow, "sites-web.png");
    sitesWindow.Close();

    // Filtre : seulement le dossier de photos (le site est masqué), liste déroulante ouverte.
    vm.ShowOnlyLocation(vm.Locations[0]);
    Pump(40);
    var dropDown = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<DropDownButton>().First();
    dropDown.Flyout?.ShowAt(dropDown);
    Pump(60);
    Save(main, "filtre-emplacements.png");
    dropDown.Flyout?.Hide();
    vm.ShowAllLocationsCommand.Execute(null);
    Pump(10);
}

// 2.6 : recherche avancée, priorités de l'IA, corbeille et sauvegarde du travail humain.
{
    vm.AdvancedFilter = new PhotoDeepView.Core.Search.TechnicalFilter { Camera = "X-T5", Orientation = PhotoDeepView.Core.Search.PhotoOrientation.Landscape };
    Pump(10);
    var (advCameras, advLenses) = vm.GetTechnicalChoices();
    var advancedWindow = new AdvancedSearchWindow(vm.AdvancedFilter, advCameras, advLenses);
    advancedWindow.Show(main);
    Pump(60);
    Save(advancedWindow, "recherche-avancee.png");
    advancedWindow.Close();
    vm.AdvancedFilter = PhotoDeepView.Core.Search.TechnicalFilter.None;
    Pump(20);

    vm.SaveDescriptionPriority(new PhotoDeepView.Core.Background.PriorityQueue
    {
        Rules =
        [
            new PhotoDeepView.Core.Background.PriorityRule { Name = english ? "Photos of 2026" : "Photos de 2026",
                Technical = new PhotoDeepView.Core.Search.TechnicalFilter { DateFrom = new DateOnly(2026, 1, 1), DateTo = new DateOnly(2026, 12, 31) },
                Order = PhotoDeepView.Core.Background.PriorityOrder.NewestTaken },
            new PhotoDeepView.Core.Background.PriorityRule { Name = english ? "Worked in Lightroom, 4 stars and up" : "Travaillées dans Lightroom, 4 étoiles et plus",
                LightroomCatalog = "*", MinRating = 4 },
            new PhotoDeepView.Core.Background.PriorityRule { Name = english ? "RAW files from the X-T5" : "Fichiers RAW du X-T5",
                Technical = new PhotoDeepView.Core.Search.TechnicalFilter { Camera = "X-T5" }, FileTypes = PhotoDeepView.Core.Background.PriorityFileTypes.Raw },
        ],
    }, enabled: true);
    vm.SavePriorityPreset(english ? "Exhibition preparation" : "Préparation d'exposition", vm.DescriptionPriority);
    var priorityWindow = new PriorityWindow(vm);
    priorityWindow.Show(main);
    for (var i = 0; i < 30; i++)
    {
        Thread.Sleep(30);
        Pump(5);
    }
    Save(priorityWindow, "priorites-ia.png");
    priorityWindow.Close();
    var ruleWindow = new PriorityRuleWindow(vm, vm.DescriptionPriority.Rules[0]) { Height = 1200 };
    ruleWindow.Show(main);
    Pump(40);
    Save(ruleWindow, "critere-priorite.png");
    ruleWindow.Close();
    vm.SaveDescriptionPriority(new PhotoDeepView.Core.Background.PriorityQueue(), enabled: true);

    using (var db = new PhotoDatabase(vm.DatabasePath))
    {
        db.MoveToTrash([db.GetByPath(Path.Combine(photos, N("plage-coucher-de-soleil-web.jpg")))!.Id], english ? "Removed from the index" : "Retirée de l'index");
        db.MoveToTrash([db.GetByPath(Path.Combine(photos, N("astronaute-portrait.jpg")))!.Id], english ? "Removed and excluded" : "Retirée et exclue");
    }
    var trashWindow = new TrashWindow(vm);
    trashWindow.Show(main);
    Pump(40);
    Save(trashWindow, "corbeille.png");
    trashWindow.Close();
    using (var db = new PhotoDatabase(vm.DatabasePath))
    {
        foreach (var entry in db.GetTrash()) db.RestoreFromTrash(entry.Id);
        var astronautId = db.GetByPath(Path.Combine(photos, N("astronaute.jpg")))!.Id;
        db.UpdateByUser(astronautId, db.GetById(astronautId)!.Description, null, "X-T5", null, null, PhotoDeepView.Core.Models.ColorMode.Color);
        PhotoDeepView.Core.Backup.HumanWorkBackup.Run(db, vm.HumanWorkFolder, now: new DateTimeOffset(2026, 12, 17, 18, 0, 0, TimeSpan.Zero));
        db.AddAnnotation(astronautId, english ? "Caption" : "Légende", "?", english ? "Eileen Collins, first woman to pilot the Space Shuttle." : "Eileen Collins, première femme pilote de la navette spatiale.", null);
        PhotoDeepView.Core.Backup.HumanWorkBackup.Run(db, vm.HumanWorkFolder, now: new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    }
    var humanWindow = new HumanWorkWindow(vm);
    humanWindow.Show(main);
    Pump(40);
    Save(humanWindow, "travail-humain.png");
    humanWindow.Close();
}

// 2.7 : langage de filtres (requête, auto-complétion, aide, requêtes enregistrées) et emplacements des photos.
{
    var searchBox = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<TextBox>().First(t => t.Name == "SearchBox");
    vm.SelectedItem = null;
    vm.SearchText = english ? "? faces>=1 and not person:* sort:name+" : "? visages>=1 et pas personne:* tri:nom+";
    vm.SearchCommand.Execute(null);
    Pump(60);
    Save(main, "requete-filtres.png");

    searchBox.Focus();
    vm.SearchText = english ? "? person:\"Eileen Collins\" and le" : "? personne:\"Eileen Collins\" et obj";
    Pump(5);
    searchBox.CaretIndex = searchBox.Text!.Length;
    Pump(40);
    Save(main, "auto-completion.png");
    vm.SearchText = string.Empty;
    Pump(10);

    var help = new FilterHelpWindow(_ => { }) { Height = 900 };
    help.Show(main);
    Pump(40);
    Save(help, "aide-filtres.png");
    help.Close();

    using (var db = new PhotoDatabase(vm.DatabasePath))
    {
        db.SaveQuery(english ? "Portraits with a named person" : "Portraits avec une personne nommée", "? person:* AND orientation:portrait");
        db.SaveQuery(english ? "RAW files not yet described" : "RAW pas encore décrits", "? type:raw AND described:no");
        db.SaveQuery(english ? "Night shots, high ISO" : "Photos de nuit, ISO élevés", "? iso>=3200 AND shutter>=1/60");
    }
    vm.OpenDatabase(vm.DatabasePath, create: false);
    vm.SearchText = english ? "? iso>=3200 and shutter>=1/60" : "? iso>=3200 et vitesse>=1/60";
    Pump(20);
    var starButton = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<Button>().First(b => b.Name == "SavedQueriesButton");
    starButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Pump(40);
    var firstName = english ? "Night shots, high ISO" : "Photos de nuit, ISO élevés";
    var firstItem = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<MenuItem>().FirstOrDefault(m => m.Header as string == firstName);
    Console.WriteLine(firstItem is null ? "menu des requêtes introuvable" : "menu des requêtes ouvert");
    if (firstItem is not null)
    {
        firstItem.IsSubMenuOpen = true;
        Pump(30);
    }
    Save(main, "mes-requetes.png");
    Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(main).OfType<Avalonia.Controls.Primitives.Popup>().ToList().ForEach(p => p.IsOpen = false);
    vm.SearchText = string.Empty;
    Pump(10);

    // Les scans du disque « Archives 2019 » sont maintenant sur un NAS monté ailleurs.
    var nas = Path.Combine(work, "NAS", "Archives 2019");
    Directory.CreateDirectory(nas);
    for (var i = 1; i <= 3; i++) File.WriteAllText(Path.Combine(nas, $"scan-{i:0000}.jpg"), "demo");
    var mappingWindow = new LocationMappingWindow(vm);
    mappingWindow.Show(main);
    Pump(30);
    var editor = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(mappingWindow).OfType<PhotoDeepView.App.Controls.MappingEditor>().First();
    var archivesBox = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(editor).OfType<TextBox>()
        .First(t => Avalonia.VisualTree.VisualExtensions.GetVisualParent(t) is not null && Grid.GetRow(t) == 1 + 2 * editor.RootIndexOf("Archives 2019"));
    archivesBox.Text = nas;
    _ = editor.RunPreviewAsync();
    for (var i = 0; i < 40; i++)
    {
        Thread.Sleep(30);
        Pump(5);
    }
    Save(mappingWindow, "emplacements.png");
    mappingWindow.Close();
}

// 2.8 : comparer les descriptions quand on change de modèle.
{
    using (var db = new PhotoDatabase(vm.DatabasePath))
    {
        void Propose(string file, string text, bool edited = false)
        {
            var id = db.GetByPath(Path.Combine(photos, N(file)))!.Id;
            if (edited) db.UpdateByUser(id, db.GetById(id)!.Description, null, null, null, null, PhotoDeepView.Core.Models.ColorMode.Unknown);
            db.SaveProposal(id, text, english ? "en" : "fr", "gemma-3-27b", "prompt");
        }
        Propose("astronaute.jpg", english
            ? "Smiling astronaut in an orange launch and entry suit, NASA patches on the chest, holding a white helmet; American flag and Space Shuttle model in the background."
            : "Astronaute souriante en combinaison orange de lancement, écussons de la NASA sur la poitrine, tenant un casque blanc ; drapeau américain et maquette de navette spatiale en arrière-plan.");
        Propose("photographe.jpg", english
            ? "Black and white photograph of a photographer behind a camera on a tripod, in a park."
            : "Photographie en noir et blanc d'un photographe derrière un appareil sur trépied, dans un parc.", edited: true);
        Propose("montagne-neige.jpg", english ? "Snow-capped peaks under a clear blue sky." : "Sommets enneigés sous un ciel bleu dégagé.");
    }
    var compareWindow = new DescriptionCompareWindow(vm, []);
    compareWindow.Show(main);
    Pump(60);
    Save(compareWindow, "comparer-descriptions.png");
    compareWindow.Close();
}

// 2.13 : analyse par l'IA, modèle au choix.
{
    var analysisStates = vm.Results.Take(12).Select((r, i) => new PhotoDeepView.Core.Background.AnalysisState(
        r.PhotoId, i < 9, i < 9 ? "qwen3-vl-8b" : null, false, i < 8, i < 8 ? "qwen3-vl-8b" : null, i == 2)).ToList();
    var analysisServer = new PhotoDeepView.Core.Vision.VisionSettings { Model = "gemma-3-27b" };
    var analysisWindow = new AnalysisWindow(analysisStates,
        [PhotoDeepView.Core.Background.AnalysisPart.Description, PhotoDeepView.Core.Background.AnalysisPart.Elements], null,
        _ => [new PhotoDeepView.Core.Background.AnalysisModelChoice("gemma-3-27b · localhost:11434", [analysisServer])],
        _ => Task.FromResult<IReadOnlyList<string>>([]));
    analysisWindow.Show(main);
    Pump(40);
    Save(analysisWindow, "analyse-ia.png");
    analysisWindow.Close();
}

// 2.9 : archive à partager.
{
    var shareWindow = new ShareArchiveWindow(vm.PhotoCount(), vm.Results.Select(r => r.Photo.Id).ToList(), []);
    shareWindow.Show(main);
    Pump(40);
    Save(shareWindow, "archive-partage.png");
    shareWindow.Close();
}

// Mini-site HTML de la base de démonstration (capturé ensuite dans un navigateur : docs/images/mini-site.png).
if (Environment.GetEnvironmentVariable("PDV_HTML_DEMO") is { Length: > 0 } htmlFolder)
{
    Directory.CreateDirectory(htmlFolder);
    using var demoDb = new PhotoDatabase(vm.DatabasePath);
    var items = PhotoDeepView.Core.Export.ExportItem.Collect(demoDb, vm.Results.Select(r => r.Photo.Id));
    // Hors du fil d'Avalonia : en mode sans écran, personne ne fait tourner sa file pour reprendre après un await.
    var site = Task.Run(() => PhotoDeepView.Core.Export.HtmlExporter.CreateAsync(htmlFolder, items,
        new PhotoDeepView.Core.Export.HtmlExportOptions { Title = summer, Fields = ["name", "date", "people", "description", "keywords"] }))
        .GetAwaiter().GetResult();
    Console.WriteLine($"Mini-site : {site}");
}

Directory.Delete(work, recursive: true);
Console.WriteLine($"Captures enregistrées dans {output}");
return;

void Pump(int rounds)
{
    for (var i = 0; i < rounds; i++)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(25);
    }
}

void Save(Window window, string name)
{
    Pump(5);
    var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Aucune image rendue.");
    using var stream = File.Create(Path.Combine(output, name));
#pragma warning disable CS0618 // format PNG par défaut, suffisant ici
    frame.Save(stream);
#pragma warning restore CS0618
    Console.WriteLine(name);
}

static string EnglishName(string french) => french switch
{
    "plage-coucher-de-soleil.jpg" => "beach-sunset.jpg",
    "plage-coucher-de-soleil-web.jpg" => "beach-sunset-web.jpg",
    "foret-brume.jpg" => "forest-mist.jpg",
    "montagne-neige.jpg" => "snowy-mountain.jpg",
    "astronaute.jpg" => "astronaut.jpg",
    "astronaute-portrait.jpg" => "astronaut-portrait.jpg",
    "photographe.jpg" => "photographer.jpg",
    "coucher-de-soleil.jpg" => "sunset.jpg",
    _ => french,
};

static async Task BuildDemoDatabaseAsync(string folder, string databasePath, bool english)
{
    string N(string french) => english ? EnglishName(french) : french;
    Directory.CreateDirectory(folder);
    Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
    var assets = Path.Combine(AppContext.BaseDirectory, "Assets");

    // Images de démonstration texturées (plasma), pour que l'empreinte visuelle ait du détail à comparer.
    void Scene(string name, string top, string bottom, int width = 1200, int height = 800)
    {
        using var image = new MagickImage($"plasma:{top}-{bottom}", (uint)width, (uint)height);
        image.Blur(0, 2);
        image.Format = MagickFormat.Jpeg;
        image.Quality = 88;
        image.Write(Path.Combine(folder, name));
    }

    Scene(N("plage-coucher-de-soleil.jpg"), "#f6a25b", "#2b4f81");
    using (var web = new MagickImage(Path.Combine(folder, N("plage-coucher-de-soleil.jpg"))))
    {
        web.Resize(600, 400);
        web.Quality = 75;
        web.Write(Path.Combine(folder, N("plage-coucher-de-soleil-web.jpg")));
    }
    Scene(N("foret-brume.jpg"), "#d9e2dc", "#24402e");
    Scene(N("montagne-neige.jpg"), "#ffffff", "#5a6f8c");
    File.Copy(Path.Combine(assets, "astronaut.jpg"), Path.Combine(folder, N("astronaute.jpg")));
    using (var flopped = new MagickImage(Path.Combine(assets, "astronaut.jpg")))
    {
        flopped.Flop();
        flopped.Write(Path.Combine(folder, N("astronaute-portrait.jpg")));
    }
    File.Copy(Path.Combine(assets, "cameraman.jpg"), Path.Combine(folder, N("photographe.jpg")));

    using var db = new PhotoDatabase(databasePath);
    await new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null, new VisionSettings(), null)
    {
        Fingerprinter = new VisualFingerprinter(),
        FaceDetector = FaceAnalyzer.Shared,
    }.RunAsync(folder);

    var descriptions = english ? new Dictionary<string, string>
    {
        ["beach-sunset.jpg"] = "Sunset over a beach: an orange sky melting into the blue of the sea.\nKeywords: beach, sunset, sea, sky.",
        ["beach-sunset-web.jpg"] = "Sunset over a beach, reduced version for the web.\nKeywords: beach, sunset.",
        ["forest-mist.jpg"] = "Forest in the morning mist, green and grey tones.\nKeywords: forest, mist, morning.",
        ["snowy-mountain.jpg"] = "Snowy peaks under a clear sky.\nKeywords: mountain, snow, sky.",
        ["astronaut.jpg"] = "Portrait of a smiling astronaut in an orange suit, American flag in the background.\nKeywords: astronaut, portrait, suit.",
        ["astronaut-portrait.jpg"] = "Astronaut in an orange suit, mirrored portrait.\nKeywords: astronaut, portrait.",
        ["photographer.jpg"] = "Black and white photographer behind a camera on a tripod, in a park.\nKeywords: photographer, tripod, black and white.",
    } : new Dictionary<string, string>
    {
        ["plage-coucher-de-soleil.jpg"] = "Coucher de soleil sur une plage : ciel orangé qui se fond dans le bleu de la mer.\nMots-clés : plage, coucher de soleil, mer, ciel.",
        ["plage-coucher-de-soleil-web.jpg"] = "Coucher de soleil sur une plage, version réduite pour le web.\nMots-clés : plage, coucher de soleil.",
        ["foret-brume.jpg"] = "Forêt dans la brume du matin, tons verts et gris.\nMots-clés : forêt, brume, matin.",
        ["montagne-neige.jpg"] = "Sommets enneigés sous un ciel clair.\nMots-clés : montagne, neige, ciel.",
        ["astronaute.jpg"] = "Portrait d'une astronaute souriante en combinaison orange, drapeau américain en arrière-plan.\nMots-clés : astronaute, portrait, combinaison.",
        ["astronaute-portrait.jpg"] = "Astronaute en combinaison orange, portrait retourné.\nMots-clés : astronaute, portrait.",
        ["photographe.jpg"] = "Photographe en noir et blanc derrière un appareil sur trépied, dans un parc.\nMots-clés : photographe, trépied, noir et blanc.",
    };
    // Dates, appareils et rendu de démonstration, pour que les statistiques aient quelque chose à montrer.
    string[] cameras = ["X-T5", "X100V", "iPhone 15 Pro"];
    var n = 0;
    foreach (var photo in db.Search(string.Empty).OrderBy(p => p.Path, StringComparer.Ordinal))
    {
        if (descriptions.TryGetValue(Path.GetFileName(photo.Path), out var text))
        {
            var bw = Path.GetFileName(photo.Path) == N("photographe.jpg");
            db.UpsertPhoto(photo with
            {
                Description = text, DescriptionModel = "qwen/qwen3-vl-8b", DescribedUtc = DateTimeOffset.UtcNow,
                TakenAt = new DateTimeOffset(2022 + n % 4, 1 + n * 2 % 12, 10, 14, 30, 0, TimeSpan.Zero),
                CameraModel = cameras[n % cameras.Length],
                ColorMode = bw ? PhotoDeepView.Core.Models.ColorMode.BlackAndWhite : PhotoDeepView.Core.Models.ColorMode.Color,
            });
            n++;
        }
    }
    // Une personne nommée ; l'autre visage de l'astronaute reste « à confirmer ».
    var astronaut = db.GetByPath(Path.Combine(folder, N("astronaute.jpg")))!;
    db.AssignFaces(db.GetFacesOfPhoto(astronaut.Id).Select(f => f.Id), db.GetOrCreatePerson("Eileen Collins"));
}
