using PhotoDeepView.Core.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// Fenêtre « Personnes » : personnes nommées, visages à confirmer, groupes de visages sans nom.
/// Toutes les décisions viennent de l'utilisateur ; les photos et leurs fichiers ne sont jamais modifiés.
/// </summary>
public partial class PeopleViewModel(MainViewModel main) : ViewModelBase
{
    /// <summary>Nombre maximal de groupes sans nom et de suggestions affichés (les plus grands, les plus sûres).</summary>
    public const int MaxShown = 60;

    private const int FacesPerGroup = 16;

    public MainViewModel Main => main;

    public ObservableCollection<PersonViewModel> Persons { get; } = [];
    public ObservableCollection<FaceSuggestionViewModel> Suggestions { get; } = [];
    public ObservableCollection<FaceClusterViewModel> Clusters { get; } = [];

    [ObservableProperty] public partial string Summary { get; private set; } = string.Empty;
    // 2.10.10 : titres jamais vides. Vides à l'ouverture, les onglets restaient invisibles sur macOS tant que la fenêtre
    // n'était pas redimensionnée (la barre d'onglets n'était pas remesurée quand le texte arrivait).
    [ObservableProperty] public partial string PersonsHeader { get; private set; } = L.T("Personnes nommées");
    [ObservableProperty] public partial string SuggestionsHeader { get; private set; } = L.T("À confirmer");
    [ObservableProperty] public partial string ClustersHeader { get; private set; } = L.T("Sans nom");

    /// <summary>Suggestions cochées pour répondre en une fois (2.10.10).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ConfirmSelectedLabel), nameof(RejectSelectedLabel))]
    public partial int SelectedCount { get; private set; }

    public bool HasSelection => SelectedCount > 0;
    public string ConfirmSelectedLabel => L.F("Oui pour les {0} cochée(s)", SelectedCount);
    public string RejectSelectedLabel => L.F("Non pour les {0} cochée(s)", SelectedCount);

    /// <summary>Recompte les suggestions cochées (appelé quand une case change).</summary>
    public void UpdateSelection() => SelectedCount = Suggestions.Count(s => s.IsSelected);

    private FaceSuggestionViewModel? _anchor;

    /// <summary>
    /// Clic sur un visage, comme dans le Finder ou l'Explorateur (2.10.11) : seul, il ne coche que ce visage (ou le
    /// décoche s'il était le seul) ; avec Cmd (Mac) ou Ctrl, il coche ou décoche ce visage sans toucher aux autres ;
    /// avec Maj, il coche tous les visages entre le dernier cliqué et celui-ci.
    /// </summary>
    public void ClickSuggestion(FaceSuggestionViewModel target, bool range, bool toggle)
    {
        var end = Suggestions.IndexOf(target);
        if (end < 0) return;
        var start = _anchor is null ? -1 : Suggestions.IndexOf(_anchor);
        if (range && start >= 0)
        {
            if (!toggle) foreach (var s in Suggestions) s.IsSelected = false;
            for (var i = Math.Min(start, end); i <= Math.Max(start, end); i++) Suggestions[i].IsSelected = true;
        }
        else if (toggle || range)
        {
            target.IsSelected = !target.IsSelected;
            _anchor = target;
        }
        else
        {
            var alone = target.IsSelected && Suggestions.All(s => ReferenceEquals(s, target) || !s.IsSelected);
            foreach (var s in Suggestions) s.IsSelected = false;
            target.IsSelected = !alone;
            _anchor = target;
        }
        UpdateSelection();
    }

    /// <summary>Case cochée ou décochée à la main : elle devient le point de départ d'un Maj+clic.</summary>
    public void CheckboxChanged(FaceSuggestionViewModel target)
    {
        _anchor = target;
        UpdateSelection();
    }

    /// <summary>Coche toutes les suggestions affichées, ou les décoche si elles le sont déjà toutes.</summary>
    public void ToggleSelectAll()
    {
        var all = Suggestions.Count > 0 && Suggestions.All(s => s.IsSelected);
        foreach (var s in Suggestions) s.IsSelected = !all;
        UpdateSelection();
    }

