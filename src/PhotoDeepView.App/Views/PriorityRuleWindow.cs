using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.Controls;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Un critère de priorité de la description par l'IA (2.6). Toutes les conditions renseignées doivent être remplies ;
/// les autres sont ignorées. Renvoie le critère, ou null si on annule.
/// </summary>
public sealed class PriorityRuleWindow : Window
{
    private readonly TextBox _name = new() { PlaceholderText = L.T("ex. Photos de 2026") };
    private readonly TechnicalFilterEditor _technical = new(showFileState: false);
    private readonly TextBox _folders = new() { AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, MinHeight = 60, PlaceholderText = L.T("Un dossier par ligne") };
    private readonly ComboBox _rating = new() { MinWidth = 160 };
    private readonly AutoCompleteBox _label = new() { FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, PlaceholderText = L.T("ex. Rouge") };
    private readonly ComboBox _catalog = new() { MinWidth = 260 };
    private readonly ComboBox _series = new() { MinWidth = 260 };
    private readonly ComboBox _collection = new() { MinWidth = 260 };
    private readonly ComboBox _people = new() { MinWidth = 200 };
    private readonly TextBox _query = new() { PlaceholderText = L.T("ex. ? personne:Marie et note>=4") };
    private readonly TextBlock _queryError = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x00)), TextWrapping = TextWrapping.Wrap, IsVisible = false, FontSize = 12 };
    private readonly TextBox _keyword = new() { PlaceholderText = L.T("ex. Suisse (sous-mots-clés compris)") };
    private readonly CheckBox _raw = new() { Content = "RAW" }, _jpeg = new() { Content = "JPEG" }, _heic = new() { Content = "HEIC" }, _other = new() { Content = L.T("Autres") };
    private readonly NumericUpDown _added = new() { Minimum = 0, Maximum = 3650, Increment = 1, FormatString = "0", Width = 140 };
    private readonly CheckBox _external = new() { Content = L.T("Seulement les photos des disques externes branchés en ce moment") };
    private readonly ComboBox _order = new() { MinWidth = 260 };
    private readonly List<string> _catalogs;
    private readonly List<string> _seriesNames;
    private readonly List<string> _collectionNames;
    private readonly PriorityRule _original;

    public PriorityRuleWindow(MainViewModel main, PriorityRule? rule)
    {
        _original = rule ?? new PriorityRule();
        Title = L.T("Critère de priorité");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 760;
        MinWidth = 560;
        MinHeight = 480;

        IReadOnlyList<string> labels = [];
        using (var db = new PhotoDatabase(main.DatabasePath))
        {
            _catalogs = [.. db.GetLightroomCatalogs()];
            _seriesNames = db.GetSeries().Select(s => s.Name).ToList();
            _collectionNames = db.GetCollections().Select(c => c.Name).ToList();
            labels = db.GetLabelChoices();
            _technical.SetChoices(db.GetCameraChoices(), db.GetLensChoices());
        }
        _label.ItemsSource = labels;
        _rating.ItemsSource = new[] { L.T("Peu importe"), "★ +", "★★ +", "★★★ +", "★★★★ +", "★★★★★" };
        _catalog.ItemsSource = new[] { L.T("Peu importe"), L.T("Dans un catalogue quelconque (photos travaillées)") }.Concat(_catalogs).ToList();
        _series.ItemsSource = new[] { L.T("Aucune") }.Concat(_seriesNames).ToList();
        _collection.ItemsSource = new[] { L.T("Aucune") }.Concat(_collectionNames).ToList();
        _people.ItemsSource = new[] { L.T("Peu importe"), L.T("Avec visages"), L.T("Avec une personne nommée") };
        _order.ItemsSource = new[] { L.T("Ordre habituel (dossiers, puis chemin)"), L.T("Prises de vue les plus récentes d'abord"), L.T("Prises de vue les plus anciennes d'abord"), L.T("Dernières photos ajoutées d'abord") };
        Load(_original);

        var addFolder = new Button { Content = L.T("Ajouter un dossier…") };
        addFolder.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Dossier prioritaire"), AllowMultiple = true });
            foreach (var f in folders)
            {
                if (f.TryGetLocalPath() is not { } p) continue;
                _folders.Text = string.IsNullOrWhiteSpace(_folders.Text) ? p : _folders.Text.TrimEnd() + Environment.NewLine + p;
            }
        };
        var ok = new Button { Content = L.T("OK"), Classes = { "accent" }, IsDefault = true };
        ok.Click += (_, _) =>
        {
            // 2.7 : la requête de filtres est vérifiée avant d'être gardée.
            var text = _query.Text?.Trim() ?? string.Empty;
            if (text.Length > 0 && !Core.Search.Filters.FilterQuery.TryParse(text.StartsWith('?') ? text : "? " + text, out _, out var error))
            {
                _queryError.Text = error!.Message;
                _queryError.IsVisible = true;
                return;
            }
            Close(Read());
        };
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);

        static TextBlock Section(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
        static Control Row(string label, Control control) => new DockPanel
        {
            Children = { new TextBlock { Text = label, Width = 170, VerticalAlignment = VerticalAlignment.Center, [DockPanel.DockProperty] = Dock.Left }, control },
        };
        var form = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Row(L.T("Nom du critère"), _name),
                new TextBlock { Text = L.T("Une photo répond au critère si elle remplit toutes les conditions renseignées ; les conditions vides sont ignorées."), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap },
                Section(L.T("Date, appareil et prise de vue")),
                _technical,
                Section(L.T("Emplacements")),
                _folders,
                addFolder,
                _external,
                Section(L.T("Travail déjà fait")),
                Row(L.T("Note minimale"), _rating),
                Row(L.T("Étiquette de couleur"), _label),
                Row(L.T("Catalogue Lightroom"), _catalog),
                Row(L.T("Série"), _series),
                Row(L.T("Collection"), _collection),
                Row(L.T("Personnes"), _people),
                Row(L.T("Mot-clé"), _keyword),
                Section(L.T("Requête de filtres")),
                _query,
                _queryError,
                Section(L.T("Fichiers")),
                Row(L.T("Types de fichiers"), new WrapPanel { ItemSpacing = 12, Children = { _raw, _jpeg, _heic, _other } }),
                Row(L.T("Indexées depuis"), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _added, new TextBlock { Text = L.T("jours (0 = peu importe)"), VerticalAlignment = VerticalAlignment.Center } } }),
                Section(L.T("Ordre à l'intérieur du critère")),
                _order,
            },
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } };
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { buttons, new ScrollViewer { Margin = new Thickness(0, 0, 0, 12), Content = form } },
        };
    }

    private void Load(PriorityRule r)
    {
        _name.Text = r.Name;
        _technical.Load(r.Technical);
        _folders.Text = string.Join(Environment.NewLine, r.Folders);
        _rating.SelectedIndex = Math.Clamp(r.MinRating ?? 0, 0, 5);
        _label.Text = r.Label ?? string.Empty;
        _catalog.SelectedIndex = r.LightroomCatalog is "*" ? 1 : r.LightroomCatalog is { } c && _catalogs.IndexOf(c) is >= 0 and var i ? i + 2 : 0;
        _series.SelectedIndex = r.Series is { } s && _seriesNames.FindIndex(n => string.Equals(n, s, StringComparison.CurrentCultureIgnoreCase)) is >= 0 and var si ? si + 1 : 0;
        _collection.SelectedIndex = r.Collection is { } col && _collectionNames.FindIndex(n => string.Equals(n, col, StringComparison.CurrentCultureIgnoreCase)) is >= 0 and var ci ? ci + 1 : 0;
        _people.SelectedIndex = (int)r.People;
        _keyword.Text = r.Keyword ?? string.Empty;
        _query.Text = string.IsNullOrWhiteSpace(r.Query) ? string.Empty : Core.Search.Filters.FilterQuery.Localize(r.Query!);
        _raw.IsChecked = r.FileTypes.HasFlag(PriorityFileTypes.Raw);
        _jpeg.IsChecked = r.FileTypes.HasFlag(PriorityFileTypes.Jpeg);
        _heic.IsChecked = r.FileTypes.HasFlag(PriorityFileTypes.Heic);
        _other.IsChecked = r.FileTypes.HasFlag(PriorityFileTypes.Other);
        _added.Value = r.AddedWithinDays ?? 0;
        _external.IsChecked = r.ExternalConnected;
        _order.SelectedIndex = (int)r.Order;
    }

    private PriorityRule Read()
    {
        var types = PriorityFileTypes.Any;
        if (_raw.IsChecked == true) types |= PriorityFileTypes.Raw;
        if (_jpeg.IsChecked == true) types |= PriorityFileTypes.Jpeg;
        if (_heic.IsChecked == true) types |= PriorityFileTypes.Heic;
        if (_other.IsChecked == true) types |= PriorityFileTypes.Other;
        var rule = _original with
        {
            Technical = _technical.Read(),
            Folders = (_folders.Text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
            MinRating = _rating.SelectedIndex > 0 ? _rating.SelectedIndex : null,
            Label = string.IsNullOrWhiteSpace(_label.Text) ? null : _label.Text.Trim(),
            LightroomCatalog = _catalog.SelectedIndex switch { 1 => "*", > 1 => _catalogs[_catalog.SelectedIndex - 2], _ => null },
            Series = _series.SelectedIndex > 0 ? _seriesNames[_series.SelectedIndex - 1] : null,
            Collection = _collection.SelectedIndex > 0 ? _collectionNames[_collection.SelectedIndex - 1] : null,
            People = (PriorityPeople)Math.Max(0, _people.SelectedIndex),
            Keyword = string.IsNullOrWhiteSpace(_keyword.Text) ? null : _keyword.Text.Trim(),
            Query = string.IsNullOrWhiteSpace(_query.Text) ? null
                : Core.Search.Filters.FilterQuery.Neutralize(_query.Text.Trim().StartsWith('?') ? _query.Text.Trim() : "? " + _query.Text.Trim()),
            FileTypes = types,
            AddedWithinDays = _added.Value is > 0 ? (int)_added.Value : null,
            ExternalConnected = _external.IsChecked == true,
            Order = (PriorityOrder)Math.Max(0, _order.SelectedIndex),
        };
        return rule with { Name = string.IsNullOrWhiteSpace(_name.Text) ? rule.Describe() : _name.Text.Trim() };
    }
}
