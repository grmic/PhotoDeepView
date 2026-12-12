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

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close((AppSettings?)null);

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
