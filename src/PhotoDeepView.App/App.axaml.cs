using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.App.Views;

namespace PhotoDeepView.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Filet de sécurité : une erreur imprévue dans l'interface est notée dans errors.log
        // (dossier des données) au lieu de fermer l'application.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            try
            {
                var folder = Core.Settings.SettingsStore.DefaultDataFolder;
                System.IO.Directory.CreateDirectory(folder);
                System.IO.File.AppendAllText(System.IO.Path.Combine(folder, "errors.log"),
                    $"{System.DateTime.Now:O} {e.Exception}{System.Environment.NewLine}");
            }
            catch (System.IO.IOException)
            {
            }
            e.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (System.OperatingSystem.IsMacOS())
            {
                // Menu de l'application macOS (« PhotoDeepView » à côté de la pomme) : À propos.
                var about = new NativeMenuItem(PhotoDeepView.App.Resources.Strings.MenuAbout);
                about.Click += async (_, _) =>
                {
                    if (desktop.MainWindow is MainWindow main) await main.ShowAboutAsync();
                };
                NativeMenu.SetMenu(this, new NativeMenu { about });
            }

            desktop.MainWindow = new MainWindow
            {
                DataContext = new MainViewModel(),
            };
            // Quitter (Cmd+Q, menu de l'application) : on passe par la fermeture de la fenêtre, qui arrête la tâche
            // en cours et referme la base proprement avant de laisser l'application s'arrêter.
            desktop.ShutdownRequested += (_, e) =>
            {
                if (desktop.MainWindow is { IsVisible: true } window)
                {
                    e.Cancel = true;
                    window.Close();
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}