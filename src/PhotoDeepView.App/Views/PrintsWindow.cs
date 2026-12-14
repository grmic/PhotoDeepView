using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Sales;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Tirages et ventes d'une photo : la liste, et un formulaire pour ajouter, modifier ou supprimer une ligne.
/// Tout reste dans la base, sur l'ordinateur (y compris les noms des acheteurs).
/// </summary>
public sealed class PrintsWindow : Window
{
    private readonly MainViewModel _main;
    private readonly PhotoRecord _photo;
    private readonly CultureInfo _culture = CultureInfo.GetCultureInfo(L.Language);
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single, MinHeight = 120 };
    private readonly TextBlock _warnings = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly ComboBox _kind = new() { Width = 140 };
    private readonly TextBox _date = new() { Width = 120, PlaceholderText = "2025-03-14" };
    private readonly NumericUpDown _quantity = new() { Minimum = 1, Maximum = 999, Value = 1, Increment = 1, FormatString = "0", Width = 120 };
    private readonly AutoCompleteBox _format = new() { Width = 200, FilterMode = AutoCompleteFilterMode.ContainsOrdinal };
    private readonly AutoCompleteBox _support = new() { Width = 260, FilterMode = AutoCompleteFilterMode.ContainsOrdinal };
    private readonly TextBox _editionNo = new() { Width = 60 };
    private readonly TextBox _editionSize = new() { Width = 60 };
    private readonly TextBox _price = new() { Width = 110 };
    private readonly AutoCompleteBox _currency = new() { Width = 90, FilterMode = AutoCompleteFilterMode.StartsWith };
    private readonly AutoCompleteBox _client = new() { Width = 260, FilterMode = AutoCompleteFilterMode.ContainsOrdinal };
    private readonly AutoCompleteBox _place = new() { Width = 260, FilterMode = AutoCompleteFilterMode.ContainsOrdinal };
    private readonly TextBox _note = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 40 };
    private readonly Button _save = new() { Classes = { "accent" } };
    private readonly Button _delete = new() { Content = L.T("Supprimer…"), IsEnabled = false };
    private PrintRecord? _editing;

    public PrintsWindow(MainViewModel main, PhotoRecord photo)
    {
        _main = main;
        _photo = photo;
        Title = L.F("Tirages et ventes — {0}", photo.FileName);
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 720;
        MinWidth = 600;
        MinHeight = 560;
        _kind.ItemsSource = new[] { L.T("Tirage"), L.T("Vente") };
        _kind.SelectedIndex = 1;
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<PrintRecord>((r, _) =>
            new TextBlock { Text = r is null ? string.Empty : r.Summary(_culture) + (r.Note.Length > 0 ? " — " + r.Note.ReplaceLineEndings(" ") : string.Empty), TextWrapping = TextWrapping.Wrap });
        _list.SelectionChanged += (_, _) => Edit(_list.SelectedItem as PrintRecord);
        _save.Click += (_, _) => Save();
        _delete.Click += async (_, _) => await DeleteAsync();
        var add = new Button { Content = L.T("Nouvelle ligne") };
        add.Click += (_, _) => _list.SelectedItem = null;

        Control Row(string label, params Control[] controls)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            panel.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center });
            foreach (var c in controls) panel.Children.Add(c);
            return panel;
        }
        var form = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                Row(L.T("Type :"), _kind, new TextBlock { Text = L.T("Date :"), VerticalAlignment = VerticalAlignment.Center }, _date),
                Row(L.T("Quantité :"), _quantity),
                Row(L.T("Format :"), _format),
                Row(L.T("Papier ou support :"), _support),
                Row(L.T("Édition limitée :"), _editionNo, new TextBlock { Text = "/", VerticalAlignment = VerticalAlignment.Center }, _editionSize,
                    new TextBlock { Text = L.T("(numéro / taille, facultatif)"), Opacity = 0.6, FontSize = 12, VerticalAlignment = VerticalAlignment.Center }),
                Row(L.T("Prix total :"), _price, _currency),
                Row(L.T("Acheteur :"), _client),
                Row(L.T("Lieu ou occasion :"), _place),
                new TextBlock { Text = L.T("Note :") },
                _note,
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { _save, add, _delete } },
                _info,
            },
        };
        var help = new TextBlock
        {
            Text = L.T("Notez ici chaque tirage fait et chaque vente : format, papier, numéro dans l'édition limitée, prix, acheteur, galerie ou exposition. Ces informations restent dans la base, sur votre ordinateur. Fichier › Tirages et ventes… fait le total pour toute la base."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16), Spacing = 12,
                Children = { new TextBlock { Text = _photo.FileName, FontWeight = FontWeight.SemiBold, FontSize = 16 }, _list, _warnings, form, help },
            },
        };
        Opened += (_, _) =>
        {
            _format.ItemsSource = _main.GetPrintFieldValues("format");
            _support.ItemsSource = _main.GetPrintFieldValues("support");
            var currencies = _main.GetPrintFieldValues("currency");
            _currency.ItemsSource = currencies.Count > 0 ? currencies : ["CHF", "EUR", "USD", "GBP", "CAD"];
            _client.ItemsSource = _main.GetPrintFieldValues("client");
            _place.ItemsSource = _main.GetPrintFieldValues("place");
            Reload();
            Edit(null);
        };
    }

    private void Reload(long? select = null)
    {
        var records = _main.GetPrintRecords(_photo.Id);
        _list.ItemsSource = records;
        _list.SelectedItem = records.FirstOrDefault(r => r.Id == select);
        var warnings = EditionCheck.Warnings(records);
        _warnings.Text = string.Join("\n", warnings.Select(w => "⚠ " + w));
        _warnings.IsVisible = warnings.Count > 0;
    }

    private void Edit(PrintRecord? record)
    {
        _editing = record;
        _save.Content = record is null ? L.T("Ajouter") : L.T("Enregistrer les modifications");
        _delete.IsEnabled = record is not null;
        var last = _main.GetPrintRecords(_photo.Id).FirstOrDefault();
        _kind.SelectedIndex = (int)(record?.Kind ?? PrintKind.Sale);
        _date.Text = (record?.Date ?? (record is null ? DateOnly.FromDateTime(DateTime.Today) : null))?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        _quantity.Value = record?.Quantity ?? 1;
        _format.Text = record?.Format ?? last?.Format ?? string.Empty;
        _support.Text = record?.Support ?? last?.Support ?? string.Empty;
        _editionNo.Text = record?.EditionNumber?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _editionSize.Text = (record?.EditionSize ?? last?.EditionSize)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _price.Text = record?.Price?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _currency.Text = record?.Currency ?? last?.Currency ?? (_currency.ItemsSource as IEnumerable<string>)?.FirstOrDefault() ?? string.Empty;
        _client.Text = record?.Client ?? string.Empty;
        _place.Text = record?.Place ?? string.Empty;
        _note.Text = record?.Note ?? string.Empty;
        _info.Text = string.Empty;
    }

    private void Save()
    {
        DateOnly? date = null;
        if (!string.IsNullOrWhiteSpace(_date.Text))
        {
            if (!DateOnly.TryParseExact(_date.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                && !DateOnly.TryParse(_date.Text.Trim(), _culture, DateTimeStyles.None, out d))
            {
                _info.Text = L.T("Date non reconnue. Format attendu : 2025-03-14.");
                return;
            }
            date = d;
        }
        int? Int(TextBox box) => int.TryParse(box.Text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        decimal? price = null;
        var priceText = _price.Text?.Trim().Replace(" ", string.Empty, StringComparison.Ordinal).Replace("'", string.Empty, StringComparison.Ordinal) ?? string.Empty;
        if (priceText.Length > 0)
        {
            if (!decimal.TryParse(priceText.Replace(',', '.'), NumberStyles.Number, CultureInfo.InvariantCulture, out var p))
            {
                _info.Text = L.T("Prix non reconnu (ex. 450 ou 450.50).");
                return;
            }
            price = p;
        }
        var record = new PrintRecord
        {
            Id = _editing?.Id ?? 0,
            PhotoId = _photo.Id,
            Kind = _kind.SelectedIndex == 0 ? PrintKind.Print : PrintKind.Sale,
            Date = date,
            Quantity = (int)(_quantity.Value ?? 1),
            Format = _format.Text ?? string.Empty,
            Support = _support.Text ?? string.Empty,
            EditionNumber = Int(_editionNo),
            EditionSize = Int(_editionSize),
            Price = price,
            Currency = _currency.Text ?? string.Empty,
            Client = _client.Text ?? string.Empty,
            Place = _place.Text ?? string.Empty,
            Note = _note.Text ?? string.Empty,
        };
        try
        {
            var id = _main.SavePrintRecord(record);
            Reload(id);
            _info.Text = _editing is null || record.Id == 0 ? L.T("Ligne ajoutée.") : L.T("Modifications enregistrées.");
        }
        catch (ArgumentException ex)
        {
            _info.Text = ex.Message;
        }
    }

    private async Task DeleteAsync()
    {
        if (_editing is not { } record) return;
        var choice = await new RedescribeWindow(L.T("Supprimer la ligne"), L.T("Supprimer cette ligne du suivi ?"), record.Summary(_culture),
            string.Empty, 0, L.T("Supprimer"), L.T("Supprimer"), L.T("Supprimer")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        _main.DeletePrintRecord(record);
        Reload();
        Edit(null);
        _info.Text = L.T("Ligne supprimée.");
    }
}
