using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.App.Views;

public partial class MainWindow : Window
{
    private static readonly FilePickerFileType DatabaseFileType = new("Base PhotoDeepView") { Patterns = ["*.db"] };

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Chat.Lines.CollectionChanged += (_, _) => ChatScroll.ScrollToEnd();
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.Settings)) BuildMenu();
                };
                BuildMenu();
            }
        };
    }

    private MainViewModel Vm => (MainViewModel)DataContext!;

    /// <summary>
    /// Menu « Fichier ». Construit en code pour tenir à jour la liste des bases récentes.
    /// Sur macOS il apparaît dans la barre de menus du système, sous Windows en haut de la fenêtre.
    /// </summary>
    private void BuildMenu()
    {
        var recent = new NativeMenu();
        foreach (var path in Vm.Settings.RecentDatabases)
        {
            var item = new NativeMenuItem(path);
            item.Click += (_, _) => ShowError(Vm.OpenDatabase(path, create: false));
            recent.Add(item);
        }

        var newDb = new NativeMenuItem(Strings.MenuNewDatabase) { Gesture = new KeyGesture(Key.N, PlatformCommand) };
        newDb.Click += async (_, _) => await NewDatabaseAsync();
        var openDb = new NativeMenuItem(Strings.MenuOpenDatabase) { Gesture = new KeyGesture(Key.O, PlatformCommand) };
        openDb.Click += async (_, _) => await OpenDatabaseAsync();
        var settings = new NativeMenuItem(Strings.MenuSettings) { Gesture = new KeyGesture(Key.OemComma, PlatformCommand) };
        settings.Click += async (_, _) => await ShowSettingsAsync();
        var quit = new NativeMenuItem(Strings.MenuQuit) { Gesture = new KeyGesture(Key.Q, PlatformCommand) };
        quit.Click += (_, _) => Close();

        var file = new NativeMenu
        {
            newDb,
            openDb,
            new NativeMenuItem(Strings.MenuRecentDatabases) { Menu = recent, IsEnabled = recent.Items.Count > 0 },
            new NativeMenuItemSeparator(),
            settings,
            new NativeMenuItemSeparator(),
            quit,
        };
        NativeMenu.SetMenu(this, new NativeMenu { new NativeMenuItem(Strings.MenuFile) { Menu = file } });
    }

    private static KeyModifiers PlatformCommand => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private async Task ShowSettingsAsync()
    {
        var window = new SettingsWindow
        {
            DataContext = new SettingsViewModel(Vm.Settings, MainViewModel.DataFolder, Vm.DatabasePath),
        };
        if (await window.ShowDialog<AppSettings?>(this) is { } result)
        {
            Vm.ApplySettings(result);
        }
    }

    private async Task NewDatabaseAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = Strings.MenuNewDatabase,
            SuggestedFileName = "PhotoDeepView.db",
            DefaultExtension = "db",
            FileTypeChoices = [DatabaseFileType],
            ShowOverwritePrompt = false,
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            ShowError(Vm.OpenDatabase(path, create: true));
        }
    }

    private async Task OpenDatabaseAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.MenuOpenDatabase,
            FileTypeFilter = [DatabaseFileType, FilePickerFileTypes.All],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            ShowError(Vm.OpenDatabase(path, create: false));
        }
    }

    private void ShowError(string? error)
    {
        if (error is not null) Vm.Status = error;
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

    private async void BrowsePhotos_Click(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Strings.PhotoFolder,
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            Vm.PhotoFolder = path;
        }
    }
}
