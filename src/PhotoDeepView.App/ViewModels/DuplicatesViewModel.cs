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
        $"{MissingCount} photo(s) n'ont pas encore d'empreinte visuelle (indexées avant cette version) et ne sont pas comparées.";

    public MainViewModel Main => main;

    public void Refresh()
    {
        Groups.Clear();
        if (!File.Exists(main.DatabasePath))
        {
            Summary = "Aucune base ouverte.";
            return;
        }
        IReadOnlyList<FingerprintRow> rows;
        using (var db = new PhotoDatabase(main.DatabasePath))
        {
            rows = db.GetFingerprints();
            MissingCount = db.IdsWithoutFingerprint().Count;
            var groups = DuplicateFinder.Find(rows);
            foreach (var g in groups)
            {
                var records = g.Members.Select(m => db.GetById(m.Id)).Where(p => p is not null).Select(p => p!).ToList();
                Groups.Add(new DuplicateGroupViewModel(g, records, main));
            }
        }
        var photos = Groups.Sum(g => g.Members.Count);
        Summary = Groups.Count == 0
            ? $"Aucun doublon ni photo semblable parmi {rows.Count} photo(s) comparée(s)."
            : $"{Groups.Count} groupe(s), {photos} photos, parmi {rows.Count} photo(s) comparée(s). "
              + $"Identiques : {Groups.Count(g => g.Group.Kind == DuplicateKind.Identical)}, "
              + $"semblables : {Groups.Count(g => g.Group.Kind == DuplicateKind.Similar)}, "
              + $"rafales : {Groups.Count(g => g.Group.Kind == DuplicateKind.Burst)}.";
    }
}

public sealed class DuplicateGroupViewModel
{
    public DuplicateGroupViewModel(DuplicateGroup group, IReadOnlyList<Core.Models.PhotoRecord> records, MainViewModel main)
    {
        Group = group;
        var byId = records.ToDictionary(r => r.Id);
        foreach (var m in group.Members)
        {
            if (!byId.TryGetValue(m.Id, out var record)) continue;
            var item = new PhotoItemViewModel(record);
            _ = item.LoadThumbnailAsync(main.Thumbnails, CancellationToken.None);
            Members.Add(new DuplicateMemberViewModel(item, m, m.Id == group.Best.Id));
        }
    }

    public DuplicateGroup Group { get; }

    public string Title => Group.Kind switch
    {
        DuplicateKind.Identical => $"Fichiers identiques ({Members.Count})",
        DuplicateKind.Burst => $"Rafale ({Members.Count})",
        _ => $"Photos semblables ({Members.Count})",
    };

    public string Reason => Group.Reason;

    public List<DuplicateMemberViewModel> Members { get; } = [];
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
        $"{Row.SizeBytes / 1024.0 / 1024.0:0.0} Mo",
        $"netteté {Row.Sharpness:0}",
        Row.TakenAt?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        Row.UserEdited ? "fiche modifiée" : Row.Described ? "décrite" : null,
    }.Where(s => s is not null));
}
