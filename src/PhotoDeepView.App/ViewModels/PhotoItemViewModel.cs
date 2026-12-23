using PhotoDeepView.Core.Localization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Une ligne de la liste : la photo et sa vignette, chargée en arrière-plan.</summary>
public partial class PhotoItemViewModel : ViewModelBase
{
    private PhotoRecord? _photo;
    private readonly PhotoBatch? _batch;

    public PhotoItemViewModel(PhotoRecord photo)
    {
        _photo = photo;
        PhotoId = photo.Id;
    }

    /// <summary>
    /// 2.11 : ligne dont la fiche n'est lue dans la base qu'à son premier affichage, avec celles de son paquet. La liste
    /// principale peut ainsi contenir toute la base (70 000 photos et plus) sans tout lire.
    /// </summary>
    public PhotoItemViewModel(long photoId, PhotoBatch batch)
    {
        PhotoId = photoId;
        _batch = batch;
        batch.Add(this);
    }

    /// <summary>Identifiant de la photo, connu sans lire sa fiche.</summary>
    public long PhotoId { get; }

    /// <summary>La fiche est déjà lue (tests et diagnostic).</summary>
    public bool IsPhotoLoaded => Volatile.Read(ref _photo) is not null;

    /// <summary>Fiche de la photo, lue à la première demande (avec tout son paquet) pour une ligne chargée à la demande.</summary>
    public PhotoRecord Photo => Volatile.Read(ref _photo) ?? _batch!.Load(this);

    /// <summary>Appelé par le paquet : fiche lue.</summary>
    internal void SetPhoto(PhotoRecord photo) => Volatile.Write(ref _photo, photo);

    // Deux vignettes calculées à la fois au plus, pour ne pas saturer le disque et le processeur ; 2.10.14 : la ligne
    // apparue en dernier passe en premier, et une ligne sortie de l'écran avant son tour ne lit rien.
    private static readonly LatestFirstQueue Throttle = new(2);
    /// <summary>Taille de la vignette demandée (0 : aucune) ; une taille plus grande remplace la petite au zoom.</summary>
    private int _requestedSize;

    public string FileName => Photo.FileName;
    public string? Description => Photo.Description;

    /// <summary>2.11.1 : date de prise de vue affichée quand la liste est triée par date de prise de vue (sinon date du fichier, qui sert au tri).</summary>
    public string TakenInfo => Photo.TakenAt is { } taken
        ? L.F("Prise de vue : {0}", FormatDate(taken))
        : L.F("Sans date de prise de vue · fichier : {0}", FormatDate(Photo.ModifiedUtc));

    /// <summary>2.11.1 : dossier affiché quand la liste est triée par dossier.</summary>
    public string FolderInfo => L.F("Dossier : {0}", System.IO.Path.GetDirectoryName(Photo.Path) ?? string.Empty);

    /// <summary>2.11.1 : date de première indexation affichée quand la liste est triée par date d'indexation.</summary>
    public string IndexedInfo => Photo.IndexedUtc is { } indexed
        ? L.F("Indexée le {0}", FormatDate(indexed))
        : L.T("Date d'indexation inconnue");

    private static string FormatDate(DateTimeOffset date) =>
        date.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>Repère court affiché dans la liste pour les photos non colorées.</summary>
    public string? ColorBadge => Photo.ColorMode switch
    {
        ColorMode.BlackAndWhite => L.T("N&B"),
        ColorMode.Toned => L.T("Viré"),
        _ => null,
    };

    public bool HasColorBadge => ColorBadge is not null;

    /// <summary>« Hors ligne » (disque débranché) ou « Introuvable » (fichier déplacé ou supprimé) ; null si le fichier est là.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFileBadge))]
    public partial string? FileBadge { get; set; }

    public bool HasFileBadge => FileBadge is not null;

    /// <summary>L'état du fichier a déjà été vérifié pour cette ligne.</summary>
    public bool FileChecked { get; set; }

    /// <summary>
    /// 2.10.6 : au plus ce nombre de vignettes gardées en mémoire. Avant, chaque ligne de la liste gardait la sienne :
    /// avec 100 000 photos, plusieurs Go, que le modèle d'IA local n'avait plus.
    /// </summary>
    public const int MaxLoadedThumbnails = 1500;

    private static readonly LinkedList<PhotoItemViewModel> Loaded = new();
    private LinkedListNode<PhotoItemViewModel>? _loadedNode;
    private Bitmap? _thumbnail;

    /// <summary>
    /// Où chercher les vignettes de la liste principale (null : vignettes masquées). Une ligne affichée demande la sienne
    /// au moment où elle est liée à l'écran ; les lignes jamais affichées ne chargent rien.
    /// </summary>
    public static Func<(ThumbnailCache Cache, CancellationToken Token)?>? OnDemand { get; set; }

    /// <summary>Nombre de vignettes en mémoire (tests et diagnostic).</summary>
    public static int LoadedCount => Loaded.Count;

    /// <summary>
    /// Vignettes réactivées : les lignes liées à l'écran relisent <see cref="Thumbnail"/> et chargent la leur ;
    /// les autres n'ont personne à prévenir et ne coûtent rien.
    /// </summary>
    public void RequestThumbnail()
    {
        if (_thumbnail is null) OnPropertyChanged(nameof(Thumbnail));
    }

