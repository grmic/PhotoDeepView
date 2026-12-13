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
        Opened += (_, _) => vm.Refresh();
    }

    private DuplicatesViewModel Vm => (DuplicatesViewModel)DataContext!;

    private void Refresh_Click(object? sender, RoutedEventArgs e) => Vm.Refresh();

    private async void Compute_Click(object? sender, RoutedEventArgs e)
    {
        await Vm.Main.ComputeFingerprintsAsync();
        Vm.Refresh();
    }

    private void Show_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not DuplicateGroupViewModel group) return;
        Vm.Main.ShowPhotos(group.Members.Select(m => m.Row.Id).ToList(), group.Title);
    }

    private async void RemoveOthers_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Tag is not DuplicateGroupViewModel group) return;
        var best = group.Members.FirstOrDefault(m => m.IsBest);
        var others = group.Members.Where(m => !m.IsBest).Select(m => m.Row.Id).ToList();
        if (best is null || others.Count == 0) return;
        var choice = await new RedescribeWindow(Strings.DuplicatesRemoveTitle,
            string.Format(Strings.DuplicatesRemoveMessage, others.Count, best.FileName), Strings.DuplicatesRemoveDetail,
            string.Empty, 0, Strings.DuplicatesRemoveOk, Strings.DuplicatesRemoveOk, Strings.DuplicatesRemoveOk)
            .ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        Vm.Main.RemoveFromIndex(others);
        Vm.Refresh();
    }
}
