using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Series;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Séries et projets : les séries de l'utilisateur, et des séances proposées (date, lieu, appareil, personnes)
/// qu'il transforme en série s'il le veut. Rien n'est créé sans lui ; supprimer une série ne touche pas aux photos.
/// Fenêtre non modale : « Afficher dans la liste » montre les photos dans la fenêtre principale.
/// </summary>
public sealed class SeriesWindow : Window
{
    private readonly MainViewModel _main;
    private readonly ListBox _series = new() { SelectionMode = SelectionMode.Single };
    private readonly ListBox _proposals = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBox _note = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60, PlaceholderText = L.T("Note (lieu d'exposition, format des tirages…)") };
    private readonly TextBlock _seriesInfo = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 };
    private readonly TextBlock _proposalInfo = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12 };
    private readonly NumericUpDown _gap = new() { Minimum = 1, Maximum = 24, Increment = 1, Value = 2, FormatString = "0", Width = 130 };
    private readonly NumericUpDown _minPhotos = new() { Minimum = 2, Maximum = 50, Increment = 1, Value = 4, FormatString = "0", Width = 130 };
    private readonly HashSet<string> _ignored = [];
    public TabControl Tabs { get; } = new();

    public SeriesWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Séries et projets");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 620;
        MinWidth = 520;
        MinHeight = 420;

        _series.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<PhotoSeries>((s, _) => s is null ? new TextBlock() : new StackPanel
        {
            Margin = new Thickness(0, 2),
            Children =
            {
                new TextBlock { Text = s.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = L.F("{0} photo(s)", s.Count) + (s.Note.Length > 0 ? " · " + s.Note.ReplaceLineEndings(" ") : string.Empty),
                    FontSize = 12, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis },
            },
        });
        _proposals.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SessionProposal>((p, _) => p is null ? new TextBlock() : new StackPanel
        {
            Margin = new Thickness(0, 2),
            Children =
            {
                new TextBlock { Text = p.Name, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = p.Details, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap },
            },
        });

        Tabs.Items.Add(new TabItem { Header = L.T("Mes séries"), Content = BuildSeriesTab() });
        Tabs.Items.Add(new TabItem { Header = L.T("Séances proposées"), Content = BuildProposalsTab() });
        Content = new DockPanel { Margin = new Thickness(16), Children = { Tabs } };
        Opened += async (_, _) =>
        {
            RefreshSeries();
            await RefreshProposalsAsync();
        };
    }

    private Control BuildSeriesTab()
    {
        _series.SelectionChanged += (_, _) =>
        {
            _note.Text = (_series.SelectedItem as PhotoSeries)?.Note ?? string.Empty;
        };
        _series.DoubleTapped += (_, _) => ShowSelectedSeries();
        var show = new Button { Content = L.T("Afficher dans la liste"), Classes = { "accent" } };
        show.Click += (_, _) => ShowSelectedSeries();
        var rename = new Button { Content = L.T("Renommer…") };
        rename.Click += async (_, _) =>
        {
            if (_series.SelectedItem is not PhotoSeries s) return;
            var name = await new TextPromptWindow(L.T("Renommer la série"), L.T("Nouveau nom :"), s.Name, L.T("Renommer")).ShowDialog<string?>(this);
            if (name is null) return;
            Run(db => db.RenameSeries(s.Id, name));
            RefreshSeries(s.Id);
        };
        var saveNote = new Button { Content = L.T("Enregistrer la note") };
        saveNote.Click += (_, _) =>
        {
            if (_series.SelectedItem is not PhotoSeries s) return;
            Run(db => db.SetSeriesNote(s.Id, _note.Text ?? string.Empty));
            RefreshSeries(s.Id);
        };
        var delete = new Button { Content = L.T("Supprimer la série…") };
        delete.Click += async (_, _) =>
        {
            if (_series.SelectedItem is not PhotoSeries s) return;
            var choice = await new RedescribeWindow(L.T("Supprimer la série"),
                L.F("Supprimer la série « {0} » ?", s.Name),
                L.T("Seule la série est supprimée : ses photos restent dans la base et sur le disque."),
                string.Empty, 0, L.T("Supprimer la série"), L.T("Supprimer la série"), L.T("Supprimer la série")).ShowDialog<RedescribeChoice>(this);
            if (choice == RedescribeChoice.Cancel) return;
            Run(db => db.DeleteSeries(s.Id));
            if (_main.ShownSeries?.Id == s.Id) _main.ShowPhotos([], L.F("série « {0} » supprimée", s.Name));
            RefreshSeries();
        };
        var order = new Button { Content = L.T("Proposer un ordre…") };
        order.Click += (_, _) =>
        {
            if (_series.SelectedItem is not PhotoSeries s) return;
            var window = new ExhibitionOrderWindow(_main, s);
            window.Closed += (_, _) => RefreshSeries(s.Id);
            window.Show(this);
        };
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { show, order, rename, delete } };
        var help = new TextBlock
        {
            Text = L.T("Pour ajouter des photos : sélectionnez-les dans la liste, puis clic droit › Ajouter à une série… Quand une série est affichée, le clic droit propose aussi de retirer des photos ou de les déplacer, et les exports suivent son ordre."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { buttons, _note, saveNote, _seriesInfo, help } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        return new DockPanel { Margin = new Thickness(0, 10, 0, 0), Children = { bottom, _series } };
    }

    private Control BuildProposalsTab()
    {
        _proposals.DoubleTapped += (_, _) => ShowSelectedProposal();
        var show = new Button { Content = L.T("Afficher dans la liste") };
        show.Click += (_, _) => ShowSelectedProposal();
        var create = new Button { Content = L.T("Créer la série…"), Classes = { "accent" } };
        create.Click += async (_, _) =>
        {
            if (_proposals.SelectedItem is not SessionProposal p) return;
            var name = await new TextPromptWindow(L.T("Créer une série"), L.F("Nom de la série ({0} photos) :", p.PhotoIds.Count), p.Name, L.T("Créer")).ShowDialog<string?>(this);
            if (name is null) return;
            try
            {
                _main.AddToSeries(name, p.PhotoIds);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                _proposalInfo.Text = ex.Message;
                return;
            }
            RefreshSeries();
            await RefreshProposalsAsync();
        };
        var ignore = new Button { Content = L.T("Ignorer") };
        ignore.Click += (_, _) =>
        {
            if (_proposals.SelectedItem is not SessionProposal p) return;
            _ignored.Add(Key(p));
            if (_proposals.ItemsSource is IEnumerable<SessionProposal> all) _proposals.ItemsSource = all.Where(x => x != p).ToList();
        };
        var recompute = new Button { Content = L.T("Recalculer") };
        recompute.Click += async (_, _) => await RefreshProposalsAsync();
        var rules = new WrapPanel
        {
            ItemSpacing = 8, LineSpacing = 8,
            Children =
            {
                new TextBlock { Text = L.T("Nouvelle séance après un écart de (heures) :"), VerticalAlignment = VerticalAlignment.Center },
                _gap,
                new TextBlock { Text = L.T("Photos au moins :"), VerticalAlignment = VerticalAlignment.Center },
                _minPhotos,
                recompute,
            },
        };
        var intro = new TextBlock
        {
            Text = L.T("PhotoDeepView regroupe les photos prises lors d'une même sortie : même jour, sans long écart, au même endroit si elles sont géolocalisées. Calcul local, sans IA. Rien n'est créé tant que vous ne choisissez pas « Créer la série… ». Les photos déjà rangées dans une série ne sont plus proposées."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 10), Children = { intro, rules } };
        DockPanel.SetDock(top, Dock.Top);
        var bottom = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(0, 10, 0, 0),
            Children = { new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { create, show, ignore } }, _proposalInfo },
        };
        DockPanel.SetDock(bottom, Dock.Bottom);
        return new DockPanel { Children = { top, bottom, _proposals } };
    }

    private static string Key(SessionProposal p) => string.Join(',', p.PhotoIds);

    private void ShowSelectedSeries()
    {
        if (_series.SelectedItem is PhotoSeries s) _main.ShowSeries(s);
    }

    private void ShowSelectedProposal()
    {
        if (_proposals.SelectedItem is SessionProposal p) _main.ShowPhotos(p.PhotoIds, p.Name);
    }

    private void Run(Action<PhotoDatabase> action)
    {
        try
        {
            using var db = new PhotoDatabase(_main.DatabasePath);
            action(db);
            _seriesInfo.Text = string.Empty;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _seriesInfo.Text = ex.Message;
        }
    }

    public void RefreshSeries(long? select = null)
    {
        var list = _main.GetSeries();
        _series.ItemsSource = list;
        _series.SelectedItem = list.FirstOrDefault(s => s.Id == select) ?? list.FirstOrDefault();
        if (list.Count == 0) _seriesInfo.Text = L.T("Aucune série pour l'instant. Créez-en une depuis une séance proposée, ou avec clic droit › Ajouter à une série… sur des photos.");
    }

    public async Task RefreshProposalsAsync()
    {
        _proposalInfo.Text = L.T("Recherche des séances…");
        var rules = new SessionRules { MaxGap = TimeSpan.FromHours((double)(_gap.Value ?? 2)), MinPhotos = (int)(_minPhotos.Value ?? 4) };
        var path = _main.DatabasePath;
        var language = L.Language;
        var proposals = await Task.Run(() =>
        {
            using var scope = L.Use(language);
            using var db = new PhotoDatabase(path);
            return SessionSuggester.Suggest(db.GetSessionPhotos(), db.PhotosInSeries(), rules);
        });
        var shown = proposals.Where(p => !_ignored.Contains(Key(p))).ToList();
        _proposals.ItemsSource = shown;
        _proposalInfo.Text = shown.Count == 0
            ? L.T("Aucune séance à proposer (il faut des photos datées, qui ne sont pas déjà dans une série).")
            : L.F("{0} séance(s) proposée(s), de la plus récente à la plus ancienne.", shown.Count);
    }
}
