using PhotoDeepView.Core.Localization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Une ligne de la liste : la photo et sa vignette, chargée en arrière-plan.</summary>
public partial class PhotoItemViewModel(PhotoRecord photo) : ViewModelBase
{
    // Deux vignettes calculées à la fois au plus, pour ne pas saturer le disque et le processeur.
    private static readonly SemaphoreSlim Throttle = new(2);
    /// <summary>Taille de la vignette demandée (0 : aucune) ; une taille plus grande remplace la petite au zoom.</summary>
    private int _requestedSize;

    public PhotoRecord Photo { get; } = photo;
    public string FileName => Photo.FileName;
    public string? Description => Photo.Description;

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
                _ = LoadThumbnailAsync(source.Cache, source.Token);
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

    public async Task LoadThumbnailAsync(ThumbnailCache cache, CancellationToken cancellationToken)
    {
        if (_requestedSize >= cache.Size) return;
        var previous = _requestedSize;
        _requestedSize = cache.Size;
        await Throttle.WaitAsync(cancellationToken);
        try
        {
            var bytes = await cache.GetOrCreateAsync(Photo, cancellationToken);
            Thumbnail = new Bitmap(new MemoryStream(bytes));
        }
        catch (OperationCanceledException)
        {
            _requestedSize = previous;
        }
        catch (Exception ex) when (ex is IOException or ImageMagick.MagickException or NotSupportedException or UnauthorizedAccessException)
        {
            // Fichier absent (disque débranché) : une image déjà gardée, sinon la ligne reste sans image.
            if (Thumbnail is null && OfflineImages.FindCached(Photo) is { } cached) Thumbnail = new Bitmap(new MemoryStream(cached));
        }
        finally
        {
            Throttle.Release();
        }
    }
}
