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
        // Filet de sécurité : une erreur imprévue dans l'interface est notée dans le journal des erreurs
        // (Aide › Journal des erreurs) au lieu de fermer l'application.
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Core.Diagnostics.ErrorLog.Shared?.Write("ERREUR", Core.Localization.L.T("Interface"), null,
                Core.Diagnostics.ErrorText.Short(e.Exception), e.Exception);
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