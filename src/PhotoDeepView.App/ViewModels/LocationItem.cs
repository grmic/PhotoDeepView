using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Une case du filtre « Emplacements » : un dossier ou disque indexé, un site web, ou « Autres emplacements ».</summary>
public partial class LocationItem : ViewModelBase
{
    private readonly Action _changed;

    public LocationItem(string root, string label, bool isWebSite, bool online, int count, bool isOthers, bool isChecked, Action changed)
    {
        (Root, Label, IsWebSite, Online, Count, IsOthers, _changed) = (root, label, isWebSite, online, count, isOthers, changed);
        SetSilently(isChecked);
    }

    /// <summary>Dossier racine (vide pour « Autres emplacements »).</summary>
    public string Root { get; }
    public string Label { get; }
    public bool IsWebSite { get; }
    public bool Online { get; }
    public int Count { get; }

    /// <summary>Photos de la base qui ne sont dans aucun dossier de la liste ni aucun site (dossier retiré, base importée…).</summary>
    public bool IsOthers { get; }

    public string Icon => IsOthers ? "…" : IsWebSite ? "🌐" : "📁";

    /// <summary>Nombre de photos, et « hors ligne » pour un disque débranché.</summary>
    public string Detail => Online ? L.F("{0} photo(s)", Count) : L.F("{0} photo(s) · hors ligne", Count);

    [ObservableProperty]
    public partial bool IsChecked { get; set; } = true;

    private bool _silent;

    /// <summary>Coche ou décoche sans relancer la recherche (plusieurs cases changées d'un coup).</summary>
    public void SetSilently(bool value)
    {
        _silent = true;
        IsChecked = value;
        _silent = false;
    }

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_silent) _changed();
    }
}
