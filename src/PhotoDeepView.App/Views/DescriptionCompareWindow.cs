using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Comparison;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>Ligne de la liste des propositions : case à cocher et écart avec la description en place.</summary>
public sealed partial class ProposalRow(DescriptionProposal proposal) : ObservableObject
{
    public DescriptionProposal Proposal { get; } = proposal;
    public WordDiffResult Diff { get; } = WordDiff.Compute(proposal.OldDescription, proposal.Description);

    [ObservableProperty] public partial bool IsChecked { get; set; }

    public string Summary => L.F("{0} % identique · {1} → {2}", Math.Round(Diff.Similarity * 100).ToString(CultureInfo.CurrentCulture),
        Proposal.OldModel ?? L.T("modèle inconnu"), Proposal.Model);

    public string Flags => string.Join(" · ", new[]
    {
        Proposal.UserEdited ? L.T("corrigée à la main") : null,
        Proposal.Outdated ? L.T("dépassée : la description a changé depuis") : null,
    }.OfType<string>());
}

/// <summary>
/// Fichier › Comparer les descriptions entre modèles (2.8). En haut, le modèle actuel rédige des propositions pour
/// des photos déjà décrites ; au milieu, l'ancienne et la nouvelle description côte à côte, différences en couleur ;
/// en bas, prendre les nouvelles ou garder les anciennes, par lot ou photo par photo. Les fiches corrigées à la main
/// ne sont jamais remplacées par lot, et le dernier lot accepté peut être annulé.
/// </summary>
public sealed class DescriptionCompareWindow : Window
{
    private readonly MainViewModel _main;
    private readonly IReadOnlyList<long> _selected;
    private readonly ComboBox _source = new() { MinWidth = 360 };
    private readonly CheckBox _includeEdited = new() { Content = L.T("Inclure les fiches corrigées à la main") };
    private readonly TextBlock _sourceInfo = new() { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _propose = new() { Content = L.T("Rédiger les propositions"), Classes = { "accent" } };
    private readonly ComboBox _sort = new();
    private readonly ListBox _list = new();
    private readonly Image _image = new() { MaxHeight = 220, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _photoTitle = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _oldTitle = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _newTitle = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly SelectableTextBlock _oldText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly SelectableTextBlock _newText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _acceptOne = new() { Content = L.T("Prendre la nouvelle") };
    private readonly Button _rejectOne = new() { Content = L.T("Garder l'ancienne") };
    private readonly Button _revert = new();
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private List<ProposalRow> _rows = [];
    private PhotoItemViewModel? _shown;

    private sealed record Source(string Label, Func<bool, IReadOnlyList<long>> Ids)
    {
        public override string ToString() => Label;
    }

    public DescriptionCompareWindow(MainViewModel main, IReadOnlyList<long> selectedIds)
    {
        _main = main;
        _selected = selectedIds;
        Title = L.T("Comparer les descriptions entre modèles");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 1100;
        Height = 760;
        MinWidth = 760;
        MinHeight = 520;

        var help = new TextBlock
        {
            Text = L.T("Vous avez changé de modèle d'IA ? Faites rédiger une nouvelle description par le modèle actuel, puis comparez-la à l'ancienne. Rien n'est remplacé tant que vous ne l'avez pas choisi ; les fiches corrigées à la main ne sont jamais remplacées par lot, et le dernier lot accepté peut être annulé."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75,
        };
        var model = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(main.CurrentDescriptionModel)
                ? L.T("Aucun modèle d'IA n'est choisi : réglez-le dans les Paramètres.")
                : L.F("Modèle actuel : {0}", main.CurrentDescriptionModel),
            FontWeight = FontWeight.SemiBold,
        };
        _source.SelectionChanged += (_, _) => UpdateSourceInfo();
        _includeEdited.IsCheckedChanged += (_, _) => UpdateSourceInfo();
        _propose.Click += async (_, _) => await ProposeAsync();

        _sort.ItemsSource = new[] { L.T("Les plus différentes d'abord"), L.T("Par nom de fichier") };
        _sort.SelectedIndex = 0;
        _sort.SelectionChanged += (_, _) => Refresh();

        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ProposalRow>((row, _) =>
        {
            if (row is null) return new TextBlock();
            var check = new CheckBox { VerticalAlignment = VerticalAlignment.Top, [!ToggleButton.IsCheckedProperty] = new Avalonia.Data.Binding(nameof(ProposalRow.IsChecked)) };
            var text = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = row.Proposal.FileName, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = row.Summary, FontSize = 12, Opacity = 0.75, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = row.Flags, FontSize = 12, Foreground = Brushes.DarkOrange, IsVisible = row.Flags.Length > 0, TextWrapping = TextWrapping.Wrap },
                },
            };
            return new DockPanel { Margin = new Thickness(0, 2), Children = { check, text } };
        });
        _list.SelectionChanged += (_, _) => ShowSelected();

