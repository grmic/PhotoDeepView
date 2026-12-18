using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Controls;

/// <summary>
/// 2.7 : table de correspondance « dossier d'origine → dossier sur cet ordinateur », avec un aperçu par dossier
/// (photos et catalogues retrouvés, introuvables, conflits) avant d'appliquer quoi que ce soit.
/// </summary>
public sealed class MappingEditor : UserControl
{
    private readonly List<(string Root, TextBox Target, TextBlock Result)> _rows = [];
    private readonly Func<IReadOnlyList<RootMapping>, bool, CancellationToken, Task<MappingPreview>> _preview;
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Button _previewButton = new() { Content = L.T("Aperçu") };
    private CancellationTokenSource? _cts;

    public MappingEditor(IReadOnlyList<(string Root, int Photos)> roots, Func<string, string?> suggest,
        Func<IReadOnlyList<RootMapping>, bool, CancellationToken, Task<MappingPreview>> preview)
    {
        _preview = preview;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 8, RowSpacing = 4 };
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        grid.Children.Add(new TextBlock { Text = L.T("Dossier d'origine"), FontWeight = FontWeight.SemiBold });
        var header2 = new TextBlock { Text = L.T("Dossier sur cet ordinateur"), FontWeight = FontWeight.SemiBold };
        Grid.SetColumn(header2, 1);
        grid.Children.Add(header2);
        var row = 1;
        foreach (var (root, photos) in roots)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var origin = new TextBlock
            {
                Text = $"{root}  ({L.F("{0} photo(s)", photos)})",
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            };
            var target = new TextBox { Text = suggest(root) ?? string.Empty, PlaceholderText = L.T("inchangé") };
            target.TextChanged += (_, _) => Invalidate();
            var browse = new Button { Content = L.T("Choisir…") };
            browse.Click += async (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is not { } top) return;
                var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = root });
                if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } local) target.Text = local;
            };
            var result = new TextBlock { FontSize = 12, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, IsVisible = false };
            Grid.SetRow(origin, row);
            Grid.SetRow(target, row);
            Grid.SetColumn(target, 1);
            Grid.SetRow(browse, row);
            Grid.SetColumn(browse, 2);
            Grid.SetRow(result, row + 1);
            Grid.SetColumn(result, 1);
            Grid.SetColumnSpan(result, 2);
            grid.Children.Add(origin);
            grid.Children.Add(target);
            grid.Children.Add(browse);
            grid.Children.Add(result);
            _rows.Add((root, target, result));
            row += 2;
        }
        _previewButton.Click += async (_, _) => await RunPreviewAsync();
        Content = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                grid,
                new DockPanel
                {
                    Children = { _previewButton, _summary },
                    LastChildFill = true,
                },
            },
        };
        DockPanel.SetDock(_previewButton, Dock.Left);
        _summary.Margin = new Thickness(10, 0, 0, 0);
        _summary.VerticalAlignment = VerticalAlignment.Center;
        _summary.Text = L.T("L'aperçu vérifie, sans rien modifier, combien de photos et de catalogues seront retrouvés.");
    }

    /// <summary>Rang de la première ligne dont le dossier d'origine contient ce texte (-1 s'il n'y en a pas).</summary>
    public int RootIndexOf(string part) => _rows.FindIndex(r => r.Root.Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>Faut-il vérifier les dossiers réseau (\\serveur\…) pendant l'aperçu ?</summary>
    public bool AllowNetwork { get; set; }

    /// <summary>Correspondances indiquées (les lignes vides ou inchangées sont ignorées).</summary>
    public IReadOnlyList<RootMapping> Mappings =>
        _rows.Where(r => !string.IsNullOrWhiteSpace(r.Target.Text) && r.Target.Text!.Trim() != r.Root)
            .Select(r => new RootMapping(r.Root, r.Target.Text!.Trim())).ToList();

    /// <summary>Dernier aperçu calculé pour les correspondances actuelles, ou null.</summary>
    public MappingPreview? LastPreview { get; private set; }

    private void Invalidate()
    {
        LastPreview = null;
        foreach (var r in _rows) r.Result.IsVisible = false;
    }

    public async Task RunPreviewAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var mappings = Mappings;
        _previewButton.IsEnabled = false;
        _summary.Text = L.T("Vérification des fichiers…");
        try
        {
            var preview = await _preview(mappings, AllowNetwork, cts.Token);
            if (cts.IsCancellationRequested) return;
            LastPreview = preview;
            foreach (var r in _rows)
            {
                var index = mappings.ToList().FindIndex(m => m.From == r.Root);
                r.Result.IsVisible = index >= 0;
                if (index >= 0)
                {
                    var p = preview.Rows[index];
                    r.Result.Text = MainViewModel.DescribeMappingRow(p);
                    if (p.Missing + p.Conflicts > 0) r.Result.Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x00));
                    else r.Result.ClearValue(TextBlock.ForegroundProperty);
                }
            }
            _summary.Text = MainViewModel.DescribeMappingPreview(preview);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException or NewerDatabaseException)
        {
            _summary.Text = L.F("Aperçu impossible : {0}", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _previewButton.IsEnabled = true;
        }
    }
}
