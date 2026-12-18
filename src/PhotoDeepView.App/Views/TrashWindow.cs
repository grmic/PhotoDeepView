using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Corbeille (2.6) : photos retirées de la base, gardées avec toute leur fiche pendant un délai (30 jours
/// par défaut) où elles peuvent être restaurées. Les fichiers originaux ne sont jamais touchés, ni à la mise à la
/// corbeille, ni à l'effacement définitif.
/// </summary>
public sealed class TrashWindow : Window
{
    private readonly MainViewModel _main;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 };
    private readonly NumericUpDown _days = new() { Minimum = 1, Maximum = 365, Increment = 1, FormatString = "0", Width = 130 };

    public TrashWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Corbeille");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 560;
        MinWidth = 520;
        MinHeight = 360;
        _days.Value = main.Settings.EffectiveTrashRetentionDays;
        _days.ValueChanged += (_, _) =>
        {
            if (_days.Value is { } v) _main.SetTrashRetentionDays((int)v);
            Refresh();
        };

        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<TrashEntry>((e, _) => e is null ? new TextBlock() : new StackPanel
        {
            Margin = new Thickness(0, 2),
            Children =
            {
                new TextBlock { Text = e.FileName, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = L.F("{0} · retirée le {1} · encore {2} jour(s)", e.Path, e.DeletedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
                        e.DaysLeft(_main.Settings.EffectiveTrashRetentionDays, DateTimeOffset.UtcNow))
                        + (e.Reason.Length > 0 ? " · " + e.Reason : string.Empty),
                    FontSize = 12, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        });

        var restore = new Button { Content = L.T("Restaurer"), Classes = { "accent" } };
        restore.Click += (_, _) =>
        {
            var ids = Selected();
            if (ids.Count == 0) return;
            _info.Text = _main.RestoreFromTrash(ids);
            Refresh();
        };
        var delete = new Button { Content = L.T("Effacer définitivement…") };
        delete.Click += async (_, _) => await DeleteAsync(Selected());
        var empty = new Button { Content = L.T("Vider la corbeille…") };
        empty.Click += async (_, _) => await DeleteAsync(_list.Items.OfType<TrashEntry>().Select(e => e.Id).ToList());
        var selectAll = new Button { Content = L.T("Tout sélectionner") };
        selectAll.Click += (_, _) => _list.SelectAll();

        var help = new TextBlock
        {
            Text = L.T("Retirer une photo de l'index la met ici avec toute sa fiche : description, corrections, mots-clés, visages nommés, séries, tirages et ventes. Elle peut être restaurée telle quelle pendant le délai ci-dessous, puis elle est effacée de la base. Les fichiers photo ne sont jamais supprimés : ni à la mise à la corbeille, ni à l'effacement définitif."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var top = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                help,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new TextBlock { Text = L.T("Garder les photos de la corbeille pendant (jours) :"), VerticalAlignment = VerticalAlignment.Center }, _days },
                },
            },
        };
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { restore, selectAll, delete, empty } };
        var bottom = new StackPanel { Spacing = 8, Children = { buttons, _info } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(16),
            LastChildFill = true,
            Children = { top, bottom, new Border { Margin = new Thickness(0, 8), Child = _list } },
        };
        Opened += (_, _) => Refresh();
    }

    private List<long> Selected() => _list.SelectedItems?.OfType<TrashEntry>().Select(e => e.Id).ToList() ?? [];

    private void Refresh()
    {
        var entries = _main.GetTrash();
        _list.ItemsSource = entries;
        if (entries.Count == 0) _info.Text = L.T("La corbeille est vide.");
    }

    private async Task DeleteAsync(IReadOnlyList<long> ids)
    {
        if (ids.Count == 0) return;
        var choice = await new RedescribeWindow(L.T("Effacer définitivement"),
            L.F("Effacer définitivement {0} photo(s) de la corbeille ?", ids.Count),
            L.T("Leurs fiches ne pourront plus être restaurées (une sauvegarde du travail humain peut encore les réappliquer). Les fichiers photo ne sont pas touchés."),
            string.Empty, 0, L.T("Effacer"), L.T("Effacer"), L.T("Effacer")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        _info.Text = L.F("{0} photo(s) effacée(s) de la corbeille.", _main.DeleteFromTrash(ids));
        Refresh();
    }
}