    /// <summary>« Oui » pour toutes les suggestions cochées : une écriture par personne, puis une seule mise à jour.</summary>
    public async Task ConfirmSelectedAsync()
    {
        var chosen = Suggestions.Where(s => s.IsSelected).ToList();
        if (chosen.Count == 0) return;
        var ids = chosen.Select(s => s.Face.FaceId).ToHashSet();
        foreach (var s in chosen) Suggestions.Remove(s);
        _suggestions.RemoveAll(s => ids.Contains(s.Face.Id));
        UpdateSelection();
        UpdateTexts();
        var byPerson = chosen.GroupBy(s => s.PersonId).Select(g => (Person: g.Key, Faces: g.Select(s => s.Face.FaceId).ToArray())).ToList();
        await WriteAsync(db =>
        {
            foreach (var (person, faces) in byPerson) db.AssignFaces(faces, person);
        });
        foreach (var (person, faces) in byPerson) SetFaces(faces, person, false);
        await DropFacesAsync(ids);
        await RemoveShownSuggestionsAsync(ids);
        await ReloadPersonsAsync();
        UpdateTexts();
    }

    /// <summary>« Non » pour toutes les suggestions cochées.</summary>
    public async Task RejectSelectedAsync()
    {
        var chosen = Suggestions.Where(s => s.IsSelected).ToList();
        if (chosen.Count == 0) return;
        var pairs = chosen.Select(s => (s.Face.FaceId, s.PersonId)).ToHashSet();
        foreach (var s in chosen) Suggestions.Remove(s);
        _suggestions.RemoveAll(s => pairs.Contains((s.Face.Id, s.PersonId)));
        UpdateSelection();
        UpdateTexts();
        await WriteAsync(db =>
        {
            foreach (var (face, person) in pairs) db.RejectFace(face, person);
        });
        foreach (var pair in pairs) _rejections.Add(pair);
        var named = pairs.Where(p => _position.TryGetValue(p.FaceId, out var i) && _faces[i].PersonId == p.PersonId)
            .Select(p => p.FaceId).ToList();
        if (named.Count > 0) SetFaces(named, null, false);
        await RemoveShownSuggestionsAsync(pairs.Select(p => p.FaceId).ToHashSet());
        if (named.Count > 0) await ReloadPersonsAsync();
        UpdateTexts();
    }
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    /// <summary>Avancement de la comparaison des visages (0 à 100), visible pendant le calcul.</summary>
    [ObservableProperty] public partial double Progress { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissing), nameof(MissingText))]
    public partial int MissingCount { get; private set; }

    public bool HasMissing => MissingCount > 0;

    public string MissingText =>
        L.F("{0} photo(s) n'ont pas encore été examinées (indexées avant cette version, ou option désactivée dans Paramètres).", MissingCount);

    // État gardé entre deux actions : Oui, Non, Nommer ou Ignorer ne relancent pas la comparaison de tous les visages (2.9.1).
    private List<FaceRow> _faces = [];
    private Dictionary<long, int> _position = [];
    private HashSet<(long FaceId, long PersonId)> _rejections = [];
    private List<FaceSuggestion> _suggestions = [];
    private List<FaceCluster> _clusters = [];
    private List<Person> _persons = [];
    private readonly Dictionary<long, FaceTileViewModel> _tiles = [];
    private CancellationTokenSource? _suggestRun;

    /// <summary>
    /// Lit les visages et les groupe. Les groupes déjà calculés sont repris de la base : seuls les visages nouveaux
    /// (ou redevenus sans nom) sont comparés. <paramref name="recomputeGroups"/> refait la comparaison complète.
    /// </summary>
    public async Task RefreshAsync(bool recomputeGroups = false)
    {
        if (IsBusy) return;
        IsBusy = true;
        _suggestRun?.Cancel();
        try
        {
            if (!File.Exists(main.DatabasePath))
            {
                Summary = L.T("Aucune base ouverte.");
                return;
            }
            Summary = L.T("Comparaison des visages…");
            Progress = 0;
            var path = main.DatabasePath;
            var progress = new Progress<double>(p =>
            {
                Progress = p * 100;
                Summary = L.F("Comparaison des visages… {0:0} %", p * 100);
            });
            var (faces, persons, rejections, suggestions, clusters, missing) = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                if (recomputeGroups) db.ClearFaceGroups();
                var all = db.GetFaces();
                var cached = db.GetFaceGroups();
                var groups = FaceClustering.Cluster(all, cached, out var roots, progress: progress);
                if (roots.Count != cached.Count || roots.Keys.Any(k => !cached.ContainsKey(k))) db.SaveFaceGroups(roots);
                var refused = new HashSet<(long, long)>(db.GetFaceRejections());
                return (all.ToList(), db.GetPersons().ToList(), refused, FaceClustering.Suggest(all, refused).ToList(),
                    groups.ToList(), db.IdsWithoutFaceAnalysis().Count);
            });
            _faces = faces;
            _position = new Dictionary<long, int>(faces.Count);
            for (var i = 0; i < faces.Count; i++) _position[faces[i].Id] = i;
            _rejections = rejections;
            _suggestions = suggestions;
            _clusters = clusters;
            _persons = persons;
            _tiles.Clear();
            MissingCount = missing;
            await ShowPersonsAsync();
            await ShowSuggestionsAsync();
            await ShowClustersAsync();
            UpdateTexts();
        }
        finally
        {
            Progress = 0;
            IsBusy = false;
        }
    }

    /// <summary>Vignettes lues hors du fil de l'interface, gardées pour les affichages suivants.</summary>
    private async Task<Dictionary<long, FaceTileViewModel>> TilesAsync(IEnumerable<FaceRow> faces)
    {
        var missing = faces.Where(f => !_tiles.ContainsKey(f.Id)).DistinctBy(f => f.Id).ToList();
        if (missing.Count > 0)
        {
            var path = main.DatabasePath;
            var loaded = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                return missing.Select(f => FaceTileViewModel.Load(db, f)).ToList();
            });
            foreach (var tile in loaded) _tiles[tile.FaceId] = tile;
        }
        return _tiles;
    }

    private static FaceTileViewModel Tile(Dictionary<long, FaceTileViewModel> tiles, FaceRow face) =>
        tiles[face.Id] is var t && t.PersonId == face.PersonId ? t : new FaceTileViewModel(face.Id, face.PhotoId, face.PersonId, t.Crop);

    private async Task ShowPersonsAsync()
    {
        var byPerson = _faces.Where(f => f.PersonId is not null).GroupBy(f => f.PersonId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(f => f.Confidence).Take(FacesPerGroup).ToList());
        var tiles = await TilesAsync(byPerson.Values.SelectMany(l => l));
        Persons.Clear();
        foreach (var person in _persons)
        {
            Persons.Add(new PersonViewModel(person, byPerson.TryGetValue(person.Id, out var list)
                ? list.Select(f => Tile(tiles, f)).ToList()
                : []));
        }
    }

    /// <summary>Nombre de visages affichés dans « À confirmer », au plus (2.10.12, réglable de 20 à 1000).</summary>
    public const int MinSuggestionsShown = 20, MaxSuggestionsShown = 1000;
    private static int s_suggestionsShown = MaxShown; // gardé tant que l'application reste ouverte
    private int _showVersion;

    /// <summary>Champ « Visages affichés » : changer la valeur recharge la liste en gardant les visages cochés.</summary>
    [ObservableProperty] public partial decimal? SuggestionsShown { get; set; } = s_suggestionsShown;

    private int SuggestionsLimit => (int)Math.Clamp(SuggestionsShown ?? MaxShown, MinSuggestionsShown, MaxSuggestionsShown);

    partial void OnSuggestionsShownChanged(decimal? value)
    {
        s_suggestionsShown = SuggestionsLimit;
        _ = ShowSuggestionsAsync();
    }

    /// <summary>« 60 affichés sur 25 000 » sous la barre de sélection.</summary>
    [ObservableProperty] public partial string ShownText { get; private set; } = string.Empty;

    private async Task ShowSuggestionsAsync()
    {
        var version = ++_showVersion;
        var shown = _suggestions.Take(SuggestionsLimit).ToList();
        var tiles = await TilesAsync(shown.Select(s => s.Face));
        if (version != _showVersion) return; // valeur changée entre-temps (saisie dans le champ)
        var names = _persons.ToDictionary(p => p.Id, p => p.Name);
        var selected = Suggestions.Where(s => s.IsSelected).Select(s => (s.Face.FaceId, s.PersonId)).ToHashSet();
        Suggestions.Clear();
        foreach (var s in shown)
        {
            Suggestions.Add(new FaceSuggestionViewModel(Tile(tiles, s.Face), s.PersonId, names.GetValueOrDefault(s.PersonId, "?"), s.Similarity)
            {
                IsSelected = selected.Contains((s.Face.Id, s.PersonId)),
            });
        }
        UpdateTexts();
    }

    private async Task ShowClustersAsync()
    {
        var shown = _clusters.Take(MaxShown).ToList();
        var tiles = await TilesAsync(shown.SelectMany(c => c.Faces.Take(FacesPerGroup)));
        Clusters.Clear();
        foreach (var c in shown)
        {
            Clusters.Add(new FaceClusterViewModel(c.Faces.Select(f => f.Id).ToList(), c.Faces.Select(f => f.PhotoId).Distinct().ToList(),
                c.Faces.Take(FacesPerGroup).Select(f => Tile(tiles, f)).ToList()));
        }
    }

    private void UpdateTexts()
    {
        UpdateSelection();
        var unnamed = _faces.Count(f => f.PersonId is null && !f.Ignored);
        var ignored = _faces.Count(f => f.Ignored);
        PersonsHeader = L.F("Personnes nommées ({0})", _persons.Count);
        SuggestionsHeader = L.F("À confirmer ({0})", _suggestions.Count);
        ShownText = L.F("{0} affiché(s) sur {1}", Suggestions.Count, _suggestions.Count);
        ClustersHeader = L.F("Sans nom ({0} groupe(s))", _clusters.Count);
        Summary = _faces.Count == 0
            ? L.T("Aucun visage trouvé pour l'instant.")
            : L.F("{0} visage(s) sur {1} photo(s) : ", _faces.Count, _faces.Select(f => f.PhotoId).Distinct().Count())
              + L.F("{0} nommé(s), {1} sans nom, {2} ignoré(s).", _faces.Count - unnamed - ignored, unnamed, ignored);
    }

    /// <summary>Applique un changement à la base hors du fil de l'interface, puis à la copie en mémoire.</summary>
    private async Task WriteAsync(Action<PhotoDatabase> change)
    {
        var path = main.DatabasePath;
        await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            change(db);
        });
        main.Detail.ReloadPeople();
    }

    private void SetFaces(IEnumerable<long> faceIds, long? personId, bool ignored)
    {
        foreach (var id in faceIds)
        {
            if (_position.TryGetValue(id, out var i)) _faces[i] = _faces[i] with { PersonId = personId, Ignored = ignored };
        }
    }

    /// <summary>Retire des visages des suggestions et des groupes affichés, sans recalcul (le groupe garde ses autres visages).</summary>
    private async Task DropFacesAsync(IReadOnlyCollection<long> faceIds)
    {
        var set = faceIds.ToHashSet();
        var suggestionsChanged = _suggestions.RemoveAll(s => set.Contains(s.Face.Id)) > 0;
        var clustersChanged = false;
        for (var i = _clusters.Count - 1; i >= 0; i--)
        {
            if (!_clusters[i].Faces.Any(f => set.Contains(f.Id))) continue;
            var rest = _clusters[i].Faces.Where(f => !set.Contains(f.Id)).ToList();
            if (rest.Count >= 2) _clusters[i] = new FaceCluster(rest);
            else _clusters.RemoveAt(i);
            clustersChanged = true;
        }
        if (clustersChanged)
        {
            _clusters = _clusters.OrderByDescending(c => c.Faces.Count).ToList();
            await ShowClustersAsync();
        }
        if (suggestionsChanged) await RemoveShownSuggestionsAsync(set);
    }

    /// <summary>Retire les suggestions affichées de ces visages et complète la liste avec les suivantes.</summary>
    private async Task RemoveShownSuggestionsAsync(IReadOnlySet<long> faceIds)
    {
        foreach (var vm in Suggestions.Where(s => faceIds.Contains(s.Face.FaceId)).ToList()) Suggestions.Remove(vm);
        var shown = Suggestions.Select(s => s.Face.FaceId).ToHashSet();
        var next = _suggestions.Where(s => !shown.Contains(s.Face.Id)).Take(SuggestionsLimit - Suggestions.Count).ToList();
        if (next.Count == 0) return;
        var tiles = await TilesAsync(next.Select(s => s.Face));
        var names = _persons.ToDictionary(p => p.Id, p => p.Name);
        foreach (var s in next)
        {
            if (Suggestions.Count >= SuggestionsLimit || Suggestions.Any(v => v.Face.FaceId == s.Face.Id)) continue; // clics rapprochés
            if (!_suggestions.Contains(s)) continue;
            Suggestions.Add(new FaceSuggestionViewModel(Tile(tiles, s.Face), s.PersonId, names.GetValueOrDefault(s.PersonId, "?"), s.Similarity));
        }
    }

    private async Task ReloadPersonsAsync()
    {
        var path = main.DatabasePath;
        _persons = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.GetPersons().ToList();
        });
        await ShowPersonsAsync();
    }

    /// <summary>
    /// Après un nouveau nom, les suggestions changent : elles sont recalculées en arrière-plan sur la copie en mémoire
    /// (la fenêtre reste utilisable ; un calcul plus récent remplace celui-ci).
    /// </summary>
    private async Task RecomputeSuggestionsAsync()
    {
        _suggestRun?.Cancel();
        var run = _suggestRun = new CancellationTokenSource();
        var faces = _faces.ToList();
        var rejections = _rejections.ToHashSet();
        try
        {
            var result = await Task.Run(() => FaceClustering.Suggest(faces, rejections, cancellationToken: run.Token).ToList(), run.Token);
            if (run.IsCancellationRequested || IsBusy) return;
            _suggestions = result;
            await ShowSuggestionsAsync();
            UpdateTexts();
        }
        catch (OperationCanceledException)
        {
            // remplacé par un calcul plus récent
        }
    }

    public async Task NameFacesAsync(IReadOnlyList<long> faceIds, string name)
    {
        long person = 0;
        await WriteAsync(db => db.AssignFaces(faceIds, person = db.GetOrCreatePerson(name)));
        SetFaces(faceIds, person, false);
        await DropFacesAsync(faceIds);
        await ReloadPersonsAsync();
        UpdateTexts();
        await RecomputeSuggestionsAsync();
    }

    public async Task ConfirmAsync(FaceSuggestionViewModel suggestion)
    {
        long[] ids = [suggestion.Face.FaceId];
        Suggestions.Remove(suggestion); // réponse immédiate ; la base suit
        _suggestions.RemoveAll(s => s.Face.Id == ids[0]);
        UpdateTexts();
        await WriteAsync(db => db.AssignFaces(ids, suggestion.PersonId));
        SetFaces(ids, suggestion.PersonId, false);
        await DropFacesAsync(ids);
        await RemoveShownSuggestionsAsync(ids.ToHashSet());
        await ReloadPersonsAsync();
        UpdateTexts();
    }

    public async Task RejectAsync(long faceId, long personId)
    {
        var shown = Suggestions.FirstOrDefault(s => s.Face.FaceId == faceId && s.PersonId == personId);
        if (shown is not null) Suggestions.Remove(shown);
        _suggestions.RemoveAll(s => s.Face.Id == faceId && s.PersonId == personId);
        UpdateTexts();
        await WriteAsync(db => db.RejectFace(faceId, personId));
        _rejections.Add((faceId, personId));
        var wasNamed = _position.TryGetValue(faceId, out var i) && _faces[i].PersonId == personId;
        if (wasNamed) SetFaces([faceId], null, false);
        await RemoveShownSuggestionsAsync(new HashSet<long> { faceId });
        if (wasNamed) await ReloadPersonsAsync(); // le visage sera regroupé à la prochaine ouverture
        UpdateTexts();
    }

    public async Task IgnoreAsync(IReadOnlyList<long> faceIds)
    {
        await WriteAsync(db => db.IgnoreFaces(faceIds));
        var wasNamed = faceIds.Any(id => _position.TryGetValue(id, out var i) && _faces[i].PersonId is not null);
        SetFaces(faceIds, null, true);
        await DropFacesAsync(faceIds);
        if (wasNamed) await ReloadPersonsAsync();
        UpdateTexts();
    }

    public async Task RenameAsync(PersonViewModel person, string name)
    {
        long target = person.Person.Id;
        await WriteAsync(db => target = db.RenamePerson(person.Person.Id, name));
        if (target != person.Person.Id)
        {
            // Fusion avec une personne existante.
            SetFaces(_faces.Where(f => f.PersonId == person.Person.Id).Select(f => f.Id).ToList(), target, false);
            _rejections = _rejections.Select(r => r.PersonId == person.Person.Id ? (r.FaceId, target) : r).ToHashSet();
        }
        await ReloadPersonsAsync();
        UpdateTexts();
        await RecomputeSuggestionsAsync();
    }

    /// <summary>Oublier une personne : ses visages redeviennent sans nom et doivent être regroupés (seulement eux).</summary>
    public async Task ForgetAsync(PersonViewModel person)
    {
        await WriteAsync(db => db.DeletePerson(person.Person.Id));
        await RefreshAsync();
    }

    public void ShowPhotos(PersonViewModel person)
    {
        using var db = new PhotoDatabase(main.DatabasePath);
        main.ShowPhotos(db.PhotoIdsOfPerson(person.Person.Id), person.Person.Name);
    }

    public void ShowPhotos(FaceClusterViewModel cluster) => main.ShowPhotos(cluster.PhotoIds, cluster.Title);
}

