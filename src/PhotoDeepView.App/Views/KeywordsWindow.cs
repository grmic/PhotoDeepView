using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Keywords;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Thésaurus de mots-clés : l'arborescence, avec le nombre de photos (sous-mots-clés compris). Renommer, fusionner,
/// ranger ou écarter un mot-clé ne change que la base : ni les fichiers, ni les descriptions, ni les catalogues Lightroom.
/// </summary>
public sealed class KeywordsWindow : Window
{
    private sealed record Row(KeywordNode Node, int Depth, int Total, string Path);

    private readonly MainViewModel _main;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBox _filter = new() { PlaceholderText = L.T("Filtrer les mots-clés…") };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 };
    private IReadOnlyList<KeywordNode> _nodes = [];

    public KeywordsWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Mots-clés");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 720;
        Height = 640;
        MinWidth = 520;
        MinHeight = 420;
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Row>((row, _) => row is null ? new TextBlock() : new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(row.Depth * 18, 0, 0, 0),
            Children =
            {
                new TextBlock { Text = (row.Depth > 0 ? "└ " : string.Empty) + row.Node.Name, FontWeight = row.Depth == 0 ? FontWeight.SemiBold : FontWeight.Normal },
                new TextBlock { Text = row.Total == row.Node.PhotoCount ? $"{row.Total}" : $"{row.Total} ({row.Node.PhotoCount})", Opacity = 0.6, FontSize = 12, VerticalAlignment = VerticalAlignment.Center },
            },
        });
        _list.DoubleTapped += (_, _) => ShowPhotos();
        _filter.TextChanged += (_, _) => Fill();

        Button B(string text, Func<Task> action)
        {
            var b = new Button { Content = text };
            b.Click += async (_, _) =>
            {
                try
                {
                    await action();
                }
                catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or Microsoft.Data.Sqlite.SqliteException)
                {
                    _info.Text = ex.Message;
                }
            };
            return b;
        }
        var show = B(L.T("Afficher les photos"), () => { ShowPhotos(); return Task.CompletedTask; });
        show.Classes.Add("accent");
        var buttons = new WrapPanel
        {
            ItemSpacing = 8, LineSpacing = 8,
            Children =
            {
                show,
                B(L.T("Renommer…"), RenameAsync),
                B(L.T("Fusionner dans…"), MergeAsync),
                B(L.T("Ranger sous…"), MoveAsync),
                B(L.T("Nouveau mot-clé…"), CreateAsync),
                B(L.T("Écarter…"), DeleteAsync),
                B(L.T("Lire les mots-clés de Lightroom"), async () =>
                {
                    _info.Text = L.T("Lecture des catalogues Lightroom…");
                    _info.Text = await _main.ImportLightroomKeywordsAsync();
                    await ReloadAsync(sync: false);
                }),
            },
        };
        var help = new TextBlock
        {
            Text = L.T("Les mots-clés viennent de la ligne « Mots-clés » des descriptions, des métadonnées des fichiers (IPTC, XMP, hiérarchie de Lightroom) et, sur demande, des catalogues Lightroom. Les changements faits ici ne modifient que la base : ni vos fichiers, ni vos descriptions, ni vos catalogues. Ils sont retenus : une description qui emploie un ancien nom rejoint le mot-clé renommé ou fusionné, un mot-clé écarté ne revient pas. Le nombre entre parenthèses compte les photos qui portent le mot-clé lui-même, l'autre ses sous-mots-clés compris."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var top = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 8), Children = { _filter } };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { buttons, _info, help } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, bottom, _list } };
        Opened += async (_, _) => await ReloadAsync(sync: true);
    }

    private KeywordNode? Selected => (_list.SelectedItem as Row)?.Node;

    public async Task ReloadAsync(bool sync)
    {
        if (sync)
        {
            _info.Text = L.T("Mise à jour des mots-clés…");
            await _main.SyncKeywordsAsync();
        }
        var path = _main.DatabasePath;
        _nodes = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.GetKeywordTree();
        });
        Fill();
        _info.Text = L.F("{0} mot(s)-clé(s).", _nodes.Count);
    }

    /// <summary>Arborescence aplatie (chaque mot-clé sous son parent), filtrée en gardant les parents des mots-clés trouvés.</summary>
    private void Fill(long? select = null)
    {
        select ??= Selected?.Id;
        var children = _nodes.ToLookup(n => n.ParentId ?? 0);
        var totals = new Dictionary<long, HashSet<long>>();
        var rows = new List<Row>();
        int Total(KeywordNode n) => n.PhotoCount + children[n.Id].Sum(Total);
        void Walk(long parent, int depth, string prefix)
        {
            foreach (var n in children[parent].OrderBy(n => n.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var path = prefix.Length == 0 ? n.Name : prefix + " › " + n.Name;
                rows.Add(new Row(n, depth, Total(n), path));
                Walk(n.Id, depth + 1, path);
            }
        }
        Walk(0, 0, string.Empty);
        var text = KeywordParser.Fold(_filter.Text ?? string.Empty);
        if (text.Length > 0)
        {
            var keep = rows.Where(r => KeywordParser.Fold(r.Path).Contains(text, StringComparison.Ordinal)).Select(r => r.Path).ToList();
            rows = rows.Where(r => keep.Any(k => k == r.Path || k.StartsWith(r.Path + " › ", StringComparison.Ordinal))).ToList();
        }
        _list.ItemsSource = rows;
        _list.SelectedItem = rows.FirstOrDefault(r => r.Node.Id == select) ?? rows.FirstOrDefault();
    }

    private void ShowPhotos()
    {
        if (Selected is not { } node) return;
        using var db = new PhotoDatabase(_main.DatabasePath);
        _main.ShowPhotos(db.PhotoIdsWithKeyword(node.Id), L.F("mot-clé « {0} »", node.Name));
    }

    private async Task RenameAsync()
    {
        if (Selected is not { } node) return;
        var name = await new TextPromptWindow(L.T("Renommer le mot-clé"),
            L.F("Nouveau nom pour « {0} » ({1} photo(s)). Toutes ses photos suivent ; s'il existe déjà au même niveau, les deux sont fusionnés.", node.Name, node.PhotoCount),
            node.Name, L.T("Renommer")).ShowDialog<string?>(this);
        if (name is null) return;
        long id;
        using (var db = new PhotoDatabase(_main.DatabasePath)) id = db.RenameKeyword(node.Id, name);
        await ReloadAsync(sync: false);
        Fill(id);
    }

    private async Task MergeAsync()
    {
        if (Selected is not { } node) return;
        var excluded = Descendants(node.Id);
        var pick = await new KeywordPickerWindow(L.T("Fusionner"), L.F("Fusionner « {0} » dans :", node.Name), _nodes, excluded, false, false)
            .ShowDialog<KeywordPick?>(this);
        if (pick?.KeywordId is not { } target) return;
        using (var db = new PhotoDatabase(_main.DatabasePath)) db.MergeKeywords(node.Id, target);
        await ReloadAsync(sync: false);
        Fill(target);
    }

    private async Task MoveAsync()
    {
        if (Selected is not { } node) return;
        var pick = await new KeywordPickerWindow(L.T("Ranger"), L.F("Ranger « {0} » (avec ses sous-mots-clés) sous :", node.Name), _nodes, Descendants(node.Id), true, true)
            .ShowDialog<KeywordPick?>(this);
        if (pick is null) return;
        long id;
        using (var db = new PhotoDatabase(_main.DatabasePath))
        {
            var parent = pick.NewName is { } name ? db.CreateKeyword(name) : pick.KeywordId;
            id = db.MoveKeyword(node.Id, parent);
        }
        await ReloadAsync(sync: false);
        Fill(id);
    }

    private async Task CreateAsync()
    {
        var name = await new TextPromptWindow(L.T("Nouveau mot-clé"),
            Selected is { } parent ? L.F("Nom du nouveau mot-clé, rangé sous « {0} » :", parent.Name) : L.T("Nom du nouveau mot-clé :"),
            string.Empty, L.T("Créer")).ShowDialog<string?>(this);
        if (name is null) return;
        long id;
        using (var db = new PhotoDatabase(_main.DatabasePath)) id = db.CreateKeyword(name, Selected?.Id);
        await ReloadAsync(sync: false);
        Fill(id);
    }

    private async Task DeleteAsync()
    {
        if (Selected is not { } node) return;
        var choice = await new RedescribeWindow(L.T("Écarter le mot-clé"),
            L.F("Écarter « {0} » ?", node.Name),
            L.T("Il est retiré de toutes les photos et ne reviendra pas aux prochaines mises à jour ; ses sous-mots-clés remontent d'un niveau. Les descriptions et les fichiers ne sont pas modifiés."),
            string.Empty, 0, L.T("Écarter"), L.T("Écarter"), L.T("Écarter")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        using (var db = new PhotoDatabase(_main.DatabasePath)) db.DeleteKeyword(node.Id);
        await ReloadAsync(sync: false);
    }

    private HashSet<long> Descendants(long id)
    {
        var result = new HashSet<long> { id };
        bool added;
        do
        {
            added = false;
            foreach (var n in _nodes.Where(n => n.ParentId is { } p && result.Contains(p) && !result.Contains(n.Id)))
            {
                result.Add(n.Id);
                added = true;
            }
        } while (added);
        return result;
    }
}
