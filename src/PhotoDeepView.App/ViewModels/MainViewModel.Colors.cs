using PhotoDeepView.Core.ColorAnalysis;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Timeline;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Recherche par couleur dominante et frise chronologique (v1.8). Calculs locaux, sans IA.</summary>
public partial class MainViewModel
{
    /// <summary>Affiche les photos où la couleur domine, avec la part de l'image qu'elle occupe. Renvoie leur nombre.</summary>
    public async Task<int> ShowColorResultsAsync(DominantColor target, string colorName, double minShare)
    {
        var path = DatabasePath;
        var found = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return ColorSearch.Find(db.GetDominantColors(), target, minShare);
        });
        ShowPhotos(found.Select(f => f.Id).ToList(), L.F("couleur {0}", colorName),
            found.ToDictionary(f => f.Id, f => $"{Math.Round(f.Share * 100):0} %"));
        return found.Count;
    }

    public int CountWithoutDominantColors()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.CountWithoutDominantColors();
    }

    public async Task<IReadOnlyList<(long Id, DateTimeOffset? TakenAt)>> GetTakenDatesAsync()
    {
        var path = DatabasePath;
        return await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.GetTakenDates();
        });
    }

    /// <summary>Affiche les photos d'une période de la frise, de la plus ancienne à la plus récente.</summary>
    public void ShowPeriod(IReadOnlyList<(long Id, DateTimeOffset? TakenAt)> dates, TimelineBucket bucket)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(L.Language);
        ShowPhotos(TimelineBuilder.PhotosIn(dates, bucket), bucket.LongLabel(culture));
    }

    /// <summary>Affiche les photos sans date de prise de vue.</summary>
    public void ShowUndated(IReadOnlyList<(long Id, DateTimeOffset? TakenAt)> dates) =>
        ShowPhotos(dates.Where(d => d.TakenAt is null).Select(d => d.Id).ToList(), L.T("sans date de prise de vue"));
}
