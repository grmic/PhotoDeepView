using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PhotoDeepView.App.Views;

/// <summary>Petite fenêtre de confirmation (Avalonia n'a pas de boîte de message intégrée). « Annuler » est le choix par défaut.</summary>
public partial class ConfirmWindow : Window
{
    public ConfirmWindow()
    {
        InitializeComponent();
    }

    public ConfirmWindow(string title, string message, string detail, string confirmLabel) : this()
    {
        Title = title;
        MessageText.Text = message;
        DetailText.Text = detail;
        ConfirmButton.Content = confirmLabel;
    }

    private void Confirm_Click(object? sender, RoutedEventArgs e) => Close(true);

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
