using PhotoDeepView.Core.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Fenêtre « Doublons et photos similaires » : groupes trouvés, photo suggérée en tête.</summary>
public partial class DuplicatesViewModel(MainViewModel main) : ViewModelBase
{
    public ObservableCollection<DuplicateGroupViewModel> Groups { get; } = [];

    [ObservableProperty] public partial string Summary { get; private set; } = string.Empty;

    /// <summary>Photos sans empreinte visuelle (indexées avant la v0.4).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissing), nameof(MissingText))]
    public partial int MissingCount { get; private set; }

    public bool HasMissing => MissingCount > 0;

    public string MissingText =>
        L.F("{0} photo(s) n'ont pas encore d'empreinte visuelle (indexées avant cette version) et ne sont pas comparées.", MissingCount);

    public MainViewModel Main => main;

    /// <summary>Calcul en cours (la fenêtre reste utilisable).</summary>
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    /// <summary>Groupes « même fichier indexé plusieurs fois » (chemin écrit autrement), à nettoyer d'un coup.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIndexedTwice))]
    public partial int IndexedTwiceGroups { get; private set; }

    public bool HasIndexedTwice => IndexedTwiceGroups > 0;

    /// <summary>Annulé à la fermeture de la fenêtre et à chaque nouveau calcul : plus aucune vignette n'est préparée.</summary>
    private CancellationTokenSource _cts = new();

    /// <summary>
    /// 2.10.13 : le calcul tourne hors de l'interface et ne lit aucune fiche ni vignette. Chaque groupe ne charge les siennes
    /// qu'au moment où il apparaît à l'écran (liste virtualisée). Avant, les fiches et les vignettes de toutes les photos
    /// (60 000 et plus) étaient chargées d'un coup : la mémoire grimpait à 20 Go.
    /// </summary>
    public async Task RefreshAsync()
    {
        _cts.Cancel();
        _cts.Dispose();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        Groups.Clear();
        IndexedTwiceGroups = 0;
        if (!File.Exists(main.DatabasePath))
        {
            Summary = L.T("Aucune base ouverte.");
            return;
        }
        IsBusy = true;
        Summary = L.T("Recherche des doublons…");
        try
        {
            var path = main.DatabasePath;
            var (rows, missing, groups) = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var all = db.GetFingerprints();
                return (all, db.CountWithoutHash(), DuplicateFinder.Find(all));
            }, token);
            if (token.IsCancellationRequested) return;
            MissingCount = missing;
            foreach (var g in groups) Groups.Add(new DuplicateGroupViewModel(g, main, token));
            IndexedTwiceGroups = groups.Count(g => g.IndexedTwice);
            var photos = groups.Sum(g => g.Members.Count);
            Summary = groups.Count == 0
                ? L.F("Aucun doublon ni photo semblable parmi {0} photo(s) comparée(s).", rows.Count)
                : L.F("{0} groupe(s), {1} photos, parmi {2} photo(s) comparée(s). ", groups.Count, photos, rows.Count)
                  + L.F("Identiques : {0}, ", groups.Count(g => g.Kind == DuplicateKind.Identical))
                  + L.F("semblables : {0}, ", groups.Count(g => g.Kind == DuplicateKind.Similar))
                  + L.F("rafales : {0}.", groups.Count(g => g.Kind == DuplicateKind.Burst))
                  + (IndexedTwiceGroups > 0
                      ? " " + L.F("Dont {0} photo(s) indexée(s) plusieurs fois sous un chemin écrit autrement (pas de vraie copie).",
                          IndexedTwiceGroups)
                      : string.Empty);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!token.IsCancellationRequested) IsBusy = false;
        }
    }

    /// <summary>Fermeture de la fenêtre : on arrête de préparer des vignettes et on lâche les groupes.</summary>
    public void Close()
    {
        _cts.Cancel();
        Groups.Clear();
    }

    /// <summary>
    /// Retire de l'index les fiches en trop des fichiers indexés plusieurs fois, sans les exclure : le fichier reste indexé
    /// une fois, sous la fiche la plus travaillée. Les fiches retirées vont à la corbeille (restaurables).
    /// </summary>
    public int RemoveIndexedTwice()
    {
        var extra = Groups.Where(g => g.Group.IndexedTwice).SelectMany(g => g.Group.Members.Skip(1)).Select(m => m.Id).ToList();
        return extra.Count == 0 ? 0 : main.RemoveFromIndex(extra, exclude: false);
    }

    /// <summary>Nombre de fiches en trop que <see cref="RemoveIndexedTwice"/> retirerait.</summary>
    public int IndexedTwiceExtra => Groups.Where(g => g.Group.IndexedTwice).Sum(g => g.Group.Members.Count - 1);
}

