using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PhotoDeepView.App.Views;

public enum DeleteChoice
{
    Cancel,

    /// <summary>Supprimer de l'index ; la photo reviendra si son dossier est réindexé.</summary>
    Delete,

    /// <summary>Supprimer de l'index et ajouter le fichier à la liste « ne plus indexer ».</summary>
    DeleteAndExclude,
}

/// <summary>Confirmation de suppression. « Annuler » est le choix par défaut.</summary>
public partial class DeleteWindow : Window
{
    public DeleteWindow()
    {
        InitializeComponent();
    }

    /// <param name="only">Si précisé, seul ce choix est proposé (menu contextuel) ; sinon les deux.</param>
    public DeleteWindow(string message, DeleteChoice? only = null) : this()
    {
        MessageText.Text = message;
        DeleteButton.IsVisible = only is null or DeleteChoice.Delete;
        ExcludeButton.IsVisible = only is null or DeleteChoice.DeleteAndExclude;
    }

    private void Delete_Click(object? sender, RoutedEventArgs e) => Close(DeleteChoice.Delete);
    private void Exclude_Click(object? sender, RoutedEventArgs e) => Close(DeleteChoice.DeleteAndExclude);
    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(DeleteChoice.Cancel);
}
