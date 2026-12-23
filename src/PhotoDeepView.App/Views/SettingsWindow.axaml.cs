using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.App.Views;

/// <summary>Fenêtre « Paramètres ». Renvoie les nouveaux réglages, ou null si l'utilisateur annule.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        // La liste des modèles est chargée dès l'ouverture.
        Opened += (_, _) => Vm.RefreshModelsCommand.Execute(null);
    }

    private SettingsViewModel Vm => (SettingsViewModel)DataContext!;

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        if (Vm.BuildResult() is { } result)
        {
            Close(result);
        }
    }

    /// <summary>2.12 : modèles intégrés. Un modèle choisi là est repris ici, et appliqué seulement avec « Enregistrer ».</summary>
    private async void EmbeddedModels_Click(object? sender, RoutedEventArgs e)
    {
        if (Main is null) return;
        await new EmbeddedModelsWindow(Main, Vm.UseEmbeddedModel, () => (Vm.IsEmbeddedProvider ? Vm.Model : null, Vm.IsEmbeddingServer ? null : Vm.EmbeddingModel))
            .ShowDialog(this);
        Vm.RefreshModelsCommand.Execute(null);
    }

    /// <summary>Fenêtre principale, pour la fenêtre des modèles intégrés.</summary>
    public MainViewModel? Main { get; init; }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close((AppSettings?)null);

    private void RemoveExclusions_Click(object? sender, RoutedEventArgs e) =>
        Vm.RemoveExclusions(ExclusionsList.SelectedItems?.OfType<string>() ?? []);

    private async void AddExclusions_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.SettingsExclusionsAdd,
            AllowMultiple = true,
        });
        Vm.AddExclusions(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    private async void BrowseLightroom_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.SettingsLightroomFolder,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            Vm.LightroomFolder = path;
        }
    }
}
