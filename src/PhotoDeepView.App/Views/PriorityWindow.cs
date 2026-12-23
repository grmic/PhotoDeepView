using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Priorités de la description par l'IA (2.6) : une file de critères. Les photos du premier critère sont
/// décrites d'abord, puis celles du deuxième… ; ensuite l'IA continue avec les autres photos, ou s'arrête.
/// La file s'applique après la passe rapide d'une indexation et à « Décrire les photos sans description ».
/// </summary>
public sealed class PriorityWindow : Window
{
    private readonly MainViewModel _main;
    private readonly CheckBox _enabled = new() { Content = L.T("Appliquer ces priorités à la description par l'IA") };
    private readonly ListBox _rules = new() { SelectionMode = SelectionMode.Single, MinHeight = 160 };
    private readonly RadioButton _continue = new() { Content = L.T("Puis continuer normalement avec les autres photos"), GroupName = "after" };
    private readonly RadioButton _stop = new() { Content = L.T("Puis s'arrêter (les autres photos attendent)"), GroupName = "after" };
    private readonly ComboBox _presets = new() { MinWidth = 220 };
    private readonly TextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private PriorityQueue _queue;
    private IReadOnlyList<int> _counts = [];

    public PriorityWindow(MainViewModel main)
    {
        _main = main;
        _queue = main.DescriptionPriority.DeepCopy();
        Title = L.T("Priorités de la description par l'IA");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 640;
        MinWidth = 560;
        MinHeight = 440;
        _enabled.IsChecked = main.DescriptionPriorityEnabled;
        _enabled.IsCheckedChanged += (_, _) => Save();
        _continue.IsChecked = !_queue.StopAfterRules;
        _stop.IsChecked = _queue.StopAfterRules;
        _stop.IsCheckedChanged += (_, _) =>
        {
            _queue = _queue with { StopAfterRules = _stop.IsChecked == true };
            Save();
        };
        _rules.DoubleTapped += async (_, _) => await EditAsync();

        Button B(string text, Func<Task> action, bool accent = false)
        {
            var b = new Button { Content = text };
            if (accent) b.Classes.Add("accent");
            b.Click += async (_, _) => await action();
            return b;
        }
        var add = B(L.T("Ajouter un critère…"), AddAsync, accent: true);
        var edit = B(L.T("Modifier…"), EditAsync);
        var up = B("↑", () => Move(-1));
        var down = B("↓", () => Move(1));
        var remove = B(L.T("Retirer"), () =>
        {
            if (_rules.SelectedIndex < 0) return Task.CompletedTask;
            var rules = _queue.Rules.ToList();
            rules.RemoveAt(_rules.SelectedIndex);
            _queue = _queue with { Rules = rules };
            Save();
            return Task.CompletedTask;
        });
        var loadPreset = B(L.T("Charger"), () =>
        {
            if (_presets.SelectedItem is not PriorityPreset p) return Task.CompletedTask;
            _queue = p.Queue.DeepCopy();
            _continue.IsChecked = !_queue.StopAfterRules;
            _stop.IsChecked = _queue.StopAfterRules;
            Save();
            return Task.CompletedTask;
        });
        var presetName = new TextBox { PlaceholderText = L.T("Nom du préréglage"), MinWidth = 200 };
        var savePreset = B(L.T("Enregistrer comme préréglage"), () =>
        {
            if (string.IsNullOrWhiteSpace(presetName.Text) || _queue.IsEmpty) return Task.CompletedTask;
            _main.SavePriorityPreset(presetName.Text, _queue);
            presetName.Text = string.Empty;
            RefreshPresets();
            return Task.CompletedTask;
        });
        var deletePreset = B(L.T("Supprimer le préréglage"), () =>
        {
            if (_presets.SelectedItem is PriorityPreset p) _main.DeletePriorityPreset(p.Name);
            RefreshPresets();
            return Task.CompletedTask;
        });
        var describe = B(L.T("Décrire maintenant les photos sans description"), async () =>
        {
            Save();
            if (_main.DescribeMissingCommand.CanExecute(null)) await _main.DescribeMissingCommand.ExecuteAsync(null);
        });
        _presets.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<PriorityPreset>((p, _) => new TextBlock { Text = p?.Name ?? string.Empty });

        var help = new TextBlock
        {
            Text = L.T("Les photos du premier critère sont décrites d'abord, puis celles du deuxième, et ainsi de suite. Une photo ne compte qu'une fois, dans le premier critère auquel elle répond. La file s'applique après la passe rapide d'une indexation, à Fichier › Décrire les photos sans description et à « Décrire en priorité les photos sans description » (clic droit sur des photos › Analyse par l'IA)."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                help,
                _enabled,
                _rules,
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { add, edit, up, down, remove } },
                _continue,
                _stop,
                _preview,
                new TextBlock { Text = L.T("Préréglages"), FontWeight = FontWeight.SemiBold },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { _presets, loadPreset, deletePreset } },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { presetName, savePreset } },
                describe,
            },
        };
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = content } };
        Opened += (_, _) =>
        {
            RefreshPresets();
            Refresh();
        };
    }

    private void RefreshPresets() => _presets.ItemsSource = _main.PriorityPresets.ToList();

    private void Save()
    {
        _main.SaveDescriptionPriority(_queue, _enabled.IsChecked == true);
        Refresh();
    }

    private async void Refresh()
    {
        var selected = _rules.SelectedIndex;
        _rules.ItemsSource = _queue.Rules.Select((r, i) => new StackPanel
        {
            Margin = new Thickness(0, 2),
            Children =
            {
                new TextBlock { Text = $"{i + 1}. {r.Name}", FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = r.Describe() + (i < _counts.Count ? " · " + L.F("{0} photo(s) en attente", _counts[i]) : string.Empty),
                    FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
                },
            },
        }).ToList();
        if (selected >= 0 && selected < _queue.Rules.Count) _rules.SelectedIndex = selected;
        if (_queue.IsEmpty)
        {
            _preview.Text = L.T("Aucun critère : les photos sont décrites dans l'ordre des dossiers de la liste.");
            return;
        }
        try
        {
            var plan = await _main.PreviewPriorityAsync(_queue);
            if (!_counts.SequenceEqual(plan.PerRule))
            {
                _counts = plan.PerRule;
                Refresh();
                return;
            }
            var first = plan.PerRule.Sum();
            _preview.Text = L.F("Photos sans description répondant aux critères : {0}.", first)
                + " " + (_queue.StopAfterRules
                    ? L.F("Les {0} autres attendront.", plan.Others)
                    : L.F("Les {0} autres suivront.", plan.Paths.Count - first));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            _preview.Text = ex.Message;
        }
    }

    private async Task AddAsync()
    {
        if (await new PriorityRuleWindow(_main, null).ShowDialog<PriorityRule?>(this) is not { } rule) return;
        _queue = _queue with { Rules = [.. _queue.Rules, rule] };
        _counts = [];
        Save();
    }

    private async Task EditAsync()
    {
        var index = _rules.SelectedIndex;
        if (index < 0 || index >= _queue.Rules.Count) return;
        if (await new PriorityRuleWindow(_main, _queue.Rules[index]).ShowDialog<PriorityRule?>(this) is not { } rule) return;
        var rules = _queue.Rules.ToList();
        rules[index] = rule;
        _queue = _queue with { Rules = rules };
        _counts = [];
        Save();
    }

    private Task Move(int delta)
    {
        var index = _rules.SelectedIndex;
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _queue.Rules.Count) return Task.CompletedTask;
        var rules = _queue.Rules.ToList();
        (rules[index], rules[target]) = (rules[target], rules[index]);
        _queue = _queue with { Rules = rules };
        _counts = [];
        Save();
        _rules.SelectedIndex = target;
        return Task.CompletedTask;
    }
}
