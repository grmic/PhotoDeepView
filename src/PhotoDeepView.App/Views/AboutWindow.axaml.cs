using PhotoDeepView.Core.Localization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PhotoDeepView.App.Views;

/// <summary>Fenêtre « À propos » : nom, version et auteur.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = L.F("Version {0}", AppVersion);
    }

    /// <summary>Version du logiciel (propriété Version de Directory.Build.props), sans le suffixe de compilation.</summary>
    public static string AppVersion
    {
        get
        {
            var info = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? "0.0.0";
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close();
}
