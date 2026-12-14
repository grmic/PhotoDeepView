using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Sales;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>Fichier › Tirages et ventes… : totaux de toute la base (par devise et par année) et liste des lignes.</summary>
public sealed class SalesWindow : Window
{
    private sealed record Line(PrintRecord Record, string FileName);

    private readonly MainViewModel _main;
    private readonly CultureInfo _culture = CultureInfo.GetCultureInfo(L.Language);
    private readonly StackPanel _totals = new() { Spacing = 4 };
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBox _filter = new() { PlaceholderText = L.T("Filtrer (nom de fichier, lieu, acheteur, format…)") };
    private IReadOnlyList<Line> _lines = [];

    public SalesWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Tirages et ventes");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 820;
        Height = 680;
        MinWidth = 560;
        MinHeight = 440;
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Line>((l, _) => l is null ? new TextBlock() : new StackPanel
        {
            Children =
            {
                new TextBlock { Text = l.FileName, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = l.Record.Summary(_culture), FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap },
            },
        });
        _list.DoubleTapped += (_, _) => ShowSelected();
        _filter.TextChanged += (_, _) => Fill();
        var showSelected = new Button { Content = L.T("Afficher la photo") };
        showSelected.Click += (_, _) => ShowSelected();
        var showAll = new Button { Content = L.T("Afficher toutes les photos tirées ou vendues"), Classes = { "accent" } };
        showAll.Click += (_, _) => _main.ShowPhotos(Filtered().Select(l => l.Record.PhotoId).Distinct().ToList(), L.T("tirages et ventes"));
        var top = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 0, 10), Children = { _totals, _filter } };
        var bottom = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = { showAll, showSelected } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, bottom, _list } };
        Opened += (_, _) => Reload();
    }

    public void Reload()
    {
        IReadOnlyList<PrintRecord> records;
        IReadOnlyDictionary<long, string> names;
        using (var db = new PhotoDatabase(_main.DatabasePath))
        {
            records = db.GetPrintRecords();
            names = db.GetFileNames(records.Select(r => r.PhotoId));
        }
        _lines = records.Select(r => new Line(r, names.GetValueOrDefault(r.PhotoId, "?"))).ToList();
        var summary = SalesSummary.From(records);
        _totals.Children.Clear();
        _totals.Children.Add(new TextBlock { Text = L.T("Totaux"), FontWeight = FontWeight.SemiBold, FontSize = 16 });
        _totals.Children.Add(new TextBlock { Text = L.F("{0} tirage(s), {1} vente(s) de {2} photo(s).", summary.Prints, summary.Sales, summary.PhotosSold) });
        if (summary.RevenueByCurrency.Count > 0)
        {
            _totals.Children.Add(new TextBlock { Text = L.F("Chiffre d'affaires : {0}", Revenue(summary.RevenueByCurrency)) });
        }
        foreach (var (year, sales, revenue) in summary.ByYear)
        {
            _totals.Children.Add(new TextBlock
            {
                Text = L.F("{0} : {1} vente(s)", year, sales) + (revenue.Count > 0 ? " · " + Revenue(revenue) : string.Empty),
                FontSize = 12, Opacity = 0.8,
            });
        }
        if (records.Count == 0)
        {
            _totals.Children.Add(new TextBlock { Text = L.T("Aucun tirage ni vente noté pour l'instant : clic droit sur une photo › Tirages et ventes…"), Opacity = 0.7, TextWrapping = TextWrapping.Wrap });
        }
        Fill();
    }

    private string Revenue(IReadOnlyDictionary<string, decimal> revenue) =>
        string.Join(" · ", revenue.Select(r => PrintRecord.FormatPrice(r.Value, r.Key, _culture)));

    private IEnumerable<Line> Filtered()
    {
        var text = PhotoDatabase.FoldText(_filter.Text ?? string.Empty).Trim();
        return text.Length == 0 ? _lines : _lines.Where(l => PhotoDatabase.FoldText(l.FileName + " " + l.Record.Summary(_culture) + " " + l.Record.Note).Contains(text, StringComparison.Ordinal));
    }

    private void Fill() => _list.ItemsSource = Filtered().ToList();

    private void ShowSelected()
    {
        if (_list.SelectedItem is Line l) _main.ShowPhotos([l.Record.PhotoId], l.FileName);
    }
}