    /// <summary>Une vignette est en mémoire pour cette ligne.</summary>
    public bool HasThumbnail => _thumbnail is not null;

    public Bitmap? Thumbnail
    {
        get
        {
            if (_loadedNode is not null)
            {
                // Vignette lue par l'écran : la plus récente, la dernière à être libérée.
                Loaded.Remove(_loadedNode);
                Loaded.AddLast(_loadedNode);
            }
            else if (_requestedSize == 0 && OnDemand?.Invoke() is { } source)
            {
                _ = LoadThumbnailAsync(source.Cache, source.Token, onlyWhenShown: true);
            }
            return _thumbnail;
        }
        private set
        {
            if (ReferenceEquals(_thumbnail, value)) return;
            var old = _thumbnail;
            _thumbnail = value;
            OnPropertyChanged();
            if (value is null) return;
            if (_loadedNode is null)
            {
                _loadedNode = Loaded.AddLast(this);
                while (Loaded.Count > MaxLoadedThumbnails && Loaded.First is { } oldest && oldest.Value != this) oldest.Value.Release();
            }
            old?.Dispose();
        }
    }

    /// <summary>Libère la vignette (la plus anciennement affichée) ; elle sera relue si la ligne revient à l'écran.</summary>
    private void Release()
    {
        if (_loadedNode is not null) Loaded.Remove(_loadedNode);
        _loadedNode = null;
        _requestedSize = 0;
        var bitmap = _thumbnail;
        _thumbnail = null;
        // La ligne n'est en principe plus à l'écran (sinon elle serait parmi les plus récentes). Si elle l'est encore, la
        // notification lui fait lâcher l'image (et la redemander) avant qu'elle soit libérée, plus tard, hors du dessin.
        OnPropertyChanged(nameof(Thumbnail));
        if (bitmap is not null) Avalonia.Threading.Dispatcher.UIThread.Post(bitmap.Dispose, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Pertinence pour la recherche en langage naturel, ex. « 82 % » (null hors de cette recherche).</summary>
    public string? Score { get; init; }

    public bool HasScore => Score is not null;

    private int _screenCount;
    private bool _everShown;

    /// <summary>
    /// 2.10.14 : la ligne est (ou n'a jamais cessé d'être) à l'écran de la liste principale. Une ligne jamais marquée
    /// compte comme visible : elle vient d'être créée et sa case est en cours de préparation.
    /// </summary>
    public bool IsShown => !_everShown || Volatile.Read(ref _screenCount) > 0;

    /// <summary>Une case de la liste principale affiche cette ligne en ce moment.</summary>
    public bool IsOnScreen => Volatile.Read(ref _screenCount) > 0;

    /// <summary>Une case de la liste principale affiche cette ligne (appelé par la fenêtre).</summary>
    public void MarkShown()
    {
        _everShown = true;
        Interlocked.Increment(ref _screenCount);
        RequestThumbnail();
    }

    /// <summary>La case qui affichait cette ligne est recyclée pour une autre (défilement).</summary>
    public void MarkHidden()
    {
        _everShown = true;
        if (Interlocked.Decrement(ref _screenCount) < 0) Interlocked.Exchange(ref _screenCount, 0);
    }

    /// <summary>
    /// Charge la vignette en arrière-plan. <paramref name="onlyWhenShown"/> : demande de la liste principale,
    /// abandonnée si la ligne n'est plus à l'écran quand vient son tour (elle sera redemandée si elle revient).
    /// </summary>
    public async Task LoadThumbnailAsync(ThumbnailCache cache, CancellationToken cancellationToken, bool onlyWhenShown = false)
    {
        if (_requestedSize >= cache.Size) return;
        var previous = _requestedSize;
        _requestedSize = cache.Size;
        byte[]? bytes;
        try
        {
            // Tout le travail sur fichier (existence, ouverture, lecture de l'original) hors du fil de l'interface :
            // un disque externe en veille ou un partage réseau ne fige plus le défilement.
            var photo = Photo;
            bytes = await Throttle.RunAsync(ct => cache.GetOrCreateAsync(photo, ct), () => !onlyWhenShown || IsShown, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _requestedSize = previous;
            return;
        }
        catch (Exception ex) when (ex is IOException or ImageMagick.MagickException or NotSupportedException or UnauthorizedAccessException
                                       or InvalidDataException or ArgumentException)
        {
            // Fichier absent (disque débranché) : une image déjà gardée, sinon la ligne reste sans image.
            if (Thumbnail is null && OfflineImages.FindCached(Photo) is { } cached) Thumbnail = new Bitmap(new MemoryStream(cached));
            return;
        }
        if (bytes is null)
        {
            // Ligne sortie de l'écran avant son tour : rien n'a été lu. Si elle y est revenue entre-temps, on la redemande.
            if (_requestedSize == cache.Size) _requestedSize = previous;
            if (IsShown && _thumbnail is null && _requestedSize == 0 && OnDemand?.Invoke() is { } source)
                _ = LoadThumbnailAsync(source.Cache, source.Token, onlyWhenShown: true);
            return;
        }
        try
        {
            Thumbnail = new Bitmap(new MemoryStream(bytes));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            // Vignette illisible : la ligne reste sans image.
        }
    }
}
