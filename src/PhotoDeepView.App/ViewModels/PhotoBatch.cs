using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// 2.11 : paquet de lignes de la liste principale dont les fiches sont lues ensemble, à la première ligne affichée.
/// Avec toute la base dans la liste, seules les fiches des paquets affichés sont lues (une requête par paquet).
/// </summary>
public sealed class PhotoBatch(string databasePath)
{
    /// <summary>Lignes par paquet.</summary>
    public const int Size = 200;

    private readonly List<PhotoItemViewModel> _items = new(Size);
    private readonly object _lock = new();
    private bool _loaded;

    /// <summary>Nombre de lectures dans la base faites par tous les paquets (tests et diagnostic).</summary>
    public static int LoadCount => _loadCount;
    private static int _loadCount;

    internal void Add(PhotoItemViewModel item) => _items.Add(item);

    /// <summary>Lit les fiches de tout le paquet et rend celle de <paramref name="item"/>.</summary>
    internal PhotoRecord Load(PhotoItemViewModel item)
    {
        lock (_lock)
        {
            if (!_loaded)
            {
                _loaded = true;
                Interlocked.Increment(ref _loadCount);
                Dictionary<long, PhotoRecord> found;
                try
                {
                    using var db = new PhotoDatabase(databasePath);
                    found = db.GetByIds(_items.Select(i => i.PhotoId).ToList()).ToDictionary(p => p.Id);
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
                {
                    _loaded = false; // base momentanément occupée : relue à la prochaine demande
                    return Missing(item.PhotoId);
                }
                foreach (var i in _items)
                {
                    // Photo retirée de la base entre-temps : une fiche vide, la ligne reste affichable.
                    i.SetPhoto(found.TryGetValue(i.PhotoId, out var photo) ? photo : Missing(i.PhotoId));
                }
            }
        }
        return item.IsPhotoLoaded ? item.Photo : Missing(item.PhotoId);
    }

    private static PhotoRecord Missing(long id) => new() { Id = id, Path = string.Empty, Sha256 = string.Empty };

    /// <summary>Lignes chargées à la demande pour ces identifiants, dans cet ordre, par paquets de <see cref="Size"/>.</summary>
    public static List<PhotoItemViewModel> CreateItems(IReadOnlyList<long> ids, string databasePath)
    {
        var items = new List<PhotoItemViewModel>(ids.Count);
        PhotoBatch? batch = null;
        for (var i = 0; i < ids.Count; i++)
        {
            if (i % Size == 0) batch = new PhotoBatch(databasePath);
            items.Add(new PhotoItemViewModel(ids[i], batch!));
        }
        return items;
    }
}

/// <summary>
/// Liste principale : remplacée d'un seul coup (une notification) au lieu de milliers d'ajouts, chacun redessiné.
/// </summary>
public sealed class PhotoList : System.Collections.ObjectModel.ObservableCollection<PhotoItemViewModel>
{
    public void ReplaceAll(IEnumerable<PhotoItemViewModel> items)
    {
        CheckReentrancy();
        Items.Clear();
        foreach (var item in items) Items.Add(item);
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
            System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }
}

/// <summary>Fiches des lignes, lues seulement quand on les demande (visionneuse sur toute la liste).</summary>
public sealed class LazyPhotoList(IReadOnlyList<PhotoItemViewModel> items) : IReadOnlyList<PhotoRecord>
{
    public PhotoRecord this[int index] => items[index].Photo;
    public int Count => items.Count;
    public IEnumerator<PhotoRecord> GetEnumerator() => items.Select(i => i.Photo).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