        _acceptOne.Click += async (_, _) => await AcceptSelectedAsync();
        _rejectOne.Click += (_, _) =>
        {
            if (_list.SelectedItem is not ProposalRow row) return;
            _info.Text = _main.RejectProposals([row.Proposal.PhotoId]);
        };

        var checkAll = new Button { Content = L.T("Tout cocher") };
        checkAll.Click += (_, _) => SetChecks(_ => true);
        var checkNone = new Button { Content = L.T("Tout décocher") };
        checkNone.Click += (_, _) => SetChecks(_ => false);
        var checkUnedited = new Button { Content = L.T("Cocher les fiches non corrigées") };
        checkUnedited.Click += (_, _) => SetChecks(r => !r.Proposal.UserEdited && !r.Proposal.Outdated);
        var acceptChecked = new Button { Content = L.T("Prendre les nouvelles (cochées)"), Classes = { "accent" } };
        acceptChecked.Click += async (_, _) => await AcceptCheckedAsync();
        var rejectChecked = new Button { Content = L.T("Garder les anciennes (cochées)") };
        rejectChecked.Click += (_, _) =>
        {
            var ids = Checked().Select(r => r.Proposal.PhotoId).ToList();
            if (ids.Count > 0) _info.Text = _main.RejectProposals(ids);
        };
        _revert.Click += async (_, _) => await RevertAsync();

