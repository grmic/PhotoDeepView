using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.Controls;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// 2.7 : Fichier › Emplacements des photos… Les photos ont changé de disque ou de dossier (disque renommé, autre
/// ordinateur, rangement) : on indique le nouveau dossier de chaque ancien, on vérifie l'aperçu, puis on applique.
/// Seuls les chemins enregistrés dans la base changent : aucun fichier n'est copié ni déplacé.
/// </summary>
public sealed class LocationMappingWindow : Window
{
    public LocationMappingWindow(MainViewModel vm)
    {
        Title = L.T("Emplacements des photos");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 860;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 900;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var roots = vm.GetLocationRoots();
        var editor = new MappingEditor(roots, vm.SuggestMapping, (m, network, ct) => vm.PreviewMappingAsync(m, network, ct));
        var network = new CheckBox
        {
            Content = new TextBlock
            {
                Text = L.T("Vérifier aussi les dossiers sur d'autres ordinateurs du réseau (\\\\serveur\\…). Ne cochez que si vous connaissez ces ordinateurs : Windows leur présente votre identité de session."),
                TextWrapping = TextWrapping.Wrap,
            },
            IsVisible = OperatingSystem.IsWindows() || roots.Any(r => Core.Storage.PhotoDatabase.IsNetworkPath(r.Root)),
        };
        network.IsCheckedChanged += (_, _) => editor.AllowNetwork = network.IsChecked == true;
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 };

        var apply = new Button { Content = L.T("Appliquer"), Classes = { "accent" } };
        apply.Click += async (_, _) =>
        {
            var mappings = editor.Mappings;
            if (mappings.Count == 0)
            {
                result.Text = L.T("Indiquez au moins un nouveau dossier.");
                return;
            }
            if (editor.LastPreview is null) await editor.RunPreviewAsync();
            apply.IsEnabled = false;
            result.Text = await vm.ApplyMappingAsync(mappings);
            apply.IsEnabled = true;
        };
        var close = new Button { Content = L.T("Fermer"), IsCancel = true };
        close.Click += (_, _) => Close();

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = L.T("Vos photos ont changé de disque ou de dossier ? Indiquez le nouveau dossier de chaque ancien (Mac ↔ Windows compris), vérifiez l'aperçu, puis appliquez. Les fiches, descriptions, personnes et séries sont gardées ; seuls les chemins enregistrés changent, et une copie de la base est faite avant. Aucun fichier n'est copié ni déplacé."),
                        TextWrapping = TextWrapping.Wrap,
                    },
                    roots.Count == 0 ? new TextBlock { Text = L.T("La base ne contient aucune photo.") } : editor,
                    network,
                    result,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { close, apply } },
                },
            },
        };
        if (roots.Count == 0) apply.IsEnabled = false;
    }
}
