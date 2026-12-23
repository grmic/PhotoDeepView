using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Personnes : nommer des groupes de visages, confirmer les ressemblances, retrouver les photos d'une personne.
/// Fenêtre non modale, pour garder la liste principale visible.
/// </summary>
public partial class PeopleWindow : Window
{
    public PeopleWindow()
    {
        InitializeComponent();
    }

    public PeopleWindow(PeopleViewModel vm) : this()
    {
        DataContext = vm;
        Opened += async (_, _) => await vm.RefreshAsync();
        vm.PropertyChanged += OnVmPropertyChanged;
        Closed += (_, _) => vm.PropertyChanged -= OnVmPropertyChanged;
    }

    /// <summary>
    /// 2.10.10 : quand le texte d'un onglet change (compteurs), la barre d'onglets est remesurée ; sur macOS elle gardait
    /// sinon la largeur du texte précédent et cachait des onglets jusqu'au redimensionnement de la fenêtre.
    /// </summary>
    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(PeopleViewModel.PersonsHeader) or nameof(PeopleViewModel.SuggestionsHeader)
            or nameof(PeopleViewModel.ClustersHeader))) return;
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var item in Tabs.GetLogicalDescendants().OfType<TabItem>()) item.InvalidateMeasure();
            foreach (var panel in Tabs.GetVisualDescendants().OfType<Panel>().Where(p => p.Parent is Avalonia.Controls.Presenters.ItemsPresenter)) panel.InvalidateMeasure();
            Tabs.InvalidateMeasure();
        }, DispatcherPriority.Background);
    }

    private void Select_Click(object? sender, RoutedEventArgs e)
    {
        if (ContextOf<FaceSuggestionViewModel>(sender) is { } suggestion) Vm.CheckboxChanged(suggestion);
        else Vm.UpdateSelection();
    }

    /// <summary>Clic sur un visage : sélection comme dans le Finder ou l'Explorateur (Maj : plage ; Cmd ou Ctrl : un de plus).</summary>
    private void SuggestionFace_Pressed(object? sender, PointerPressedEventArgs e)
    {
        if (TagOf<FaceSuggestionViewModel>(sender) is not { } suggestion) return;
        if (!e.GetCurrentPoint(sender as Visual).Properties.IsLeftButtonPressed) return;
        var keys = e.KeyModifiers;
        var toggle = keys.HasFlag(KeyModifiers.Control) || keys.HasFlag(KeyModifiers.Meta);
        Vm.ClickSuggestion(suggestion, keys.HasFlag(KeyModifiers.Shift), toggle);
        e.Handled = true;
    }

    private void SelectAll_Click(object? sender, RoutedEventArgs e) => Vm.ToggleSelectAll();

    private async void ConfirmSelected_Click(object? sender, RoutedEventArgs e) => await Vm.ConfirmSelectedAsync();

    private async void RejectSelected_Click(object? sender, RoutedEventArgs e) => await Vm.RejectSelectedAsync();

    private PeopleViewModel Vm => (PeopleViewModel)DataContext!;

    private static T? TagOf<T>(object? sender) where T : class => (sender as Control)?.Tag as T;

    private static T? ContextOf<T>(object? sender) where T : class => (sender as Control)?.DataContext as T;

    /// <summary>Nom à donner, avec auto-complétion des personnes déjà nommées (2.3).</summary>
    private async Task<string?> AskNameAsync(string initial, long? renaming = null) =>
        await new NamePromptWindow(Vm.Persons.Select(p => p.Person).ToList(), initial, renaming).ShowDialog<string?>(this);

    private async void Detect_Click(object? sender, RoutedEventArgs e)
    {
        await Vm.Main.DetectMissingFacesAsync();
        await Vm.RefreshAsync();
    }

    /// <summary>Refait la comparaison complète des visages sans nom (les groupes gardés d'une fois à l'autre sont oubliés).</summary>
    private async void Recompute_Click(object? sender, RoutedEventArgs e) => await Vm.RefreshAsync(recomputeGroups: true);

    private void ShowPerson_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<PersonViewModel>(sender) is { } person) Vm.ShowPhotos(person);
    }

    private async void RenamePerson_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<PersonViewModel>(sender) is not { } person) return;
        if (await AskNameAsync(person.Name, person.Person.Id) is { } name) await Vm.RenameAsync(person, name);
    }

    private async void ForgetPerson_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<PersonViewModel>(sender) is not { } person) return;
        var choice = await new RedescribeWindow(Strings.PeopleTitle, string.Format(Strings.PeopleForgetMessage, person.Name),
            string.Empty, string.Empty, 0, Strings.PeopleForget, Strings.PeopleForget, Strings.PeopleForget).ShowDialog<RedescribeChoice>(this);
        if (choice != RedescribeChoice.Cancel) await Vm.ForgetAsync(person);
    }

    private async void RemoveFace_Click(object? sender, RoutedEventArgs e)
    {
        if (ContextOf<FaceTileViewModel>(sender) is { PersonId: { } person } face) await Vm.RejectAsync(face.FaceId, person);
    }

    private async void Confirm_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<FaceSuggestionViewModel>(sender) is { } suggestion) await Vm.ConfirmAsync(suggestion);
    }

    private async void Reject_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<FaceSuggestionViewModel>(sender) is { } suggestion) await Vm.RejectAsync(suggestion.Face.FaceId, suggestion.PersonId);
    }

    private async void NameCluster_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<FaceClusterViewModel>(sender) is not { } cluster) return;
        if (await AskNameAsync(string.Empty) is { } name) await Vm.NameFacesAsync(cluster.FaceIds, name);
    }

    private void ShowCluster_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<FaceClusterViewModel>(sender) is { } cluster) Vm.ShowPhotos(cluster);
    }

    private async void IgnoreCluster_Click(object? sender, RoutedEventArgs e)
    {
        if (TagOf<FaceClusterViewModel>(sender) is { } cluster) await Vm.IgnoreAsync(cluster.FaceIds);
    }

    private async void NameFace_Click(object? sender, RoutedEventArgs e)
    {
        if (ContextOf<FaceTileViewModel>(sender) is not { } face) return;
        if (await AskNameAsync(string.Empty) is { } name) await Vm.NameFacesAsync([face.FaceId], name);
    }

    private async void IgnoreFace_Click(object? sender, RoutedEventArgs e)
    {
        if (ContextOf<FaceTileViewModel>(sender) is { } face) await Vm.IgnoreAsync([face.FaceId]);
    }
}
