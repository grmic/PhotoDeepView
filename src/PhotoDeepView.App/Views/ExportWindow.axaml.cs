using Avalonia.Controls;
using Avalonia.Interactivity;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Export;

namespace PhotoDeepView.App.Views;

public enum ExportKind
{
    ContactSheet,
    Csv,
    Html,
    Copy,
}

/// <summary>Choix de l'utilisateur avant l'export : quelles photos, les attributs et les options du format.</summary>
public sealed record ExportRequest(bool UseSelection, string Title, ContactSheetOptions Sheet, IReadOnlyList<string> Fields, bool IncludeSidecars);

/// <summary>Options d'un export : photos sélectionnées ou toute la liste affichée, attributs, puis réglages propres au format.</summary>
public partial class ExportWindow : Window
{
    private readonly ExportFieldsViewModel _fields = new(null);

    public ExportWindow()
    {
        InitializeComponent();
    }

    public ExportWindow(ExportKind kind, int selected, int listed, string suggestedTitle, IReadOnlyList<string> fields, int longText) : this()
    {
        Title = kind switch
        {
            ExportKind.ContactSheet => Strings.MenuExportPdf.TrimEnd('…'),
            ExportKind.Csv => Strings.MenuExportCsv.TrimEnd('…'),
            ExportKind.Html => Strings.MenuExportHtml.TrimEnd('…'),
            _ => Strings.MenuExportCopy.TrimEnd('…'),
        };
        Intro.Text = Strings.ExportWhich;
        SelectionChoice.Content = string.Format(Strings.ExportSelection, selected);
        ListChoice.Content = string.Format(Strings.ExportList, listed);
        SelectionChoice.IsEnabled = selected > 0;
        // Plusieurs photos sélectionnées : c'est sans doute ce que l'utilisateur veut exporter.
        SelectionChoice.IsChecked = selected > 1 || listed == 0;
        ListChoice.IsChecked = !SelectionChoice.IsChecked;
        ListChoice.IsEnabled = listed > 0;
        var titled = kind is ExportKind.ContactSheet or ExportKind.Html;
        TitleOptions.IsVisible = titled;
        TitleLabel.Text = kind == ExportKind.Html ? Strings.ExportHtmlTitle : Strings.ExportPdfTitle;
        PdfOptions.IsVisible = kind == ExportKind.ContactSheet;
        HtmlHelp.IsVisible = kind == ExportKind.Html;
        CopyOptions.IsVisible = kind == ExportKind.Copy;
        FieldOptions.IsVisible = kind != ExportKind.Copy;
        _fields = new ExportFieldsViewModel(fields);
        FieldOptions.DataContext = _fields;
        DescriptionBox.SelectedIndex = longText == (int)ContactSheetDescription.Short ? 0 : 1;
        TitleBox.Text = suggestedTitle;
        if (titled)
        {
            // Titre prérempli et sélectionné : il suffit de taper le sien.
            Opened += (_, _) =>
            {
                TitleBox.Focus();
                TitleBox.SelectAll();
            };
        }
    }

    private void Ok_Click(object? sender, RoutedEventArgs e)
    {
        var title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "Planche-contact" : TitleBox.Text.Trim();
        var fields = _fields.ChosenKeys;
        Close(new ExportRequest(
            SelectionChoice.IsChecked == true,
            title,
            new ContactSheetOptions
            {
                Title = title,
                Columns = (int)(ColumnsBox.Value ?? 4),
                Description = DescriptionBox.SelectedIndex == 0 ? ContactSheetDescription.Short : ContactSheetDescription.Full,
                Fields = fields,
            },
            fields,
            SidecarsBox.IsChecked == true));
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
