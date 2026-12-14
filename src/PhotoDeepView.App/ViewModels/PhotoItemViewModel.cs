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

    [ObservableProperty] public partial Bitmap? Thumbnail { get; private set; }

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
