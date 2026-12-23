using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Modèles d'IA intégrés… (2.12) : modèles que PhotoDeepView fait tourner lui-même, avec celui qui convient à cet
/// ordinateur. Télécharger, essayer, utiliser, supprimer. Un téléchargement continue si la fenêtre est fermée.
/// </summary>
public sealed class EmbeddedModelsWindow : Window
{
    private readonly MainViewModel _main;
    private readonly Action<EmbeddedModel> _use;
    private readonly Func<(string? Vision, string? Embedding)> _inUse;
    private readonly EmbeddedModelManager _models;
    private readonly TextBlock _advice = new() { TextWrapping = TextWrapping.Wrap, Text = L.T("Examen de cet ordinateur…") };
    private readonly TextBlock _folder = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly Button _changeFolder = new() { Content = L.T("Changer de dossier…") };
    private readonly List<Card> _cards = [];
    private CancellationTokenSource? _test;

    /// <param name="use">Ce que fait « Utiliser » : réglages enregistrés tout de suite, ou repris dans la fenêtre Paramètres.</param>
    /// <param name="inUse">Modèles utilisés actuellement.</param>
    /// <param name="machine">Description de l'ordinateur (tests) ; sinon, lue à l'ouverture.</param>
    public EmbeddedModelsWindow(MainViewModel main, Action<EmbeddedModel> use, Func<(string? Vision, string? Embedding)> inUse,
        Func<MachineInfo>? machine = null, EmbeddedModelManager? models = null)
    {
        _main = main;
        _use = use;
        _inUse = inUse;
        _models = models ?? EmbeddedModelManager.Shared;
        Title = L.T("Modèles d'IA intégrés");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 760;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var body = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        body.Children.Add(Text(L.T("PhotoDeepView peut faire tourner lui-même un modèle d'IA, sans LM Studio ni Ollama. Le modèle est téléchargé une fois depuis Hugging Face, seulement si vous le demandez ; ensuite tout se passe sur cet ordinateur, et vos photos ne le quittent pas.")));
        body.Children.Add(new Border { Background = new SolidColorBrush(Color.Parse("#203A7BD5")), CornerRadius = new CornerRadius(6), Padding = new Thickness(12), Child = _advice });
        AddSection(body, L.T("Décrire les photos"), EmbeddedModelKind.Vision);
        AddSection(body, L.T("Recherche en langage naturel"), EmbeddedModelKind.Embedding);

        body.Children.Add(Header(L.T("Dossier des modèles")));
        body.Children.Add(_folder);
        body.Children.Add(_changeFolder);
        _changeFolder.Click += async (_, _) => await ChangeFolderAsync();

        var close = new Button { Content = L.T("Fermer"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 10) };
        close.Click += (_, _) => Close();
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = body });
        Content = root;

        _models.Changed += OnModelChanged;
        Closed += (_, _) =>
        {
            _models.Changed -= OnModelChanged;
            _test?.Cancel();
        };
        Opened += async (_, _) => await ExamineAsync(machine ?? NativeRuntime.DescribeMachine);
        RefreshAll();
    }

    internal IReadOnlyList<Card> Cards => _cards;
    internal string AdviceText => _advice.Text ?? string.Empty;

    private static TextBlock Text(string text, double size = 13, double opacity = 1) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Opacity = opacity };

    private static TextBlock Header(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };

    private void AddSection(StackPanel body, string title, EmbeddedModelKind kind)
    {
        body.Children.Add(Header(title));
        foreach (var model in EmbeddedModelCatalog.All.Where(m => m.Kind == kind))
        {
            var card = new Card(this, model);
            _cards.Add(card);
            body.Children.Add(card.View);
        }
    }

    /// <summary>Mémoire et carte graphique : hors du fil de l'interface, le moteur met une seconde ou deux à se charger.</summary>
    private async Task ExamineAsync(Func<MachineInfo> read)
    {
        try
        {
            var machine = await Task.Run(read);
            var advice = EmbeddedModelAdvisor.Recommend(machine);
            _advice.Text = advice.Model is null ? advice.Reason : L.F("Conseillé pour cet ordinateur : {0}. {1}", advice.Model.Name, advice.Reason);
            foreach (var card in _cards) card.SetMachine(machine, advice.Model);
        }
        catch (Exception ex)
        {
            _advice.Text = Errors.Show(ex);
        }
    }

    private void OnModelChanged(EmbeddedModelState state) => Dispatcher.UIThread.Post(() =>
    {
        _cards.FirstOrDefault(c => c.Model.Id == state.Model.Id)?.Refresh();
        RefreshFolder();
    });

    private void RefreshAll()
    {
        foreach (var card in _cards) card.Refresh();
        RefreshFolder();
    }

    private void RefreshFolder()
    {
        _folder.Text = _models.Folder;
        _changeFolder.IsEnabled = !_models.IsDownloading;
    }

    private bool IsInUse(EmbeddedModel model)
    {
        var (vision, embedding) = _inUse();
        return model.Id == (model.Kind == EmbeddedModelKind.Vision ? vision : embedding);
    }

    private async Task InstallAsync(EmbeddedModel model)
    {
        // La suite s'exécute même si la fenêtre a été fermée entre-temps.
        if (!await _models.InstallAsync(model)) return;
        _use(model);
        RefreshAll();
    }

    private void Use(EmbeddedModel model)
    {
        _use(model);
        RefreshAll();
    }

    private async Task DeleteAsync(EmbeddedModel model, TextBlock message)
    {
        try
        {
            await EmbeddedEngine.Shared.UnloadAsync(); // Windows refuse d'effacer un fichier utilisé
            await Task.Run(() => _models.Delete(model));
        }
        catch (Exception ex)
        {
            message.Text = Errors.Show(ex, L.T("Suppression du modèle"));
            message.IsVisible = true;
        }
    }

    private async Task ChangeFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Dossier des modèles") });
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path) return;
        _main.SetEmbeddedModelsFolder(path);
        _models.Folder = path;
        await EmbeddedEngine.Shared.UnloadAsync();
        RefreshAll();
    }

    /// <summary>Un modèle : présentation, état, boutons.</summary>
    internal sealed class Card
    {
        private readonly EmbeddedModelsWindow _window;
        private readonly TextBlock _badge = new() { FontWeight = FontWeight.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _state = Text(string.Empty, 12);
        private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        private readonly ProgressBar _bar = new() { Maximum = 1, IsVisible = false };
        private bool _confirmDelete;
        private bool _testing;

        public Card(EmbeddedModelsWindow window, EmbeddedModel model)
        {
            _window = window;
            Model = model;
            var title = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10,
                Children = { new TextBlock { Text = model.Name, FontWeight = FontWeight.SemiBold, FontSize = 14 }, _badge },
            };
            var details = L.F("{0} Go à télécharger, environ {1} Go de mémoire quand il travaille. Licence {2}.",
                ModelDownloader.Gigabytes(model.DownloadSize), ModelDownloader.Gigabytes(model.MemoryNeeded), model.License);
            Download.Click += (_, _) => _ = _window.InstallAsync(Model);
            Stop.Click += (_, _) =>
            {
                if (_testing) _window._test?.Cancel();
                else _window._models.Cancel(Model);
            };
            UseIt.Click += (_, _) => _window.Use(Model);
            Test.Click += (_, _) => _ = TestAsync();
            Delete.Click += (_, _) => ConfirmDelete();
            View = new Border
            {
                BorderBrush = new SolidColorBrush(Color.Parse("#40808080")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        title, Text(Describe(model)), Text(details, 12, 0.7), _bar, _state,
                        new WrapPanel { Children = { Download, UseIt, Test, Stop, Delete } },
                        _result,
                    },
                },
            };
        }

        public EmbeddedModel Model { get; }
        public Border View { get; }
        internal Button Download { get; } = Action(string.Empty);
        internal Button UseIt { get; } = Action(L.T("Utiliser ce modèle"));
        internal Button Test { get; } = Action(L.T("Tester"));
        internal Button Stop { get; } = Action(L.T("Arrêter"));
        internal Button Delete { get; } = Action(string.Empty);
        internal string Badge => _badge.Text ?? string.Empty;
        internal string State => _state.Text ?? string.Empty;

        private static Button Action(string text) => new() { Content = text, Margin = new Thickness(0, 0, 8, 0) };

        private static string Describe(EmbeddedModel model) => model.Kind == EmbeddedModelKind.Embedding
            ? L.T("Comprend le sens d'une phrase, en français comme en anglais, pour retrouver les photos que vous décrivez.")
            : model.Id switch
            {
                EmbeddedModelCatalog.LightId => L.T("Le plus rapide. Descriptions plus simples, avec plus d'erreurs de détail."),
                EmbeddedModelCatalog.MediumId => L.T("Bon équilibre entre la vitesse et la qualité des descriptions."),
                _ => L.T("Les descriptions les plus justes et les plus détaillées. Demande un Mac récent ou une bonne carte graphique."),
            };

        public void SetMachine(MachineInfo machine, EmbeddedModel? advised)
        {
            if (Model.Kind != EmbeddedModelKind.Vision) return;
            var (text, color) = advised?.Id == Model.Id
                ? (L.T("Conseillé pour cet ordinateur"), "#2E9E5B")
                : EmbeddedModelAdvisor.Fit(Model, machine) switch
                {
                    ModelFit.Comfortable => (string.Empty, "#808080"),
                    ModelFit.Tight => (L.T("Un peu juste pour cet ordinateur"), "#E08A00"),
                    _ => (L.T("Trop gros pour cet ordinateur"), "#D13438"),
                };
            _badge.Text = text;
            _badge.Foreground = new SolidColorBrush(Color.Parse(color));
        }

        public void Refresh()
        {
            var state = _window._models.StateOf(Model);
            var installed = state.Status == EmbeddedModelStatus.Installed;
            var busy = state.Status is EmbeddedModelStatus.Downloading or EmbeddedModelStatus.Verifying;
            var used = installed && _window.IsInUse(Model);
            var culture = CultureInfo.CurrentCulture;
            _bar.IsVisible = busy || _testing;
            _bar.IsIndeterminate = _testing || state.Status == EmbeddedModelStatus.Verifying;
            _bar.Value = state.Progress?.Fraction ?? 0;
            _state.Text = state switch
            {
                _ when _testing => L.T("Essai en cours. Le premier peut durer : le modèle est d'abord chargé en mémoire."),
                { Status: EmbeddedModelStatus.Verifying } => L.T("Contrôle du fichier reçu…"),
                { Status: EmbeddedModelStatus.Downloading, Progress: { } p } => p.BytesPerSecond > 0
                    ? L.F("{0} Go sur {1} ({2} Mo/s, encore {3} min). Vous pouvez fermer cette fenêtre.", ModelDownloader.Gigabytes(p.Done), ModelDownloader.Gigabytes(p.Total),
                        (p.BytesPerSecond / 1e6).ToString("0.0", culture), Math.Ceiling((p.Total - p.Done) / p.BytesPerSecond / 60).ToString("0", culture))
                    : L.F("{0} Go sur {1}.", ModelDownloader.Gigabytes(p.Done), ModelDownloader.Gigabytes(p.Total)),
                { Status: EmbeddedModelStatus.Downloading } => L.T("Connexion…"),
                { Error.Length: > 0 } => state.Error,
                { Status: EmbeddedModelStatus.Installed } => used ? L.T("✓ Installé et utilisé") : L.T("Installé"),
                { HasPartial: true } => L.T("Téléchargement interrompu : il reprendra où il en était."),
                _ => string.Empty,
            };
            _state.IsVisible = _state.Text.Length > 0;
            Download.IsVisible = !installed && !busy;
            Download.Content = state.HasPartial ? L.T("Reprendre le téléchargement") : L.T("Télécharger et utiliser");
            UseIt.IsVisible = installed && !used && !_testing;
            Test.IsVisible = installed && !_testing;
            Stop.IsVisible = busy || _testing;
            Delete.IsVisible = !busy && !_testing && (installed || state.HasPartial);
            _confirmDelete = false;
            Delete.Content = L.T("Supprimer");
        }

        private void ConfirmDelete()
        {
            if (!_confirmDelete)
            {
                _confirmDelete = true;
                Delete.Content = _window.IsInUse(Model)
                    ? L.T("Confirmer : ce modèle est utilisé, l'IA ne marchera plus sans lui")
                    : L.F("Confirmer la suppression ({0} Go)", ModelDownloader.Gigabytes(Model.DownloadSize));
                return;
            }
            _ = _window.DeleteAsync(Model, _result);
        }

        private async Task TestAsync()
        {
            if (_window._test is not null) return; // un essai à la fois
            using var stop = _window._test = new CancellationTokenSource();
            _testing = true;
            _result.IsVisible = false;
            Refresh();
            try
            {
                _result.Text = Model.Kind == EmbeddedModelKind.Embedding
                    ? L.F("Le modèle fonctionne (vecteurs de {0} nombres).", await MainViewModel.TryEmbeddedSearchModelAsync(Model, stop.Token))
                    : Report(await _window._main.TryEmbeddedModelAsync(Model, stop.Token));
            }
            catch (OperationCanceledException)
            {
                _result.Text = L.T("Essai arrêté.");
            }
            catch (Exception ex)
            {
                _result.Text = Errors.Show(ex, L.T("Essai du modèle intégré"));
            }
            finally
            {
                _window._test = null;
                _testing = false;
                _result.IsVisible = true;
                Refresh();
            }
        }

        private static string Report((string Answer, string Photo, EmbeddedRun Run) test)
        {
            var culture = CultureInfo.CurrentCulture;
            var seconds = test.Run.Answer.TotalSeconds;
            var processor = test.Run.GpuLayers > 0 ? L.T("avec la carte graphique") : L.T("avec le processeur seul");
            return L.F("{0} s pour cette photo ({1}), soit environ {2} h pour 1000 photos. Chargement du modèle : {3} s.",
                       seconds.ToString("0.0", culture), processor, (seconds * 1000 / 3600).ToString("0.0", culture), test.Run.Load.TotalSeconds.ToString("0.0", culture))
                   + "\n\n" + test.Photo + "\n" + test.Answer;
        }
    }
}
