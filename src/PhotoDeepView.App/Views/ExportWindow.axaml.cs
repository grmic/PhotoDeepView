using Avalonia.Controls;
using Avalonia.Interactivity;
using PhotoDeepView.App.Resources;
using PhotoDeepView.Core.Export;

namespace PhotoDeepView.App.Views;

public enum ExportKind
{
    ContactSheet,
    Csv,
    Copy,
}

/// <summary>Choix de l'utilisateur avant l'export : quelles photos, et les options du format.</summary>
public sealed record ExportRequest(bool UseSelection, ContactSheetOptions Sheet, bool IncludeSidecars);

/// <summary>Options d'un export : photos sélectionnées ou toute la liste affichée, puis réglages propres au format.</summary>
public partial class ExportWindow : Window
{
    public ExportWindow()
    {
        InitializeComponent();
    }

    public ExportWindow(ExportKind kind, int selected, int listed, string suggestedTitle) : this()
    {
        Title = kind switch
        {
            ExportKind.ContactSheet => Strings.MenuExportPdf.TrimEnd('…'),
            ExportKind.Csv => Strings.MenuExportCsv.TrimEnd('…'),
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
        PdfOptions.IsVisible = TitleOptions.IsVisible = kind == ExportKind.ContactSheet;
        CopyOptions.IsVisible = kind == ExportKind.Copy;
        TitleBox.Text = suggestedTitle;
        if (kind == ExportKind.ContactSheet)
        {
            // Titre prérempli et sélectionné : il suffit de taper le sien.
            Opened += (_, _) =>
            {
                TitleBox.Focus();
                TitleBox.SelectAll();
            };
        }
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close(new ExportRequest(
        SelectionChoice.IsChecked == true,
        new ContactSheetOptions
        {
            Title = string.IsNullOrWhiteSpace(TitleBox.Text) ? "Planche-contact" : TitleBox.Text.Trim(),
            Columns = (int)(ColumnsBox.Value ?? 4),
            Description = (ContactSheetDescription)Math.Clamp(DescriptionBox.SelectedIndex, 0, 2),
        },
        SidecarsBox.IsChecked == true));

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
