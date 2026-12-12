using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.ViewModels;

namespace PhotoDeepView.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Chat.Lines.CollectionChanged += (_, _) => ChatScroll.ScrollToEnd();
            }
        };
    }

    /// <summary>Entrée envoie le message du chat.</summary>
    private void ChatInput_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Vm.Chat.SendCommand.CanExecute(null))
        {
            Vm.Chat.SendCommand.Execute(null);
            e.Handled = true;
        }
    }

    private MainViewModel Vm => (MainViewModel)DataContext!;

    private async void BrowsePhotos_Click(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("Choisir le dossier de photos") is { } path)
        {
            Vm.PhotoFolder = path;
        }
    }

    private async void BrowseLightroom_Click(object? sender, RoutedEventArgs e)
    {
        if (await PickFolderAsync("Choisir le dossier des catalogues Lightroom") is { } path)
        {
            Vm.LightroomFolder = path;
        }
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
