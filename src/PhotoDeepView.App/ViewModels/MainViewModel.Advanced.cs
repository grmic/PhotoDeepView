using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.6 : recherche avancée (critères techniques combinés à la recherche classique ou en langage naturel).</summary>
public partial class MainViewModel
{
    /// <summary>Critères techniques du panneau « Recherche avancée ».</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AdvancedSummary), nameof(IsAdvancedActive), nameof(CanSaveCollection))]
    public partial TechnicalFilter AdvancedFilter { get; set; } = TechnicalFilter.None;

    /// <summary>Critères appliqués, ou null s'il n'y en a pas.</summary>
    public TechnicalFilter? ActiveAdvancedFilter => AdvancedFilter.IsEmpty ? null : AdvancedFilter;

    public bool IsAdvancedActive => !AdvancedFilter.IsEmpty;

    /// <summary>Texte du bouton : « Recherche avancée » ou le résumé des critères.</summary>
    public string AdvancedSummary => AdvancedFilter.IsEmpty
        ? L.T("Recherche avancée")
        : L.F("Critères : {0}", AdvancedFilter.Describe());

    /// <summary>Applique de nouveaux critères et refait la recherche.</summary>
    public async Task ApplyAdvancedFilterAsync(TechnicalFilter filter)
    {
        AdvancedFilter = filter;
        await SearchAsync();
    }

    /// <summary>Appareils et objectifs de la base, pour la saisie assistée.</summary>
    public (IReadOnlyList<string> Cameras, IReadOnlyList<string> Lenses) GetTechnicalChoices()
    {
        if (!File.Exists(DatabasePath)) return ([], []);
        using var db = new PhotoDatabase(DatabasePath);
        return (db.GetCameraChoices(), db.GetLensChoices());
    }
}