public sealed class DuplicateGroupViewModel(DuplicateGroup group, MainViewModel main, CancellationToken token)
{
    /// <summary>Au plus ce nombre de photos montrées par groupe ; « Afficher dans la liste » les montre toutes.</summary>
    public const int MaxShown = 40;

    private List<DuplicateMemberViewModel>? _members;

    public DuplicateGroup Group { get; } = group;

    public string Title => Group.Kind switch
    {
        DuplicateKind.Identical when Group.IndexedTwice => L.F("Indexée plusieurs fois ({0})", Group.Members.Count),
        DuplicateKind.Identical => L.F("Fichiers identiques ({0})", Group.Members.Count),
        DuplicateKind.Burst => L.F("Rafale ({0})", Group.Members.Count),
        _ => L.F("Photos semblables ({0})", Group.Members.Count),
    };

    public string Reason => Group.Reason;

    public bool HasMore => Group.Members.Count > MaxShown;

    public string MoreText => L.F("… et {0} autre(s) : « Afficher dans la liste » les montre toutes.", Group.Members.Count - MaxShown);

    /// <summary>Lu par l'écran quand le groupe apparaît : ses fiches et vignettes sont chargées à ce moment-là seulement.</summary>
    public List<DuplicateMemberViewModel> Members => _members ??= LoadMembers();

    private List<DuplicateMemberViewModel> LoadMembers()
    {
        var shown = Group.Members.Take(MaxShown).ToList();
        var list = new List<DuplicateMemberViewModel>(shown.Count);
        if (token.IsCancellationRequested || !File.Exists(main.DatabasePath)) return list;
        Dictionary<long, Core.Models.PhotoRecord> byId;
        using (var db = new PhotoDatabase(main.DatabasePath))
            byId = db.GetByIds(shown.Select(m => m.Id).ToList()).ToDictionary(r => r.Id);
        foreach (var m in shown)
        {
            if (!byId.TryGetValue(m.Id, out var record)) continue;
            var item = new PhotoItemViewModel(record);
            _ = item.LoadThumbnailAsync(main.Thumbnails, token);
            list.Add(new DuplicateMemberViewModel(item, m, m.Id == Group.Best.Id));
        }
        return list;
    }
}

public sealed class DuplicateMemberViewModel(PhotoItemViewModel item, FingerprintRow row, bool isBest)
{
    public PhotoItemViewModel Item { get; } = item;
    public FingerprintRow Row { get; } = row;
    public bool IsBest { get; } = isBest;
    public string Badge => IsBest ? "★ Suggérée" : string.Empty;
    public string FileName => Item.FileName;
    public string Path => Row.Path;

    public string Detail => string.Join(" · ", new[]
    {
        L.F("{0:0.0} Mo", Row.SizeBytes / 1024.0 / 1024.0),
        L.F("netteté {0:0}", Row.Sharpness),
        Row.TakenAt?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        Row.UserEdited ? L.T("fiche modifiée") : Row.Described ? L.T("décrite") : null,
    }.Where(s => s is not null));
}