/// <summary>Vignette d'un visage.</summary>
public sealed class FaceTileViewModel(long faceId, long photoId, long? personId, Bitmap? crop)
{
    public long FaceId { get; } = faceId;
    public long PhotoId { get; } = photoId;
    public long? PersonId { get; } = personId;
    public Bitmap? Crop { get; } = crop;

    internal static FaceTileViewModel Load(PhotoDatabase db, FaceRow face)
    {
        Bitmap? bitmap = null;
        if (db.GetFaceCrop(face.Id) is { Length: > 0 } bytes)
        {
            try
            {
                bitmap = new Bitmap(new MemoryStream(bytes));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                bitmap = null;
            }
        }
        return new FaceTileViewModel(face.Id, face.PhotoId, face.PersonId, bitmap);
    }
}

public sealed class PersonViewModel(Person person, IReadOnlyList<FaceTileViewModel> faces)
{
    public Person Person { get; } = person;
    public string Name => Person.Name;
    public string Detail => L.F("{0} photo(s), {1} visage(s)", Person.PhotoCount, Person.FaceCount);
    public IReadOnlyList<FaceTileViewModel> Faces { get; } = faces;
}

public sealed partial class FaceSuggestionViewModel(FaceTileViewModel face, long personId, string personName, float similarity) : ViewModelBase
{
    /// <summary>Cochée pour « Oui » ou « Non » en une fois (2.10.10).</summary>
    [ObservableProperty] public partial bool IsSelected { get; set; }

    public FaceTileViewModel Face { get; } = face;
    public long PersonId { get; } = personId;
    public string PersonName { get; } = personName;
    public string Question => $"{PersonName} ?";
    public string Detail => L.F("ressemblance {0:0} %", similarity * 100);
}

public sealed class FaceClusterViewModel(IReadOnlyList<long> faceIds, IReadOnlyList<long> photoIds, IReadOnlyList<FaceTileViewModel> faces)
{
    /// <summary>Tous les visages du groupe (les vignettes n'en montrent qu'une partie).</summary>
    public IReadOnlyList<long> FaceIds { get; } = faceIds;
    public IReadOnlyList<long> PhotoIds { get; } = photoIds;
    public IReadOnlyList<FaceTileViewModel> Faces { get; } = faces;
    public string Title => L.F("{0} visages sur {1} photo(s)", FaceIds.Count, PhotoIds.Count);
}
