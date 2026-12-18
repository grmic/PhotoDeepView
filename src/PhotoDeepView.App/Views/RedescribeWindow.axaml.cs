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

    /// <summary>
    /// Même confirmation pour une autre opération de l'IA qui protège les modifications faites à la main
    /// (analyse détaillée du contenu) : titre, explication et libellés propres à l'opération.
    /// </summary>
    public RedescribeWindow(string title, string message, string detail, string editedWarning, int userEdited,
        string actionLabel, string keepLabel, string allLabel) : this()
    {
        Title = title;
        MessageText.Text = message;
        DetailText.Text = detail;
        EditedText.IsVisible = userEdited > 0;
        EditedText.Text = userEdited == 0 ? string.Empty : editedWarning;
        AllButton.IsVisible = userEdited > 0;
        AllButton.Content = allLabel;
        KeepButton.Content = userEdited > 0 ? keepLabel : actionLabel;
    }

    /// <summary>Libellé du bouton d'annulation (par exemple « Plus tard »).</summary>
    public string CancelLabel
    {
        set => CancelButton.Content = value;
    }

    private void Keep_Click(object? sender, RoutedEventArgs e) => Close(RedescribeChoice.KeepUserEdited);
    private void All_Click(object? sender, RoutedEventArgs e) => Close(RedescribeChoice.All);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(RedescribeChoice.Cancel);
}