        var top = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                help,
                model,
                new WrapPanel
                {
                    ItemSpacing = 8, LineSpacing = 8,
                    Children = { new TextBlock { Text = L.T("Photos à comparer :"), VerticalAlignment = VerticalAlignment.Center }, _source, _includeEdited, _propose },
                },
                _sourceInfo,
                new Separator(),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new TextBlock { Text = L.T("Propositions à examiner, tri :"), VerticalAlignment = VerticalAlignment.Center }, _sort },
                },
            },
        };

        var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        var oldPanel = new StackPanel { Spacing = 4, Children = { _oldTitle, _oldText } };
        var newPanel = new StackPanel { Spacing = 4, Children = { _newTitle, _newText } };
        Grid.SetColumn(newPanel, 2);
        columns.Children.Add(oldPanel);
        columns.Children.Add(newPanel);
        var detail = new ScrollViewer
        {
            Content = new StackPanel
            {
                Spacing = 10, Margin = new Thickness(12, 0, 4, 0),
                Children =
                {
                    _photoTitle,
                    _image,
                    columns,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _acceptOne, _rejectOne } },
                },
            },
        };
        var middle = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*"), Margin = new Thickness(0, 8) };
        Grid.SetColumn(detail, 1);
        middle.Children.Add(new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0, 0, 1, 0), Child = _list });
        middle.Children.Add(detail);

        var bottom = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { checkAll, checkNone, checkUnedited, acceptChecked, rejectChecked, _revert } },
                _info,
            },
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, bottom, middle } };

        _main.ProposalsChanged += OnProposalsChanged;
        Closed += (_, _) => _main.ProposalsChanged -= OnProposalsChanged;
        Opened += (_, _) =>
        {
            FillSources();
            Refresh();
        };
    }

    private void OnProposalsChanged(object? sender, EventArgs e) => Refresh();

    private void FillSources()
    {
        var current = _main.CurrentDescriptionModel;
        var sources = new List<Source>();
        if (current.Length > 0)
        {
            sources.Add(new Source(L.F("Décrites par un autre modèle que {0}", current), edited => _main.GetDescribedPhotoIds(null, current, edited)));
        }
        if (_selected.Count > 0)
        {
            sources.Add(new Source(L.F("Photos sélectionnées ({0})", _selected.Count), edited => _main.KeepDescribed(_selected, edited)));
        }
        var shown = _main.Results.Select(r => r.Photo.Id).ToList();
        if (shown.Count > 0)
        {
            sources.Add(new Source(L.F("Photos affichées ({0})", shown.Count), edited => _main.KeepDescribed(shown, edited)));
        }
        foreach (var (name, count) in _main.GetDescriptionModels())
        {
            sources.Add(new Source(L.F("Décrites par {0} ({1})", name, count), edited => _main.GetDescribedPhotoIds(name, null, edited)));
        }
        _source.ItemsSource = sources;
        _source.SelectedIndex = sources.Count > 0 ? (_selected.Count > 1 && current.Length > 0 ? 1 : 0) : -1;
        UpdateSourceInfo();
    }

    private IReadOnlyList<long> SourceIds() =>
        _source.SelectedItem is Source source ? source.Ids(_includeEdited.IsChecked == true) : [];

    private void UpdateSourceInfo()
    {
        var count = SourceIds().Count;
        _sourceInfo.Text = count == 0
            ? L.T("Aucune photo décrite à comparer avec ce choix.")
            : L.F("{0} photo(s) décrite(s) seront soumises au modèle actuel. Comptez le même temps qu'une description par photo.", count);
        _propose.IsEnabled = count > 0 && _main.CurrentDescriptionModel.Length > 0;
    }

    private async Task ProposeAsync()
    {
        var ids = SourceIds();
        if (ids.Count == 0) return;
        if (_main.IsRunning)
        {
            _info.Text = L.T("Une tâche est déjà en cours : attendez qu'elle se termine.");
            return;
        }
        _info.Text = L.T("Rédaction des propositions : suivez l'avancement dans la fenêtre principale. Elles apparaissent ici au fur et à mesure.");
        await _main.ProposeDescriptionsAsync(ids);
        _info.Text = _main.Status;
    }

    private void Refresh()
    {
        var previous = (_list.SelectedItem as ProposalRow)?.Proposal.PhotoId;
        var checkedIds = _rows.Where(r => r.IsChecked).Select(r => r.Proposal.PhotoId).ToHashSet();
        var rows = _main.GetProposals().Select(p => new ProposalRow(p) { IsChecked = checkedIds.Contains(p.PhotoId) });
        _rows = (_sort.SelectedIndex == 0
            ? rows.OrderBy(r => r.Diff.Similarity).ThenBy(r => r.Proposal.Path, StringComparer.CurrentCultureIgnoreCase)
            : rows.OrderBy(r => r.Proposal.FileName, StringComparer.CurrentCultureIgnoreCase)).ToList();
        _list.ItemsSource = _rows;
        _list.SelectedItem = _rows.FirstOrDefault(r => r.Proposal.PhotoId == previous) ?? _rows.FirstOrDefault();
        if (_rows.Count == 0)
        {
            ShowSelected();
        }
        var last = _main.GetLastAcceptedBatch();
        _revert.Content = last is { } b ? L.F("Revenir en arrière ({0} photo(s))…", b.Count) : L.T("Revenir en arrière…");
        _revert.IsEnabled = last is not null;
        if (_rows.Count == 0 && string.IsNullOrEmpty(_info.Text)) _info.Text = L.T("Aucune proposition à examiner.");
    }

    private void ShowSelected()
    {
        if (_list.SelectedItem is not ProposalRow row)
        {
            _photoTitle.Text = _rows.Count == 0 ? L.T("Aucune proposition à examiner.") : string.Empty;
            _oldTitle.Text = _newTitle.Text = string.Empty;
            _oldText.Inlines?.Clear();
            _newText.Inlines?.Clear();
            _image.Source = null;
            _acceptOne.IsEnabled = _rejectOne.IsEnabled = false;
            return;
        }
        var p = row.Proposal;
        _photoTitle.Text = p.FileName + (row.Flags.Length > 0 ? " — " + row.Flags : string.Empty);
        _oldTitle.Text = L.F("Description en place — {0}{1}", p.OldModel ?? L.T("modèle inconnu"),
            p.OldDescribedUtc is { } d ? ", " + d.ToLocalTime().ToString("d", CultureInfo.GetCultureInfo(L.Language)) : string.Empty);
        _newTitle.Text = L.F("Proposition — {0}, {1}", p.Model, p.CreatedUtc.ToLocalTime().ToString("d", CultureInfo.GetCultureInfo(L.Language)));
        Fill(_oldText, row.Diff.OldSide, Color.FromArgb(90, 220, 60, 60), strike: true);
        Fill(_newText, row.Diff.NewSide, Color.FromArgb(90, 60, 180, 80), strike: false);
        _acceptOne.IsEnabled = !p.Outdated;
        _rejectOne.IsEnabled = true;
        _acceptOne.Content = p.UserEdited ? L.T("Prendre la nouvelle (remplace la fiche corrigée)…") : L.T("Prendre la nouvelle");

        if (_shown is not null) _shown.PropertyChanged -= OnThumbnail;
        _shown = _main.LoadItems([p.PhotoId]).FirstOrDefault();
        _image.Source = _shown?.Thumbnail;
        if (_shown is not null) _shown.PropertyChanged += OnThumbnail;
    }

    private void OnThumbnail(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoItemViewModel.Thumbnail) && sender == _shown) _image.Source = _shown?.Thumbnail;
    }

    private static void Fill(SelectableTextBlock block, IEnumerable<DiffPart> parts, Color changed, bool strike)
    {
        block.Inlines ??= [];
        block.Inlines.Clear();
        foreach (var part in parts)
        {
            var run = new Run(part.Text);
            if (part.Kind != DiffKind.Same)
            {
                run.Background = new SolidColorBrush(changed);
                if (strike) run.TextDecorations = TextDecorations.Strikethrough;
            }
            block.Inlines.Add(run);
        }
    }

    private List<ProposalRow> Checked() => _rows.Where(r => r.IsChecked).ToList();

    private void SetChecks(Func<ProposalRow, bool> check)
    {
        foreach (var row in _rows) row.IsChecked = check(row);
    }

    private async Task AcceptCheckedAsync()
    {
        var rows = Checked();
        if (rows.Count == 0)
        {
            _info.Text = L.T("Cochez d'abord les propositions à prendre.");
            return;
        }
        var edited = rows.Count(r => r.Proposal.UserEdited);
        var choice = await new RedescribeWindow(L.T("Prendre les nouvelles descriptions"),
            L.F("Remplacer {0} description(s) par celles du nouveau modèle ?", rows.Count - edited),
            edited > 0
                ? L.F("{0} fiche(s) cochée(s) corrigée(s) à la main ne seront pas remplacées : acceptez-les une par une si vous le voulez. Les anciennes descriptions sont gardées et le lot peut être annulé.", edited)
                : L.T("Les anciennes descriptions sont gardées et le lot peut être annulé (Revenir en arrière)."),
            string.Empty, 0, L.T("Remplacer"), L.T("Remplacer"), L.T("Remplacer")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        _info.Text = _main.AcceptProposals(rows.Select(r => r.Proposal.PhotoId).ToList(), allowUserEdited: false);
    }

    private async Task AcceptSelectedAsync()
    {
        if (_list.SelectedItem is not ProposalRow row) return;
        if (row.Proposal.UserEdited)
        {
            var choice = await new RedescribeWindow(L.T("Remplacer une fiche corrigée"),
                L.F("« {0} » a été corrigée à la main. Remplacer sa description par la proposition ?", row.Proposal.FileName),
                L.T("Vos autres corrections (date, appareil, position…) sont gardées. L'ancienne description reste dans l'historique et peut être remise avec « Revenir en arrière »."),
                string.Empty, 0, L.T("Remplacer"), L.T("Remplacer"), L.T("Remplacer")).ShowDialog<RedescribeChoice>(this);
            if (choice == RedescribeChoice.Cancel) return;
        }
        _info.Text = _main.AcceptProposals([row.Proposal.PhotoId], allowUserEdited: row.Proposal.UserEdited);
    }

    private async Task RevertAsync()
    {
        if (_main.GetLastAcceptedBatch() is not { } last) return;
        var choice = await new RedescribeWindow(L.T("Revenir en arrière"),
            L.F("Remettre les {0} description(s) remplacée(s) lors de la dernière acceptation ?", last.Count),
            L.T("Une fiche modifiée depuis n'est pas touchée."),
            string.Empty, 0, L.T("Revenir en arrière"), L.T("Revenir en arrière"), L.T("Revenir en arrière")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        _info.Text = _main.RevertLastAcceptance();
    }
}
