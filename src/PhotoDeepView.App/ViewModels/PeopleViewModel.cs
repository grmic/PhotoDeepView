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
    [ObservableProperty] public partial string PersonsHeader { get; private set; } = string.Empty;
    [ObservableProperty] public partial string SuggestionsHeader { get; private set; } = string.Empty;
    [ObservableProperty] public partial string ClustersHeader { get; private set; } = string.Empty;
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissing), nameof(MissingText))]
    public partial int MissingCount { get; private set; }

    public bool HasMissing => MissingCount > 0;

    public string MissingText =>
        L.F("{0} photo(s) n'ont pas encore été examinées (indexées avant cette version, ou option désactivée dans Paramètres).", MissingCount);

    public async Task RefreshAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            if (!File.Exists(main.DatabasePath))
            {
                Summary = L.T("Aucune base ouverte.");
                return;
            }
            Summary = L.T("Comparaison des visages…");
            var path = main.DatabasePath;
            var (faces, persons, suggestions, clusters, missing) = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var all = db.GetFaces();
                var people = db.GetPersons();
                return (all, people, FaceClustering.Suggest(all, db.GetFaceRejections()), FaceClustering.Cluster(all),
                    db.IdsWithoutFaceAnalysis().Count);
            });
            MissingCount = missing;

            Persons.Clear();
            Suggestions.Clear();
            Clusters.Clear();
            using (var db = new PhotoDatabase(path))
            {
                var byPerson = faces.Where(f => f.PersonId is not null).GroupBy(f => f.PersonId!.Value).ToDictionary(g => g.Key, g => g.ToList());
                foreach (var person in persons)
                {
                    var sample = byPerson.TryGetValue(person.Id, out var list)
                        ? list.OrderByDescending(f => f.Confidence).Take(FacesPerGroup).Select(f => FaceTileViewModel.Load(db, f)).ToList()
                        : [];
                    Persons.Add(new PersonViewModel(person, sample));
                }
                var names = persons.ToDictionary(p => p.Id, p => p.Name);
                foreach (var s in suggestions.Take(MaxShown))
                {
                    Suggestions.Add(new FaceSuggestionViewModel(FaceTileViewModel.Load(db, s.Face), s.PersonId,
                        names.GetValueOrDefault(s.PersonId, "?"), s.Similarity));
                }
                foreach (var c in clusters.Take(MaxShown))
                {
                    Clusters.Add(new FaceClusterViewModel(c.Faces.Select(f => f.Id).ToList(),
                        c.Faces.Select(f => f.PhotoId).Distinct().ToList(),
                        c.Faces.Take(FacesPerGroup).Select(f => FaceTileViewModel.Load(db, f)).ToList()));
                }
            }
            var unnamed = faces.Count(f => f.PersonId is null && !f.Ignored);
            PersonsHeader = L.F("Personnes nommées ({0})", persons.Count);
            SuggestionsHeader = L.F("À confirmer ({0})", suggestions.Count);
            ClustersHeader = L.F("Sans nom ({0} groupe(s))", clusters.Count);
            Summary = faces.Count == 0
                ? L.T("Aucun visage trouvé pour l'instant.")
                : L.F("{0} visage(s) sur {1} photo(s) : ", faces.Count, faces.Select(f => f.PhotoId).Distinct().Count())
                  + L.F("{0} nommé(s), {1} sans nom, {2} ignoré(s).", faces.Count - unnamed - faces.Count(f => f.Ignored), unnamed, faces.Count(f => f.Ignored));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ChangeAsync(Action<PhotoDatabase> change)
    {
        using (var db = new PhotoDatabase(main.DatabasePath)) change(db);
        main.Detail.ReloadPeople();
        await RefreshAsync();
    }

    public Task NameFacesAsync(IReadOnlyList<long> faceIds, string name) =>
        ChangeAsync(db => db.AssignFaces(faceIds, db.GetOrCreatePerson(name)));

    public Task ConfirmAsync(FaceSuggestionViewModel suggestion) =>
        ChangeAsync(db => db.AssignFaces([suggestion.Face.FaceId], suggestion.PersonId));

    public Task RejectAsync(long faceId, long personId) => ChangeAsync(db => db.RejectFace(faceId, personId));

    public Task IgnoreAsync(IReadOnlyList<long> faceIds) => ChangeAsync(db => db.IgnoreFaces(faceIds));

    public Task RenameAsync(PersonViewModel person, string name) => ChangeAsync(db => db.RenamePerson(person.Person.Id, name));

    public Task ForgetAsync(PersonViewModel person) => ChangeAsync(db => db.DeletePerson(person.Person.Id));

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

public sealed class FaceSuggestionViewModel(FaceTileViewModel face, long personId, string personName, float similarity)
{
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
