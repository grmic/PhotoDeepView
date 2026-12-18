using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PhotoDeepView.App.Views;

/// <summary>Petite fenêtre qui demande un texte (nom d'une collection…). Renvoie null si l'utilisateur annule.</summary>
public partial class TextPromptWindow : Window
{
    public TextPromptWindow()
    {
        InitializeComponent();
    }

    public TextPromptWindow(string title, string message, string initial, string okLabel) : this()
    {
        Title = title;
        MessageText.Text = message;
        Input.Text = initial;
        OkButton.Content = okLabel;
        Opened += (_, _) =>
        {
            Input.Focus();
            Input.SelectAll();
        };
    }

    /// <summary>2.9 : saisie masquée (mot de passe), gardée telle quelle, espaces compris.</summary>
    public bool IsPassword
    {
        get => Input.PasswordChar != default;
        init
        {
            if (value) Input.PasswordChar = '•';
        }
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) =>
        Close(string.IsNullOrWhiteSpace(Input.Text) ? null : IsPassword ? Input.Text : Input.Text.Trim());

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(null);
}
