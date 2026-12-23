using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.VisualTree;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.App.Controls;
using Avalonia.Controls.Primitives;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.App.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType DatabaseFileType = new(L.T("Base PhotoDeepView")) { Patterns = ["*.db"] };

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Chat.Lines.CollectionChanged += (_, _) => ChatScroll.ScrollToEnd();
                vm.NatureAnalysisSuggested += (_, count) => RunSafely(() => AskNatureAnalysisAsync(count));
                vm.OfflinePreviewsSuggested += (_, count) => RunSafely(() => AskOfflinePreviewsAsync(count));
                vm.PropertyChanged += (_, e) =>
                {
                    // Le menu n'est construit qu'une fois : on met seulement à jour la liste des bases récentes,
                    // après la fin de l'événement en cours (remplacer le menu pendant un clic fait planter macOS).
                    if (e.PropertyName == nameof(MainViewModel.Settings))
                    {
                        Avalonia.Threading.Dispatcher.UIThread.Post(UpdateRecentMenu);
                    }
                };
                BuildMenu();
            }
        };
        // Recherche par image : une photo déposée sur la liste (depuis le Finder, l'Explorateur, un navigateur…).
        ResultsList.AddHandler(DragDrop.DragOverEvent, ResultsList_DragOver);
        ResultsList.AddHandler(DragDrop.DropEvent, ResultsList_Drop);
        TrackShownRows();
        InitFilterUi();
    }

    /// <summary>Ligne affichée par chaque case de la liste principale (les cases sont recyclées au défilement).</summary>
    private readonly Dictionary<Control, PhotoItemViewModel> _shownRows = [];

    /// <summary>
    /// 2.10.14 : chaque ligne sait si elle est à l'écran. Une vignette demandée par une ligne qui a disparu au défilement
    /// avant son tour n'est plus lue ; les lignes qui viennent d'apparaître passent en premier.
    /// </summary>
    private void TrackShownRows()
    {
        ResultsList.ContainerPrepared += (_, e) =>
        {
            if (_shownRows.Remove(e.Container, out var previous)) previous.MarkHidden();
            if (e.Container.DataContext is PhotoItemViewModel item)
            {
                _shownRows[e.Container] = item;
                item.MarkShown();
                (DataContext as MainViewModel)?.OnRowShown(item);
            }
        };
        ResultsList.ContainerClearing += (_, e) =>
        {
            if (_shownRows.Remove(e.Container, out var previous)) previous.MarkHidden();
        };
    }

    private static readonly FilePickerFileType ImageFileType = new(L.T("Images"))
    {
        Patterns = ["*.jpg", "*.jpeg", "*.png", "*.tif", "*.tiff", "*.heic", "*.heif", "*.webp", "*.bmp", "*.gif",
            "*.dng", "*.cr2", "*.cr3", "*.nef", "*.arw", "*.raf", "*.orf", "*.rw2", "*.pef", "*.srw"],
    };

    /// <summary>Fichier › Chercher par image… : choisir une photo, dans la base ou non.</summary>
    private async Task SearchByImageAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.MenuSearchByImage,
            FileTypeFilter = [ImageFileType, FilePickerFileTypes.All],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            await Vm.ShowSimilarToFileAsync(path);
        }
    }

    private SeriesWindow? _seriesWindow;

    /// <summary>Fichier › Séries et projets… (fenêtre non modale, une seule à la fois).</summary>
    private void ShowSeriesWindow()
    {
        if (_seriesWindow is { } open)
        {
            open.Activate();
            open.RefreshSeries();
            return;
        }
        _seriesWindow = new SeriesWindow(Vm);
        _seriesWindow.Closed += (_, _) => _seriesWindow = null;
        _seriesWindow.Show(this);
    }

    private KeywordsWindow? _keywordsWindow;

    /// <summary>Fichier › Mots-clés… (fenêtre non modale, une seule à la fois).</summary>
    private void ShowKeywordsWindow()
    {
        if (_keywordsWindow is { } open)
        {
            open.Activate();
            RunSafely(() => open.ReloadAsync(sync: true));
            return;
        }
        _keywordsWindow = new KeywordsWindow(Vm);
        _keywordsWindow.Closed += (_, _) => _keywordsWindow = null;
        _keywordsWindow.Show(this);
    }

    private FilesCheckWindow? _filesCheckWindow;

    /// <summary>Fichier › Vérifier les fichiers… (fenêtre non modale, une seule à la fois).</summary>
    /// <summary>2.6 : fenêtre « Recherche avancée » (critères techniques).</summary>
    private void Advanced_Click(object? sender, RoutedEventArgs e) => RunSafely(async () =>
    {
        var (cameras, lenses) = Vm.GetTechnicalChoices();
        if (await new AdvancedSearchWindow(Vm.AdvancedFilter, cameras, lenses).ShowDialog<Core.Search.TechnicalFilter?>(this) is { } filter)
        {
            await Vm.ApplyAdvancedFilterAsync(filter);
        }
    });

    private PriorityWindow? _priorityWindow;

    private void Priorities_Click(object? sender, RoutedEventArgs e) => ShowPriorityWindow();

    private void ShowPriorityWindow()
    {
        if (_priorityWindow is { } open)
        {
            open.Activate();
            return;
        }
        _priorityWindow = new PriorityWindow(Vm);
        _priorityWindow.Closed += (_, _) => _priorityWindow = null;
        _priorityWindow.Show(this);
    }

    private void ShowFilesCheckWindow()
    {
        if (_filesCheckWindow is { } open)
        {
            open.Activate();
            RunSafely(open.CheckAsync);
            return;
        }
        _filesCheckWindow = new FilesCheckWindow(Vm);
        _filesCheckWindow.Closed += (_, _) => _filesCheckWindow = null;
        _filesCheckWindow.Show(this);
    }

    /// <summary>Clic droit › Ajouter un mot-clé… : un mot-clé du thésaurus, ou un nouveau, pour les photos choisies.</summary>
    private void AddKeyword_Click(object? sender, RoutedEventArgs e) => RunSafely(async () =>
    {
        var items = SelectedPhotos();
        if (items.Count == 0) return;
        IReadOnlyList<Core.Storage.KeywordNode> nodes;
        using (var db = new Core.Storage.PhotoDatabase(Vm.DatabasePath)) nodes = db.GetKeywordTree();
        var pick = await new KeywordPickerWindow(L.T("Ajouter un mot-clé"),
            L.F("Mot-clé à ajouter à {0} photo(s) :", items.Count), nodes, new HashSet<long>(), false, true).ShowDialog<KeywordPick?>(this);
        if (pick is null) return;
        using (var db = new Core.Storage.PhotoDatabase(Vm.DatabasePath))
        {
            var id = pick.NewName is { } name ? db.CreateKeyword(name) : pick.KeywordId;
            if (id is not { } keywordId) return;
            var added = db.AddKeywordToPhotos(keywordId, items.Select(i => i.Photo.Id).ToList());
            Vm.Status = L.F("Mot-clé ajouté à {0} photo(s).", added);
        }
        if (Vm.SelectedItem is { } selected) await Vm.Detail.LoadAsync(selected.Photo.Id);
        if (_keywordsWindow is { } open) await open.ReloadAsync(sync: false);
    });

    /// <summary>Clic droit › Textes de publication… : légende, réseaux et texte alternatif des photos choisies.</summary>
    private void PublishTexts_Click(object? sender, RoutedEventArgs e)
    {
        var items = SelectedPhotos();
        if (items.Count == 0) return;
        new PublishTextsWindow(Vm, items.Take(200).ToList()).Show(this);
    }

    /// <summary>Fiche › Plus d'options… : la fenêtre des textes de publication pour la photo affichée.</summary>
    private void PublishTextsFromDetail_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.SelectedItem is not { } item) return;
        var window = new PublishTextsWindow(Vm, [item]);
        window.Closed += async (_, _) =>
        {
            if (Vm.SelectedItem?.Photo.Id == item.Photo.Id) await Vm.Detail.LoadAsync(item.Photo.Id);
        };
        window.Show(this);
    }

    private async void CopyPublish_Click(object? sender, RoutedEventArgs e)
    {
        var text = (sender as Control)?.Tag switch
        {
            "caption" => Vm.Detail.PublishCaption,
            "social" => Vm.Detail.PublishSocial,
            _ => Vm.Detail.PublishAlt,
        };
        if (!string.IsNullOrEmpty(text) && Clipboard is { } clipboard)
        {
            await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, text);
        }
    }

    /// <summary>Clic droit ou fiche › Tirages et ventes… : la fenêtre de suivi de la photo.</summary>
    private void ManagePrints_Click(object? sender, RoutedEventArgs e)
    {
        var photo = sender is MenuItem ? SelectedPhotos().FirstOrDefault()?.Photo : Vm.Detail.Photo;
        if (photo is null) return;
        new PrintsWindow(Vm, photo).Show(this);
    }

    private List<PhotoItemViewModel> SelectedPhotos() => ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().ToList() ?? [];

    private void AddToSeries_Click(object? sender, RoutedEventArgs e) => RunSafely(async () =>
    {
        var items = SelectedPhotos();
        if (items.Count == 0) return;
        var name = await new AddToSeriesWindow(Vm.GetSeries(), items.Count).ShowDialog<string?>(this);
        if (name is null) return;
        try
        {
            Vm.AddToSeries(name, items.Select(i => i.Photo.Id).ToList());
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            Vm.Status = ex.Message;
        }
        _seriesWindow?.RefreshSeries();
    });

    private void RemoveFromSeries_Click(object? sender, RoutedEventArgs e)
    {
        Vm.RemoveFromShownSeries(SelectedPhotos());
        _seriesWindow?.RefreshSeries(Vm.ShownSeries?.Id);
    }

    private void MoveUpInSeries_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedPhotos().FirstOrDefault() is { } item) Vm.MoveInShownSeries(item, -1);
    }

    private void MoveDownInSeries_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedPhotos().FirstOrDefault() is { } item) Vm.MoveInShownSeries(item, 1);
    }

    private static readonly FilePickerFileType ArchiveFileType = new(L.T("Archive PhotoDeepView"))
    {
        Patterns = ["*" + Core.Backup.DatabaseArchive.Extension],
    };

    /// <summary>Fichier › Sauvegarde et transfert › Exporter une archive… (base et description, sans les photos).</summary>
    private async Task ExportArchiveAsync()
    {
        var name = Path.GetFileNameWithoutExtension(Vm.DatabasePath) + "-" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.MenuExportArchive,
            SuggestedFileName = name + Core.Backup.DatabaseArchive.Extension,
            DefaultExtension = Core.Backup.DatabaseArchive.Extension.TrimStart('.'),
            FileTypeChoices = [ArchiveFileType],
            ShowOverwritePrompt = false,
        });
        if (file?.TryGetLocalPath() is { } path) await Vm.ExportArchiveAsync(path, AboutWindow.AppVersion);
    }

    /// <summary>Fichier › Sauvegarde et transfert › Exporter une archive à partager… (2.9).</summary>
    private async Task ExportSharedArchiveAsync()
    {
        if (Vm.IsRunning)
        {
            Vm.Status = L.T("Une tâche est déjà en cours : attendez qu'elle se termine.");
            return;
        }
        var options = await new ShareArchiveWindow(Vm.PhotoCount(), Vm.Results.Select(r => r.PhotoId).ToList(),
            ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().Select(i => i.Photo.Id).ToList() ?? []).ShowDialog<Core.Backup.ShareOptions?>(this);
        if (options is null) return;
        var name = L.T("partage") + "-" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L.T("Exporter une archive à partager"),
            SuggestedFileName = name + Core.Backup.DatabaseArchive.Extension,
            DefaultExtension = Core.Backup.DatabaseArchive.Extension.TrimStart('.'),
            FileTypeChoices = [ArchiveFileType],
            ShowOverwritePrompt = false,
        });
        if (file?.TryGetLocalPath() is { } path) await Vm.ExportSharedArchiveAsync(path, AboutWindow.AppVersion, options);
    }

    /// <summary>Fichier › Sauvegarde et transfert › Importer une archive… : dossiers à adapter, puis base à remplacer ou à créer.</summary>
    private async Task ImportArchiveAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.MenuImportArchive,
            FileTypeFilter = [ArchiveFileType, FilePickerFileTypes.All],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } archive) return;
        // 2.9 : archive chiffrée, déchiffrée dans un fichier temporaire effacé après l'import.
        string? decrypted = null;
        if (Core.Backup.ArchiveCrypto.IsEncrypted(archive))
        {
            for (var attempt = 0; decrypted is null; attempt++)
            {
                var password = await new TextPromptWindow(L.T("Archive chiffrée"),
                    attempt == 0 ? L.T("Cette archive est protégée par un mot de passe :") : L.T("Mot de passe incorrect, ou archive abîmée. Réessayez :"),
                    string.Empty, L.T("Ouvrir")) { IsPassword = true }.ShowDialog<string?>(this);
                if (password is null) return;
                try
                {
                    Vm.Status = L.T("Déchiffrement de l'archive…");
                    decrypted = await MainViewModel.DecryptArchiveAsync(archive, password);
                }
                catch (Core.Backup.WrongPasswordException)
                {
                    Vm.Status = L.T("Mot de passe incorrect, ou archive abîmée.");
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    Vm.Status = L.F("Importation impossible : {0}", ex.Message);
                    return;
                }
            }
            archive = decrypted;
        }
        try
        {
            await ImportArchiveFileAsync(archive);
        }
        finally
        {
            if (decrypted is not null)
            {
                try
                {
                    File.Delete(decrypted);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private async Task ImportArchiveFileAsync(string archive)
    {
        Core.Backup.ArchiveManifest manifest;
        try
        {
            manifest = Core.Backup.DatabaseArchive.ReadManifest(archive);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            Vm.Status = ex.Message;
            return;
        }
        var choice = await new ImportArchiveWindow(manifest, Vm.DatabasePath, archive, Vm).ShowDialog<ImportChoice?>(this);
        if (choice is null) return;
        var destination = Vm.DatabasePath;
        if (!choice.ReplaceCurrent)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = Strings.MenuNewDatabase,
                SuggestedFileName = Path.GetFileNameWithoutExtension(manifest.DatabaseName) + "-importee.db",
                DefaultExtension = "db",
                FileTypeChoices = [DatabaseFileType],
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            if (File.Exists(path))
            {
                Vm.Status = L.T("Ce fichier existe déjà. Choisissez un nouveau nom, ou « Remplacer la base ouverte ».");
                return;
            }
            destination = path;
        }
        if (await Vm.ImportArchiveAsync(archive, destination, choice.Mappings, choice.AllowNetworkPaths) is null && manifest.Previews > 0)
        {
            Vm.ImportPreviews(archive);
        }
        _seriesWindow?.RefreshSeries();
    }

    /// <summary>Menu contextuel « Photos semblables » : la première photo sélectionnée sert de référence.</summary>
    private void SimilarPhotos_Click(object? sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().FirstOrDefault() is not { } item) return;
        RunSafely(() => Vm.ShowSimilarAsync(item.Photo));
    }

    private static string? DroppedFile(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).FirstOrDefault(p => p is not null && File.Exists(p));

    private void ResultsList_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DroppedFile(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void ResultsList_Drop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (DroppedFile(e) is { } path) RunSafely(() => Vm.ShowSimilarToFileAsync(path));
    }

    private MainViewModel Vm => (MainViewModel)DataContext!;

    // ---------- Web (2.0) ----------

    /// <summary>Ouvre une adresse de la section « Web » de la fiche dans le navigateur (http et https seulement).</summary>
    private void WebLink_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is not WebLinkItem link) return;
        if (!Uri.TryCreate(link.Url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return;
        RunSafely(async () => await Launcher.LaunchUriAsync(uri));
    }

    private void ShowWebOriginal_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.Detail.WebOriginalId is { } id) Vm.ShowPhotos([id], L.T("original de l'image du web"));
    }

    private void RejectWebOriginal_Click(object? sender, RoutedEventArgs e) => RunSafely(() => Vm.SetWebOriginalAsync(Vm.Detail.PhotoId, null));

    private void ResetWebOriginal_Click(object? sender, RoutedEventArgs e) => RunSafely(() => Vm.SetWebOriginalAsync(Vm.Detail.PhotoId, null, reset: true));

    private void ShowWebCandidates_Click(object? sender, RoutedEventArgs e) => Vm.ShowWebCandidates(Vm.Detail.PhotoId);

    private void ShowWebCopies_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.Detail.WebCopies.Count > 0) Vm.ShowPhotos(Vm.Detail.WebCopies, L.T("images du web de cette photo"));
    }

    /// <summary>Clic droit avec deux photos sélectionnées, une image du web et une photo de la bibliothèque : les lier.</summary>
    private void LinkWebOriginal_Click(object? sender, RoutedEventArgs e) => Vm.Status = Vm.LinkWebOriginal(SelectedPhotos());

    private void ShowWebSites() => new WebSitesWindow(Vm).Show(this);

    /// <summary>Bouton « seulement » du filtre « Emplacements ».</summary>
    private void LocationOnly_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is LocationItem item) Vm.ShowOnlyLocation(item);
    }

    private bool _closing;

    /// <summary>
    /// Fermeture : la fenêtre attend que la tâche de fond s'arrête et que la base soit refermée proprement
    /// (Cmd+Q sur macOS passe aussi par ici), puis se ferme pour de bon.
    /// </summary>
    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || e.Cancel || DataContext is not MainViewModel vm) return;
        e.Cancel = true;
        _closing = true;
        // 2.10.3 : une question ou une fenêtre encore ouverte (Personnes, chat…) empêchait parfois la fenêtre de se
        // fermer : il fallait quitter une deuxième fois. On les ferme d'abord.
        foreach (var owned in OwnedWindows.ToList())
        {
            try { owned.Close(); } catch (InvalidOperationException) { }
        }
        IsEnabled = false;
        vm.Status = L.T("Fermeture : arrêt de la tâche en cours et fermeture de la base…");
        // 2.10.11 : la fermeture peut durer quelques secondes (tâche en cours, base refermée proprement) : on le dit.
        var notice = ClosingNotice();
        try
        {
            notice.Show(this);
            await vm.ShutdownAsync(TimeSpan.FromSeconds(20));
        }
        finally
        {
            try { notice.Close(); } catch (InvalidOperationException) { }
            Close();
            // Quitter pour de bon, même si une autre fenêtre est restée ouverte.
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        }
    }

    /// <summary>Petite fenêtre « Fermeture en cours, patientez… », au milieu de la fenêtre principale.</summary>
    private static Window ClosingNotice() => new()
    {
        Title = "PhotoDeepView",
        SizeToContent = SizeToContent.WidthAndHeight,
        CanResize = false,
        ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner,
        Content = new StackPanel
        {
            Margin = new Thickness(28, 20),
            Spacing = 12,
            MinWidth = 280,
            Children =
            {
                new TextBlock { Text = L.T("Fermeture en cours, patientez…"), FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new ProgressBar { IsIndeterminate = true },
            },
        },
    };

    private readonly NativeMenu _recentMenu = new();
    private NativeMenuItem? _recentItem;
    private List<string> _shownRecent = [];
    private bool _menuBuilt;

    /// <summary>
    /// Menu « Fichier », construit une seule fois. Sur macOS il apparaît dans la barre de menus du système,
    /// sous Windows en haut de la fenêtre.
    /// </summary>
    private void BuildMenu()
    {
        if (_menuBuilt) return;
        _menuBuilt = true;

        var newDb = new NativeMenuItem(Strings.MenuNewDatabase) { Gesture = new KeyGesture(Key.N, PlatformCommand) };
        newDb.Click += (_, _) => RunSafely(NewDatabaseAsync);
        var openDb = new NativeMenuItem(Strings.MenuOpenDatabase) { Gesture = new KeyGesture(Key.O, PlatformCommand) };
        openDb.Click += (_, _) => RunSafely(OpenDatabaseAsync);
        var settings = new NativeMenuItem(Strings.MenuSettings) { Gesture = new KeyGesture(Key.OemComma, PlatformCommand) };
        settings.Click += (_, _) => RunSafely(ShowSettingsAsync);
        var prepare = new NativeMenuItem(Strings.MenuPrepareSemanticSearch);
        prepare.Click += (_, _) => RunSafely(() => Vm.PrepareSemanticSearchCommand.ExecuteAsync(null));
        // 2.4 : la passe IA, quand on veut (après une passe rapide, la nuit…).
        var describeMissing = new NativeMenuItem(Strings.MenuDescribeMissing);
        describeMissing.Click += (_, _) => RunSafely(() => Vm.DescribeMissingCommand.ExecuteAsync(null));
        var analyzeAll = new NativeMenuItem(Strings.MenuAnalyzeAllContent);
        analyzeAll.Click += (_, _) => RunSafely(ConfirmAnalyzeAllAsync);
        var duplicates = new NativeMenuItem(Strings.MenuDuplicates);
        var nature = new NativeMenuItem(Strings.MenuAnalyzeNature);
        nature.Click += (_, _) => RunSafely(Vm.AnalyzeNatureAsync);
        duplicates.Click += (_, _) => ShowDuplicates();
        var people = new NativeMenuItem(Strings.MenuPeople);
        people.Click += (_, _) => ShowPeople();
        var searchByImage = new NativeMenuItem(Strings.MenuSearchByImage);
        searchByImage.Click += (_, _) => RunSafely(SearchByImageAsync);
        var series = new NativeMenuItem(Strings.MenuSeries);
        series.Click += (_, _) => ShowSeriesWindow();
        var colorSearch = new NativeMenuItem(Strings.MenuColorSearch);
        colorSearch.Click += (_, _) => new ColorSearchWindow(Vm).Show(this);
        var webSites = new NativeMenuItem(Strings.MenuWebSites);
        webSites.Click += (_, _) => ShowWebSites();
        var timeline = new NativeMenuItem(Strings.MenuTimeline);
        timeline.Click += (_, _) => new TimelineWindow(Vm).Show(this);
        var sales = new NativeMenuItem(Strings.MenuSales);
        sales.Click += (_, _) => new SalesWindow(Vm).Show(this);
        var translate = new NativeMenuItem(Strings.MenuTranslate);
        translate.Click += (_, _) => RunSafely(() => new TranslateWindow(Vm).ShowDialog(this));
        var keywords = new NativeMenuItem(Strings.MenuKeywords);
        keywords.Click += (_, _) => ShowKeywordsWindow();
        var checkFiles = new NativeMenuItem(Strings.MenuCheckFiles);
        checkFiles.Click += (_, _) => ShowFilesCheckWindow();
        var exportArchive = new NativeMenuItem(Strings.MenuExportArchive);
        exportArchive.Click += (_, _) => RunSafely(ExportArchiveAsync);
        var importArchive = new NativeMenuItem(Strings.MenuImportArchive);
        importArchive.Click += (_, _) => RunSafely(ImportArchiveAsync);
        // 2.6 : sauvegarde du travail humain, corbeille, priorités de l'IA.
        var humanWork = new NativeMenuItem(L.T("Travail humain…"));
        humanWork.Click += (_, _) => new HumanWorkWindow(Vm).Show(this);
        var trash = new NativeMenuItem(L.T("Corbeille…"));
        trash.Click += (_, _) => new TrashWindow(Vm).Show(this);
        var priorities = new NativeMenuItem(L.T("Priorités de la description par l'IA…"));
        priorities.Click += (_, _) => ShowPriorityWindow();
        // 2.8 : comparer les descriptions quand on change de modèle.
        var compare = new NativeMenuItem(L.T("Comparer les descriptions entre modèles…"));
        compare.Click += (_, _) => ShowCompareWindow();
        var describeShown = new NativeMenuItem(L.T("Décrire d'abord les photos affichées"));
        describeShown.Click += (_, _) => RunSafely(() => Vm.DescribeFirstAsync(Vm.Results.Select(r => r.PhotoId).ToList()));
        // 2.7 : table de correspondance des emplacements.
        var locations = new NativeMenuItem(L.T("Emplacements des photos…"));
        locations.Click += (_, _) => new LocationMappingWindow(Vm).Show(this);
        // 2.9 : archive à partager (anonymisée, chiffrée, avec aperçus).
        var shareArchive = new NativeMenuItem(L.T("Exporter une archive à partager…"));
        shareArchive.Click += (_, _) => RunSafely(ExportSharedArchiveAsync);
        var backup = new NativeMenuItem(Strings.MenuBackup) { Menu = new NativeMenu { exportArchive, shareArchive, importArchive, new NativeMenuItemSeparator(), humanWork, locations } };
        var slideshow = new NativeMenuItem(Strings.MenuSlideshow);
        slideshow.Click += (_, _) => ShowViewer(play: true);
        // 2.2 : durée des réponses par modèle et par serveur, et test de vitesse.
        var benchmark = new NativeMenuItem(Strings.MenuBenchmark);
        benchmark.Click += (_, _) => new BenchmarkWindow(Vm,
            ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().Select(i => i.Photo.Path).ToList() ?? []).Show(this);
        // 2.12 : modèles d'IA téléchargés et exécutés par PhotoDeepView.
        var embeddedModels = new NativeMenuItem(L.T("Modèles d'IA intégrés…"));
        embeddedModels.Click += (_, _) => ShowEmbeddedModels();
        var statistics = new NativeMenuItem(Strings.MenuStatistics);
        statistics.Click += (_, _) => RunSafely(() => new StatisticsWindow(Vm.DatabasePath).ShowDialog(this));
        var exportPdf = new NativeMenuItem(Strings.MenuExportPdf);
        exportPdf.Click += (_, _) => RunSafely(() => ExportAsync(ExportKind.ContactSheet));
        var exportCsv = new NativeMenuItem(Strings.MenuExportCsv);
        exportCsv.Click += (_, _) => RunSafely(() => ExportAsync(ExportKind.Csv));
        var exportHtml = new NativeMenuItem(Strings.MenuExportHtml);
        exportHtml.Click += (_, _) => RunSafely(() => ExportAsync(ExportKind.Html));
        var exportCopy = new NativeMenuItem(Strings.MenuExportCopy);
        exportCopy.Click += (_, _) => RunSafely(() => ExportAsync(ExportKind.Copy));
        // 2.2 : impression de la planche-contact (sélection ou liste affichée).
        var print = new NativeMenuItem(Strings.MenuPrint) { Gesture = new KeyGesture(Key.P, PlatformCommand) };
        print.Click += (_, _) => RunSafely(() => ExportAsync(ExportKind.ContactSheet, print: true));
        var export = new NativeMenuItem(Strings.MenuExport) { Menu = new NativeMenu { exportPdf, exportCsv, exportHtml, exportCopy } };
        var quit = new NativeMenuItem(Strings.MenuQuit) { Gesture = new KeyGesture(Key.Q, PlatformCommand) };
        quit.Click += (_, _) => Close();
        _recentItem = new NativeMenuItem(Strings.MenuRecentDatabases) { Menu = _recentMenu };

        var file = new NativeMenu
        {
            newDb,
            openDb,
            _recentItem,
            new NativeMenuItemSeparator(),
            webSites,
            new NativeMenuItemSeparator(),
            describeMissing,
            describeShown,
            priorities,
            compare,
            prepare,
            analyzeAll,
            nature,
            translate,
            searchByImage,
            colorSearch,
            timeline,
            duplicates,
            people,
            series,
            keywords,
            sales,
            slideshow,
            statistics,
            benchmark,
            export,
            print,
            backup,
            checkFiles,
            trash,
            embeddedModels,
            settings,
            new NativeMenuItemSeparator(),
            quit,
        };
        UpdateRecentMenu();
        var bar = new NativeMenu { new NativeMenuItem(Strings.MenuFile) { Menu = file } };
        // Menu Aide sur toutes les plateformes. Sur macOS, « À propos » est aussi dans le menu
        // de l'application (App.axaml.cs), mais ce menu n'est pas toujours visible quand
        // l'exécutable est lancé hors d'un paquet .app.
        var about = new NativeMenuItem(Strings.MenuAbout);
        about.Click += (_, _) => RunSafely(ShowAboutAsync);
        // Vérification des mises à jour : uniquement sur demande, jamais automatiquement.
        var updates = new NativeMenuItem(Strings.MenuCheckUpdates);
        updates.Click += (_, _) => RunSafely(() => new UpdateWindow().ShowDialog(this));
        // Journal des erreurs (2.1) : ouvre son dossier, pour lire le détail d'une erreur ou l'envoyer.
        var errorLog = new NativeMenuItem(Strings.MenuErrorLog);
        errorLog.Click += (_, _) =>
        {
            var problem = Core.Platform.FileLauncher.OpenFolder(MainViewModel.OpenErrorLogFolder());
            if (problem is not null) Vm.Status = problem;
        };
        bar.Add(new NativeMenuItem(Strings.MenuHelp) { Menu = new NativeMenu { updates, errorLog, new NativeMenuItemSeparator(), about } });
        NativeMenu.SetMenu(this, bar);
    }

    /// <summary>Met à jour, sans remplacer le menu, la liste des bases récentes.</summary>
    private void UpdateRecentMenu()
    {
        if (DataContext is not MainViewModel vm || _recentItem is null) return;
        var recent = vm.Settings.RecentDatabases;
        if (recent.SequenceEqual(_shownRecent)) return;
        _shownRecent = [.. recent];

        _recentMenu.Items.Clear();
        foreach (var path in recent)
        {
            var item = new NativeMenuItem(path);
            item.Click += (_, _) => ShowError(Vm.OpenDatabase(path, create: false));
            _recentMenu.Items.Add(item);
        }
        _recentItem.IsEnabled = recent.Count > 0;
    }

    /// <summary>Une erreur dans une action du menu s'affiche dans la barre d'état au lieu de fermer l'application.</summary>
    private async void RunSafely(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Vm.Status = Errors.Show(ex);
        }
    }

    private static KeyModifiers PlatformCommand => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private EmbeddedModelsWindow? _embeddedModelsWindow;

    private void ShowEmbeddedModels()
    {
        if (_embeddedModelsWindow is { } open)
        {
            open.Activate();
            return;
        }
        _embeddedModelsWindow = new EmbeddedModelsWindow(Vm, Vm.UseEmbeddedModel, () => Vm.EmbeddedModelsInUse);
        _embeddedModelsWindow.Closed += (_, _) => _embeddedModelsWindow = null;
        _embeddedModelsWindow.Show(this);
    }

    /// <summary>2.12 : au tout premier lancement, propose une fois un modèle adapté à l'ordinateur. Rien n'est téléchargé sans clic.</summary>
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (DataContext is MainViewModel vm && vm.ShouldProposeEmbeddedModel())
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(ShowEmbeddedModels, Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    private async Task ShowSettingsAsync()
    {
        var window = new SettingsWindow
        {
            Main = Vm,
            DataContext = new SettingsViewModel(Vm.Settings, MainViewModel.DataFolder, Vm.DatabasePath, Vm.GetExclusions())
            {
                CurrentSettings = () => Vm.Settings,
            },
        };
        if (await window.ShowDialog<AppSettings?>(this) is { } result)
        {
            var svm = (SettingsViewModel)window.DataContext!;
            Vm.UpdateExclusions(svm.AddedExclusions, svm.RemovedExclusions);
            var previousModel = Vm.CurrentDescriptionModel;
            Vm.ApplySettings(result);
            // 2.8 : changement de modèle de description, proposer la comparaison plutôt qu'une redescription aveugle.
            Vm.SuggestComparisonAfterModelChange(previousModel);
            if (svm.CleanupAfterSave) await CleanupExcludedByRulesAsync();
        }
    }

    /// <summary>2.11 : photos déjà indexées que les règles d'indexation écartent : proposées pour la corbeille.</summary>
    private async Task CleanupExcludedByRulesAsync()
    {
        var ids = await Vm.FindExcludedByRulesAsync();
        if (ids.Count == 0)
        {
            Vm.Status = Strings.RulesCleanupNone;
            return;
        }
        var window = new RedescribeWindow(Strings.RulesCleanupTitle, string.Format(Strings.RulesCleanupMessage, ids.Count),
            Strings.RulesCleanupDetail, string.Empty, 0, Strings.RulesCleanupAction, Strings.RulesCleanupAction, string.Empty);
        if (await window.ShowDialog<RedescribeChoice>(this) == RedescribeChoice.KeepUserEdited) Vm.TrashExcludedByRules(ids);
    }

    private async Task NewDatabaseAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.MenuNewDatabase,
            SuggestedFileName = "PhotoDeepView.db",
            DefaultExtension = "db",
            FileTypeChoices = [DatabaseFileType],
            ShowOverwritePrompt = false,
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            ShowError(Vm.OpenDatabase(path, create: true));
        }
    }

    private async Task OpenDatabaseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.MenuOpenDatabase,
            FileTypeFilter = [DatabaseFileType, FilePickerFileTypes.All],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            ShowError(Vm.OpenDatabase(path, create: false));
        }
    }

    private void ShowError(string? error)
    {
        if (error is not null) Vm.Status = error;
    }

    /// <summary>Touche Suppr (ou Retour arrière sur Mac) : supprimer la sélection de l'index, en proposant les deux choix.</summary>
    private void ResultsList_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ShowViewer(play: false);
            return;
        }
        if (e.Key is Key.Delete or Key.Back)
        {
            e.Handled = true;
            RunSafely(() => ConfirmDeleteSelectionAsync(null));
        }
    }

    private void DeleteFromIndex_Click(object? sender, RoutedEventArgs e) =>
        RunSafely(() => ConfirmDeleteSelectionAsync(DeleteChoice.Delete));

    private void DeleteAndExclude_Click(object? sender, RoutedEventArgs e) =>
        RunSafely(() => ConfirmDeleteSelectionAsync(DeleteChoice.DeleteAndExclude));

    /// <summary>Demande confirmation, puis supprime de l'index les photos sélectionnées (Cmd/Ctrl ou Maj + clic pour en choisir plusieurs).</summary>
    private async Task ConfirmDeleteSelectionAsync(DeleteChoice? only)
    {
        var items = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().ToList() ?? [];
        if (items.Count == 0) return;

        var message = items.Count == 1
            ? L.F("Supprimer « {0} » de l'index ?", items[0].FileName)
            : L.F("Supprimer {0} photos de l'index ?", items.Count);
        var choice = await new DeleteWindow(message, only).ShowDialog<DeleteChoice>(this);
        if (choice != DeleteChoice.Cancel)
        {
            Vm.DeleteFromIndex(items, exclude: choice == DeleteChoice.DeleteAndExclude);
        }
    }

    /// <summary>Montre la photo (la première sélectionnée) dans le Finder ou l'Explorateur.</summary>
    private void RevealInFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().FirstOrDefault() is not { } item) return;
        if (Core.Platform.FileLauncher.Reveal(item.Photo.Path) is { } error) Vm.Status = error;
    }

    /// <summary>Ouvre les photos sélectionnées avec l'application par défaut du système (dix au plus).</summary>
    private void OpenFile_Click(object? sender, RoutedEventArgs e)
    {
        var items = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().ToList() ?? [];
        string? error = null;
        foreach (var item in items.Take(Core.Platform.FileLauncher.MaxOpenAtOnce))
        {
            error ??= Core.Platform.FileLauncher.Open(item.Photo.Path);
        }
        if (error is not null) Vm.Status = error;
        else if (items.Count > Core.Platform.FileLauncher.MaxOpenAtOnce)
        {
            Vm.Status = L.F("Seules les {0} premières photos sélectionnées ont été ouvertes.", Core.Platform.FileLauncher.MaxOpenAtOnce);
        }
    }

    /// <summary>2.6 : les photos sélectionnées sont décrites par l'IA avant les autres.</summary>
    private void DescribeFirst_Click(object? sender, RoutedEventArgs e)
    {
        var ids = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().Select(i => i.Photo.Id).ToList() ?? [];
        if (Vm.IsRunning)
        {
            Vm.Status = L.T("Une tâche de fond est déjà en cours : attendez qu'elle se termine, ou arrêtez-la, avant d'en lancer une autre.");
            return;
        }
        RunSafely(() => Vm.DescribeFirstAsync(ids));
    }

    private void CompareDescriptions_Click(object? sender, RoutedEventArgs e) => ShowCompareWindow();

    /// <summary>Fenêtre de comparaison des descriptions (2.8), avec la sélection comme choix possible.</summary>
    private void ShowCompareWindow() => new DescriptionCompareWindow(Vm,
        ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().Select(i => i.Photo.Id).ToList() ?? []).Show(this);

    private void AiDescription_Click(object? sender, RoutedEventArgs e) => RunSafely(() => AnalyzeSelectionAsync(AnalysisPart.Description));
    private void AiElements_Click(object? sender, RoutedEventArgs e) => RunSafely(() => AnalyzeSelectionAsync(AnalysisPart.Elements));
    private void AiBoth_Click(object? sender, RoutedEventArgs e) =>
        RunSafely(() => AnalyzeSelectionAsync(AnalysisPart.Description, AnalysisPart.Elements));

    /// <summary>2.13 : montre ce qui existe déjà et laisse choisir le modèle, puis lance l'analyse des photos sélectionnées.</summary>
    private async Task AnalyzeSelectionAsync(params AnalysisPart[] parts)
    {
        var items = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().ToList() ?? [];
        if (items.Count == 0) return;
        if (Vm.IsRunning)
        {
            Vm.Status = L.T("Une tâche de fond est déjà en cours : attendez qu'elle se termine, ou arrêtez-la, avant d'en lancer une autre.");
            return;
        }
        var states = await Vm.GetAnalysisStatesAsync(items.Select(i => i.PhotoId).ToList());
        if (states.Count == 0) return;
        var window = new AnalysisWindow(states, parts, items.Count == 1 ? items[0].FileName : null,
            listed => Vm.GetAnalysisModels(listed), Vm.ListServerModelsAsync);
        if (await window.ShowDialog<AnalysisRequest?>(this) is { } request) await Vm.RunAnalysisAsync(request);
    }

    private void RestorePreviousVersion_Click(object? sender, RoutedEventArgs e) => RunSafely(ConfirmRestorePreviousAsync);

    private async Task ConfirmRestorePreviousAsync()
    {
        var ids = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().Select(i => i.PhotoId).ToList() ?? [];
        if (ids.Count == 0) return;
        var label = L.T("Revenir à la version précédente");
        var choice = await new RedescribeWindow(label, L.F("Remettre la version d'avant la dernière analyse pour {0} photo(s) ?", ids.Count),
            L.T("La description, le contenu détaillé, ou les deux s'ils ont été refaits ensemble. La version actuelle est gardée : refaire la même commande la remet."),
            string.Empty, 0, label, label, label).ShowDialog<RedescribeChoice>(this);
        if (choice != RedescribeChoice.Cancel) Vm.RestorePreviousVersions(ids);
    }

    /// <summary>Analyse détaillée de toutes les photos qui n'ont pas encore d'inventaire (reprend après un arrêt).</summary>
    /// <summary>
    /// 2.10.2 : des photos n'ont pas de nature d'après leurs métadonnées. Lire leurs images n'est jamais lancé sans
    /// accord : maintenant, plus tard (Fichier › Déterminer la nature des photos), ou ne plus le proposer.
    /// </summary>
    private async Task AskNatureAnalysisAsync(int count)
    {
        var window = new RedescribeWindow(Strings.NatureAskTitle, string.Format(Strings.NatureAskMessage, count), Strings.NatureAskDetail,
            string.Empty, 1, Strings.NatureAskNow, Strings.NatureAskNow, Strings.NatureAskNever) { CancelLabel = Strings.NatureAskLater };
        switch (await window.ShowDialog<RedescribeChoice>(this))
        {
            case RedescribeChoice.KeepUserEdited:
                await Vm.AnalyzeNatureAsync();
                break;
            case RedescribeChoice.All:
                Vm.DeclineNatureAnalysis();
                break;
        }
    }

    /// <summary>2.10.2 : beaucoup d'aperçus hors ligne manquent ; les préparer lit les fichiers, donc on demande.</summary>
    private async Task AskOfflinePreviewsAsync(int count)
    {
        var window = new RedescribeWindow(Strings.PreviewsAskTitle, string.Format(Strings.PreviewsAskMessage, count), Strings.PreviewsAskDetail,
            string.Empty, 1, Strings.PreviewsAskNow, Strings.PreviewsAskNow, Strings.PreviewsAskNever) { CancelLabel = Strings.NatureAskLater };
        switch (await window.ShowDialog<RedescribeChoice>(this))
        {
            case RedescribeChoice.KeepUserEdited:
                await Vm.ComputePendingPreviewsAsync();
                break;
            case RedescribeChoice.All:
                Vm.SetOfflinePreviews(false);
                break;
        }
    }

    private async Task ConfirmAnalyzeAllAsync()
    {
        if (Vm.IsRunning)
        {
            Vm.Status = L.T("Une tâche de fond est déjà en cours : attendez qu'elle se termine, ou arrêtez-la, avant d'en lancer une autre.");
            return;
        }
        var ids = Vm.IdsWithoutElements();
        if (ids.Count == 0)
        {
            Vm.Status = Strings.AnalyzeContentNothingLeft;
            return;
        }
        await ConfirmAndAnalyzeAsync(ids, string.Format(Strings.AnalyzeContentAll, ids.Count));
    }

    private async Task ConfirmAndAnalyzeAsync(IReadOnlyList<long> ids, string message)
    {
        var edited = Vm.CountUserEditedElements(ids);
        var window = new RedescribeWindow(Strings.AnalyzeContentTitle, message, Strings.AnalyzeContentDetail,
            string.Format(Strings.AnalyzeContentEditedWarning, edited, ids.Count), edited,
            Strings.AnalyzeContentAction, Strings.AnalyzeContentKeepEdited, Strings.AnalyzeContentOverwrite);
        var choice = await window.ShowDialog<RedescribeChoice>(this);
        if (choice != RedescribeChoice.Cancel)
        {
            await Vm.AnalyzeContentAsync(ids, overwriteUserEdited: choice == RedescribeChoice.All);
        }
    }

    /// <summary>Fenêtre « À propos » (menu Aide, et menu de l'application sur macOS).</summary>
    private DuplicatesWindow? _duplicatesWindow;

    /// <summary>Ouvre (ou ramène au premier plan) la fenêtre des doublons.</summary>
    private void ShowDuplicates()
    {
        if (_duplicatesWindow is { } open)
        {
            open.Activate();
            _ = ((DuplicatesViewModel)open.DataContext!).RefreshAsync();
            return;
        }
        _duplicatesWindow = new DuplicatesWindow(new DuplicatesViewModel(Vm));
        _duplicatesWindow.Closed += (_, _) => _duplicatesWindow = null;
        _duplicatesWindow.Show(this);
    }

    /// <summary>
    /// Export (planche-contact PDF, CSV, copie) des photos sélectionnées ou de toute la liste affichée.
    /// Seul le fichier ou le dossier choisi par l'utilisateur est écrit ; les photos ne sont jamais modifiées.
    /// </summary>
    private async Task ExportAsync(ExportKind kind, bool print = false)
    {
        var selected = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().Select(i => i.Photo.Id).ToList() ?? [];
        var listed = Vm.Results.Select(i => i.PhotoId).ToList();
        if (selected.Count == 0 && listed.Count == 0)
        {
            Vm.Status = Strings.ExportNothing;
            return;
        }
        var title = Vm.SelectedCollection?.Name ?? (string.IsNullOrWhiteSpace(Vm.SearchText) ? L.T("Planche-contact") : Vm.SearchText.Trim());
        if (await new ExportWindow(kind, selected.Count, listed.Count, title, Vm.Settings.ExportFields, Vm.Settings.ContactSheetLongText)
                .ShowDialog<ExportRequest?>(this) is not { } request) return;
        if (kind != ExportKind.Copy) Vm.RememberExportChoice(request.Fields, (int)request.Sheet.Description);
        var collection = Vm.SelectedCollection?.Name;
        var ids = request.UseSelection ? selected : listed;
        // Même ordre que la liste affichée.
        if (request.UseSelection) ids = [.. listed.Where(ids.Contains).Concat(ids.Where(id => !listed.Contains(id)))];

        if (kind == ExportKind.Copy)
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Strings.MenuExportCopy });
            if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder) return;
            await Vm.CopyPhotosAsync(ids, folder, request.IncludeSidecars);
            return;
        }

        if (kind == ExportKind.Html)
        {
            var parents = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Strings.ExportHtmlFolder });
            if (parents.Count == 0 || parents[0].TryGetLocalPath() is not { } parent) return;
            await Vm.ExportHtmlAsync(ids, parent, new HtmlExportOptions { Title = request.Title, Fields = request.Fields }, collection);
            return;
        }

        var pdf = kind == ExportKind.ContactSheet;
        if (pdf && print)
        {
            var printPath = Path.Combine(MainViewModel.PrintFolder(),
                SafeFileName(request.Sheet.Title) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".pdf");
            await Vm.ExportContactSheetAsync(ids, printPath, request.Sheet, collection, print: true);
            return;
        }
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = pdf ? Strings.MenuExportPdf : Strings.MenuExportCsv,
            SuggestedFileName = SafeFileName(pdf ? request.Sheet.Title : title) + (pdf ? ".pdf" : ".csv"),
            DefaultExtension = pdf ? "pdf" : "csv",
            FileTypeChoices = [pdf ? new FilePickerFileType("PDF") { Patterns = ["*.pdf"] } : new FilePickerFileType("CSV") { Patterns = ["*.csv"] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        if (pdf) await Vm.ExportContactSheetAsync(ids, path, request.Sheet, collection);
        else await Vm.ExportCsvAsync(ids, path, request.Fields, collection);
    }

    private void ViewList_Click(object? sender, RoutedEventArgs e) => Vm.IsGridView = false;
    private void ViewGrid_Click(object? sender, RoutedEventArgs e) => Vm.IsGridView = true;

    private void ExportPdf_Click(object? sender, RoutedEventArgs e) => RunSafely(() => ExportAsync(ExportKind.ContactSheet));
    private void ExportCsv_Click(object? sender, RoutedEventArgs e) => RunSafely(() => ExportAsync(ExportKind.Csv));
    private void ExportHtml_Click(object? sender, RoutedEventArgs e) => RunSafely(() => ExportAsync(ExportKind.Html));
    private void ExportCopy_Click(object? sender, RoutedEventArgs e) => RunSafely(() => ExportAsync(ExportKind.Copy));

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return clean.Length == 0 ? "export" : clean[..Math.Min(clean.Length, 80)];
    }

    private PeopleWindow? _peopleWindow;

    /// <summary>Ouvre (ou ramène au premier plan) la fenêtre Personnes.</summary>
    private void ShowPeople()
    {
        if (_peopleWindow is { } open)
        {
            open.Activate();
            _ = ((PeopleViewModel)open.DataContext!).RefreshAsync();
            return;
        }
        _peopleWindow = new PeopleWindow(new PeopleViewModel(Vm));
        _peopleWindow.Closed += (_, _) => _peopleWindow = null;
        _peopleWindow.Show(this);
    }

    /// <summary>
    /// Visionneuse plein écran sur la liste affichée, à partir de la photo sélectionnée (ou de la première).
    /// Double-clic, Entrée, clic droit › Afficher en plein écran, ou Fichier › Diaporama.
    /// </summary>
    private void ShowViewer(bool play)
    {
        var photos = new LazyPhotoList(Vm.Results.ToList()); // 2.11 : fiches lues au fil du défilement
        if (photos.Count == 0)
        {
            Vm.Status = Strings.ViewerEmpty;
            return;
        }
        var start = ResultsList.SelectedItems?.OfType<PhotoItemViewModel>().FirstOrDefault() is { } selected
            ? Math.Max(0, Vm.Results.IndexOf(selected))
            : 0;
        var viewer = new ViewerWindow(photos, start, play, Vm.Settings.SlideshowSeconds, Vm.RememberSlideshowSeconds);
        viewer.Show(this);
    }

    private void ResultsList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual v && v.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not null) ShowViewer(play: false);
    }

    private void ViewFullScreen_Click(object? sender, RoutedEventArgs e) => ShowViewer(play: false);
    private void StartSlideshow_Click(object? sender, RoutedEventArgs e) => ShowViewer(play: true);

    public async Task ShowAboutAsync() => await new AboutWindow().ShowDialog(this);

    /// <summary>Entrée envoie le message du chat.</summary>
    private void ChatInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm.Chat.SendCommand.CanExecute(null))
        {
            Vm.Chat.SendCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>« Enregistrer… » : la recherche affichée devient une collection intelligente.</summary>
    private async void SaveCollection_Click(object? sender, RoutedEventArgs e)
    {
        var name = await new TextPromptWindow(Strings.SaveCollectionTitle, Strings.SaveCollectionMessage,
            Vm.SelectedCollection?.Name ?? Vm.SearchText, Strings.SaveCollectionOk).ShowDialog<string?>(this);
        if (name is not null) Vm.SaveCurrentSearchAsCollection(name);
    }

    private async void DeleteCollection_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.SelectedCollection is not { } collection) return;
        var choice = await new RedescribeWindow(Strings.DeleteCollectionTitle,
            string.Format(Strings.DeleteCollectionMessage, collection.Name), Strings.DeleteCollectionDetail, string.Empty, 0,
            Strings.DeleteCollectionOk, Strings.DeleteCollectionOk, Strings.DeleteCollectionOk).ShowDialog<RedescribeChoice>(this);
        if (choice != RedescribeChoice.Cancel) Vm.DeleteCollection(collection);
    }

    /// <summary>« Ajouter un dossier… » : un ou plusieurs dossiers à indexer.</summary>
    private async void BrowsePhotos_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.AddPhotoFolder,
            AllowMultiple = true,
        });
        foreach (var folder in folders)
        {
            if (folder.TryGetLocalPath() is { } path) Vm.AddPhotoFolder(path);
        }
    }
}
