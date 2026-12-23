using Avalonia.Controls;
using Avalonia.Interactivity;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Doublons et photos similaires. Fenêtre non modale : « Afficher dans la liste » montre un groupe dans la fenêtre principale.
/// Aucune action ne supprime de fichier : on ne peut que retirer des photos de l'index, après confirmation.
/// </summary>
public partial class DuplicatesWindow : Window
{
    public DuplicatesWindow()
    {
        InitializeComponent();
    }

    public DuplicatesWindow(DuplicatesViewModel vm) : this()
    {
        DataContext = vm;
        Opened += async (_, _) => await vm.RefreshAsync();
        // Plus aucune vignette préparée pour cette fenêtre une fois fermée.
        Closed += (_, _) => vm.Close();
    }

    private DuplicatesViewModel Vm => (DuplicatesViewModel)DataContext!;

    private async void Refresh_Click(object? sender, RoutedEventArgs e) => await Vm.RefreshAsync();

    private async void Compute_Click(object? sender, RoutedEventArgs e)
    {
        await Vm.Main.ComputeFingerprintsAsync();
        await Vm.RefreshAsync();
    }

    private void Show_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not DuplicateGroupViewModel group) return;
        Vm.Main.ShowPhotos(group.Group.Members.Select(m => m.Id).ToList(), group.Title);
    }

    private async void RemoveOthers_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not DuplicateGroupViewModel group) return;
        var best = group.Group.Best;
        var others = group.Group.Members.Skip(1).Select(m => m.Id).ToList();
        if (others.Count == 0) return;
        var choice = await new RedescribeWindow(Strings.DuplicatesRemoveTitle,
            string.Format(Strings.DuplicatesRemoveMessage, others.Count, System.IO.Path.GetFileName(best.Path)),
            group.Group.IndexedTwice ? Strings.DuplicatesFixDetail : Strings.DuplicatesRemoveDetail,
            string.Empty, 0, Strings.DuplicatesRemoveOk, Strings.DuplicatesRemoveOk, Strings.DuplicatesRemoveOk)
            .ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        Vm.Main.RemoveFromIndex(others, exclude: !group.Group.IndexedTwice);
        await Vm.RefreshAsync();
    }

    /// <summary>Retire d'un coup les fiches en double des fichiers indexés plusieurs fois (sans exclusion).</summary>
    private async void FixIndexedTwice_Click(object? sender, RoutedEventArgs e)
    {
        var extra = Vm.IndexedTwiceExtra;
        if (extra == 0) return;
        var choice = await new RedescribeWindow(Strings.DuplicatesFixTitle,
            string.Format(Strings.DuplicatesFixMessage, extra), Strings.DuplicatesFixDetail,
            string.Empty, 0, Strings.DuplicatesRemoveOk, Strings.DuplicatesRemoveOk, Strings.DuplicatesRemoveOk)
            .ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        Vm.RemoveIndexedTwice();
        await Vm.RefreshAsync();
    }
}
