using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PhotoDeepView.Core.Keywords;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>Choix fait dans <see cref="KeywordPickerWindow"/> : un mot-clé, la racine, ou un nouveau nom.</summary>
public sealed record KeywordPick(long? KeywordId, string? NewName);

/// <summary>Choisir un mot-clé du thésaurus (avec un filtre), la racine, ou en nommer un nouveau.</summary>
public sealed class KeywordPickerWindow : Window
{
    private sealed record Entry(long? Id, string Label);

    public KeywordPickerWindow(string title, string message, IReadOnlyList<KeywordNode> nodes, IReadOnlySet<long> excluded,
        bool allowRoot, bool allowCreate)
    {
        Title = title;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 480;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var byId = nodes.ToDictionary(n => n.Id);
        string PathOf(long id)
        {
            var parts = new List<string>();
            for (long? c = id; c is { } x && byId.TryGetValue(x, out var n) && parts.Count < 50; c = n.ParentId) parts.Insert(0, n.Name);
            return string.Join(" › ", parts);
        }
        var all = nodes.Where(n => !excluded.Contains(n.Id)).Select(n => new Entry(n.Id, PathOf(n.Id)))
            .OrderBy(e => e.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        var root = new Entry(null, L.T("(à la racine)"));
        var filter = new TextBox { PlaceholderText = L.T("Filtrer…") };
        var list = new ListBox { Height = 330 };
        var create = new Button { IsVisible = false };
        void Refresh()
        {
            var text = KeywordParser.Fold(filter.Text ?? string.Empty);
            var shown = all.Where(e => text.Length == 0 || KeywordParser.Fold(e.Label).Contains(text, StringComparison.Ordinal)).ToList();
            if (allowRoot && text.Length == 0) shown.Insert(0, root);
            list.ItemsSource = shown.Select(e => e.Label).ToList();
            list.Tag = shown;
            if (shown.Count > 0) list.SelectedIndex = 0;
            var name = (filter.Text ?? string.Empty).Trim();
            create.IsVisible = allowCreate && name.Length > 0 && !all.Any(e => KeywordParser.Fold(e.Label.Split(" › ")[^1]) == KeywordParser.Fold(name));
            create.Content = L.F("Créer « {0} »", name);
        }
        filter.TextChanged += (_, _) => Refresh();
        Refresh();
        var ok = new Button { Content = L.T("Choisir"), IsDefault = true, Classes = { "accent" } };
        void Choose()
        {
            if (list.Tag is List<Entry> shown && list.SelectedIndex >= 0 && list.SelectedIndex < shown.Count)
            {
                Close(new KeywordPick(shown[list.SelectedIndex].Id, null));
            }
        }
        ok.Click += (_, _) => Choose();
        list.DoubleTapped += (_, _) => Choose();
        create.Click += (_, _) => Close(new KeywordPick(null, (filter.Text ?? string.Empty).Trim()));
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                filter,
                list,
                create,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } },
            },
        };
        Opened += (_, _) => filter.Focus();
    }
}
