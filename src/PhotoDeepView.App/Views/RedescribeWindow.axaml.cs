using Avalonia.Controls;
using Avalonia.Interactivity;
using PhotoDeepView.App.Resources;

namespace PhotoDeepView.App.Views;

public enum RedescribeChoice
{
    Cancel,

    /// <summary>Redécrire, sans toucher aux fiches modifiées à la main.</summary>
    KeepUserEdited,

    /// <summary>Redécrire toutes les photos, y compris les fiches modifiées à la main.</summary>
    All,
}

/// <summary>
/// Confirmation de « Redécrire avec le prompt actuel ». Par défaut, les fiches modifiées à la main sont protégées :
/// les remplacer demande un clic explicite sur « Tout redécrire ».
/// </summary>
public partial class RedescribeWindow : Window
{
    public RedescribeWindow()
    {
        InitializeComponent();
    }

    public RedescribeWindow(string message, int userEdited, int total) : this()
    {
        MessageText.Text = message;
        EditedText.IsVisible = userEdited > 0;
        EditedText.Text = userEdited == 0 ? string.Empty
            : string.Format(Strings.RedescribeEditedWarning, userEdited, total);
        AllButton.IsVisible = userEdited > 0;
        KeepButton.Content = userEdited > 0 ? Strings.RedescribeKeepEdited : Strings.Redescribe;
    }

    private void Keep_Click(object? sender, RoutedEventArgs e) => Close(RedescribeChoice.KeepUserEdited);
    private void All_Click(object? sender, RoutedEventArgs e) => Close(RedescribeChoice.All);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(RedescribeChoice.Cancel);
}
