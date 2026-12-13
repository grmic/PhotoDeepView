using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Un attribut dans la liste de la fenêtre d'export : coché ou non, à sa place dans l'ordre.</summary>
public sealed partial class ExportFieldChoice(ExportField field, bool isChecked) : ObservableObject
{
    public ExportField Field { get; } = field;
    public string Label => Field.Label;
    public string Group => Field.GroupLabel;

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = isChecked;
}

/// <summary>Attributs de l'export : cases à cocher, ordre (Monter, Descendre) et préréglages.</summary>
public sealed partial class ExportFieldsViewModel : ObservableObject
{
    public static string CustomPreset => L.T("Personnalisé");
    private bool _applyingPreset;

    public ExportFieldsViewModel(IReadOnlyList<string>? chosen)
    {
        var keys = ExportFields.Resolve(chosen).Select(f => f.Key).ToList();
        foreach (var field in keys.Select(k => ExportFields.Find(k)!).Concat(ExportFields.All.Where(f => !keys.Contains(f.Key))))
        {
            var choice = new ExportFieldChoice(field, keys.Contains(field.Key));
            choice.PropertyChanged += (_, _) => UpdatePreset();
            Fields.Add(choice);
        }
        PresetNames = [.. ExportFields.Presets.Select(p => L.T(p.Name)), CustomPreset];
        UpdatePreset();
    }

    public ObservableCollection<ExportFieldChoice> Fields { get; } = [];

    public IReadOnlyList<string> PresetNames { get; }

    [ObservableProperty]
    public partial string Preset { get; set; } = CustomPreset;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand), nameof(MoveDownCommand))]
    public partial ExportFieldChoice? Selected { get; set; }

    /// <summary>Clés cochées, dans l'ordre de la liste.</summary>
    public IReadOnlyList<string> ChosenKeys => Fields.Where(f => f.IsChecked).Select(f => f.Field.Key).ToList();

    partial void OnPresetChanged(string value)
    {
        if (_applyingPreset || ExportFields.Presets.FirstOrDefault(p => L.T(p.Name) == value) is not { Keys: { } keys } || keys.Count == 0) return;
        _applyingPreset = true;
        // Les attributs du préréglage passent en tête, dans son ordre ; les autres restent dessous, décochés.
        var ordered = keys.Select(k => Fields.First(f => f.Field.Key == k)).Concat(Fields.Where(f => !keys.Contains(f.Field.Key))).ToList();
        Fields.Clear();
        foreach (var choice in ordered)
        {
            choice.IsChecked = keys.Contains(choice.Field.Key);
            Fields.Add(choice);
        }
        _applyingPreset = false;
    }

    private void UpdatePreset()
    {
        if (_applyingPreset) return;
        var chosen = ChosenKeys;
        var match = ExportFields.Presets.FirstOrDefault(p => p.Keys.SequenceEqual(chosen)).Name is { } name ? L.T(name) : null;
        _applyingPreset = true;
        Preset = match ?? CustomPreset;
        _applyingPreset = false;
    }

    private bool CanMoveUp() => Selected is not null && Fields.IndexOf(Selected) > 0;
    private bool CanMoveDown() => Selected is not null && Fields.IndexOf(Selected) < Fields.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveUp() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveDown() => Move(1);

    private void Move(int delta)
    {
        if (Selected is not { } item) return;
        var index = Fields.IndexOf(item);
        Fields.Move(index, index + delta);
        Selected = item;
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        UpdatePreset();
    }
}
