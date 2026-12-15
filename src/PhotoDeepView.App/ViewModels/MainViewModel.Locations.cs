using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Locations;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// Filtre « Emplacements » (2.0) : une case par dossier ou disque à indexer et par site web, avec le nombre de photos.
/// Décocher un emplacement masque ses photos dans la recherche, les collections et les autres listes de photos.
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<LocationItem> Locations { get; } = [];

    /// <summary>Texte du bouton du filtre : « Emplacements : tous » ou « Emplacements : 1 sur 3 ».</summary>
    public string LocationsSummary
    {
        get
        {
            var shown = Locations.Count(l => l.IsChecked);
            return Locations.Count == 0 || shown == Locations.Count
                ? L.T("Emplacements : tous")
                : L.F("Emplacements : {0} sur {1}", shown, Locations.Count);
        }
    }

    /// <summary>Un emplacement au moins est décoché : la liste ne montre pas toute la base.</summary>
    public bool IsLocationFilterActive => Locations.Any(l => !l.IsChecked);

    /// <summary>
    /// Recalcule la liste des emplacements et leur nombre de photos (au démarrage, après une indexation, à l'ajout ou au retrait
    /// d'un dossier, à l'ouverture d'une base). Les cases gardent leur état ; un nouvel emplacement est coché.
    /// </summary>
    public void RefreshLocations(LocationFilter? apply = null)
    {
        var previous = Locations.ToDictionary(l => l.IsOthers ? "\0others" : LocationFilter.NormalizeRoot(l.Root), l => l.IsChecked,
            StringComparer.OrdinalIgnoreCase);
        var entries = new List<(string Root, string Label, bool Web, bool Online)>();
        foreach (var folder in PhotoFolders)
        {
            entries.Add((folder.Path, folder.Path, false, !folder.Missing));
        }
        IReadOnlyList<string> paths = [];
        if (File.Exists(DatabasePath))
        {
            try
            {
                using var db = new PhotoDatabase(DatabasePath);
                foreach (var site in db.GetWebSites()) entries.Add((site.CacheFolder, site.Url, true, true));
                paths = db.GetAllPaths();
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidDataException or NewerDatabaseException or IOException)
            {
                // Base illisible : le message est déjà affiché ailleurs ; pas de filtre.
            }
        }
        // Un même dossier n'apparaît qu'une fois.
        entries = entries.DistinctBy(e => LocationFilter.NormalizeRoot(e.Root), StringComparer.OrdinalIgnoreCase).ToList();
        var roots = entries.Select(e => e.Root).ToList();
        var (counts, others) = LocationFilter.Count(paths, roots);

        bool Checked(string key, string root)
        {
            if (apply is not null)
            {
                return key == "\0others"
                    ? apply.IncludeOthers
                    : apply.Roots.Any(r => string.Equals(LocationFilter.NormalizeRoot(r), LocationFilter.NormalizeRoot(root), StringComparison.OrdinalIgnoreCase));
            }
            return !previous.TryGetValue(key, out var was) || was;
        }

        Locations.Clear();
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            Locations.Add(new LocationItem(e.Root, e.Label, e.Web, e.Online, counts[i], false,
                Checked(LocationFilter.NormalizeRoot(e.Root), e.Root), OnLocationChanged));
        }
        if (others > 0)
        {
            Locations.Add(new LocationItem(string.Empty, L.T("Autres emplacements"), false, true, others, true,
                Checked("\0others", string.Empty), OnLocationChanged));
        }
        OnPropertyChanged(nameof(LocationsSummary));
        OnPropertyChanged(nameof(IsLocationFilterActive));
        OnPropertyChanged(nameof(HasLocations));
    }

    public bool HasLocations => Locations.Count > 1;

    /// <summary>Filtre à appliquer aux recherches ; null quand tous les emplacements sont cochés.</summary>
    public LocationScope? CurrentLocationScope
    {
        get
        {
            if (!IsLocationFilterActive) return null;
            var all = Locations.Where(l => !l.IsOthers).Select(l => l.Root).ToList();
            var filter = new LocationFilter(Locations.Where(l => l.IsChecked && !l.IsOthers).Select(l => l.Root).ToList(),
                Locations.Any(l => l.IsOthers && l.IsChecked) || !Locations.Any(l => l.IsOthers));
            return new LocationScope(filter, all);
        }
    }

    /// <summary>Filtre enregistré avec une collection : null si tous les emplacements sont cochés.</summary>
    private LocationFilter? CurrentLocationFilter => CurrentLocationScope?.Filter;

    private void OnLocationChanged()
    {
        OnPropertyChanged(nameof(LocationsSummary));
        OnPropertyChanged(nameof(IsLocationFilterActive));
        ReapplyLocationFilter();
    }

    /// <summary>Refait l'affichage avec le nouveau filtre (sans relancer l'IA pour une recherche en langage naturel).</summary>
    private void ReapplyLocationFilter()
    {
        if (_lastSearch is not null)
        {
            ShowLastSearch();
        }
        else if (IsSimilarMode)
        {
            _ = RunSimilarAsync();
        }
        else if (_shownIds is { } shown)
        {
            ShowPhotos(shown.Ids, shown.Note, shown.Scores);
        }
        else
        {
            ShowKeywordResults();
        }
    }

    /// <summary>Coche tous les emplacements.</summary>
    [RelayCommand]
    private void ShowAllLocations() => SetLocations(_ => true);

    /// <summary>Ne garde que cet emplacement (clic sur « seulement »).</summary>
    public void ShowOnlyLocation(LocationItem only) => SetLocations(l => ReferenceEquals(l, only));

    private void SetLocations(Func<LocationItem, bool> isChecked)
    {
        foreach (var l in Locations) l.SetSilently(isChecked(l));
        OnLocationChanged();
    }

    /// <summary>Dernière liste affichée par une autre fenêtre (couleur, frise, personne…), pour la refiltrer.</summary>
    private (IReadOnlyList<long> Ids, string Note, IReadOnlyDictionary<long, string>? Scores)? _shownIds;
}
