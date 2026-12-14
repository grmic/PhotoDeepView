using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>Choix faits avant d'importer une archive.</summary>
public sealed record ImportChoice(IReadOnlyList<RootMapping> Mappings, bool ReplaceCurrent, bool AllowNetworkPaths = false);

/// <summary>
/// Importer une archive : ce qu'elle contient, où sont les photos sur cet ordinateur (un dossier par dossier racine),
/// et où mettre la base (remplacer la base ouverte, sauvegardée avant, ou en créer une nouvelle).
/// </summary>
public sealed class ImportArchiveWindow : Window
{
    private readonly List<(ArchiveRoot Root, TextBox Target)> _rows = [];
    private readonly RadioButton _replace = new() { GroupName = "dest", IsChecked = true };
    private readonly RadioButton _newBase = new() { GroupName = "dest" };
    private readonly CheckBox _allowNetwork = new();

    public ImportArchiveWindow(ArchiveManifest manifest, string currentDatabase)
    {
        Title = L.T("Importer une archive");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 720;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 900;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var culture = CultureInfo.GetCultureInfo(L.Language);
        var info = L.F("Base « {0} » : {1} photo(s), archivée le {2} sur {3} (PhotoDeepView {4}).",
            manifest.DatabaseName, manifest.Photos, manifest.CreatedUtc.ToLocalTime().ToString("g", culture), manifest.Platform, manifest.AppVersion);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 8, RowSpacing = 6 };
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.Children.Add(new TextBlock { Text = L.T("Dossier d'origine"), FontWeight = FontWeight.SemiBold });
        var header2 = new TextBlock { Text = L.T("Dossier sur cet ordinateur"), FontWeight = FontWeight.SemiBold };
        Grid.SetColumn(header2, 1);
        grid.Children.Add(header2);
        var row = 1;
        foreach (var root in manifest.Roots)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var origin = new TextBlock
            {
                Text = $"{root.Path}  ({L.F("{0} photo(s)", root.Photos)})",
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            };
            // Même dossier présent ici (même machine, disque partagé) : rien à changer. Un dossier réseau (\\serveur\…)
            // n'est pas vérifié : sous Windows, le contacter lui présenterait l'identité de la session.
            var target = new TextBox
            {
                Text = !Core.Storage.PhotoDatabase.IsNetworkPath(root.Path) && Directory.Exists(root.Path) ? root.Path : string.Empty,
                PlaceholderText = L.T("inchangé"),
            };
            var browse = new Button { Content = L.T("Choisir…") };
            browse.Click += async (_, _) =>
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = root.Path });
                if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } local) target.Text = local;
            };
            Grid.SetRow(origin, row);
            Grid.SetRow(target, row);
            Grid.SetColumn(target, 1);
            Grid.SetRow(browse, row);
            Grid.SetColumn(browse, 2);
            grid.Children.Add(origin);
            grid.Children.Add(target);
            grid.Children.Add(browse);
            _rows.Add((root, target));
            row++;
        }

        _replace.Content = new TextBlock
        {
            Text = L.F("Remplacer la base ouverte ({0}). Une copie de sauvegarde est faite à côté avant.", Path.GetFileName(currentDatabase)),
            TextWrapping = TextWrapping.Wrap,
        };
        _newBase.Content = L.T("Créer une nouvelle base (vous choisissez le fichier) et l'ouvrir.");

        var servers = manifest.Roots.Select(r => r.Path).Where(Core.Storage.PhotoDatabase.IsNetworkPath)
            .Select(Core.Storage.PhotoDatabase.ServerOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _allowNetwork.IsVisible = servers.Count > 0;
        _allowNetwork.Content = new TextBlock
        {
            Text = L.F("Autoriser les dossiers sur d'autres ordinateurs du réseau ({0}). Ne cochez que si vous connaissez ces ordinateurs : Windows leur présente votre identité de session.", string.Join(", ", servers)),
            TextWrapping = TextWrapping.Wrap,
        };

        var ok = new Button { Content = L.T("Importer"), IsDefault = true, Classes = { "accent" } };
        ok.Click += (_, _) => Close(new ImportChoice(
            _rows.Where(r => !string.IsNullOrWhiteSpace(r.Target.Text) && r.Target.Text!.Trim() != r.Root.Path)
                .Select(r => new RootMapping(r.Root.Path, r.Target.Text!.Trim())).ToList(),
            _replace.IsChecked == true,
            _allowNetwork.IsChecked == true));
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = info, TextWrapping = TextWrapping.Wrap },
                    new TextBlock
                    {
                        Text = L.T("Indiquez où se trouvent les photos sur cet ordinateur. Les chemins enregistrés sont adaptés (Mac ↔ Windows compris) ; un champ vide laisse les chemins tels quels. Les photos ne sont ni copiées ni déplacées."),
                        TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75,
                    },
                    grid,
                    _allowNetwork,
                    _replace,
                    _newBase,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } },
                },
            },
        };
    }
}
