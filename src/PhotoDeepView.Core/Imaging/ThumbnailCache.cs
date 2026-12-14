using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Imaging;

/// <summary>
/// Vignettes JPEG gardées sur disque, nommées par l'empreinte SHA-256 de la photo :
/// une photo déplacée garde sa vignette, une photo modifiée en reçoit une nouvelle.
/// </summary>
public sealed class ThumbnailCache(string folder, int size = 192)
{
    private readonly MagickImagePreparer _preparer = new(maxLongSide: size, jpegQuality: 80);

    public string Folder { get; } = folder;

    /// <summary>Côté long des vignettes de ce cache, en pixels.</summary>
    public int Size => size;

    /// <summary>
    /// Fichier de la vignette. L'empreinte vient de la base : on vérifie que c'est bien une empreinte SHA-256
    /// (64 chiffres hexadécimaux), pour qu'une base piégée ne puisse pas faire écrire hors du dossier (« ../… »).
    /// </summary>
    public string PathFor(PhotoRecord photo) => IsSha256(photo.Sha256)
        ? Path.Combine(Folder, $"{photo.Sha256}-{size}.jpg")
        : throw new InvalidDataException(Localization.L.T("Empreinte de photo invalide dans la base."));

    /// <summary>Vrai pour une empreinte SHA-256 écrite comme PhotoDeepView l'écrit : 64 chiffres hexadécimaux minuscules.</summary>
    public static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    /// <summary>Octets JPEG de la vignette, créée si besoin.</summary>
    public async Task<byte[]> GetOrCreateAsync(PhotoRecord photo, CancellationToken cancellationToken = default)
    {
        var path = PathFor(photo);
        if (File.Exists(path))
        {
            return await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        }

        var image = await _preparer.PrepareAsync(photo.Path, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(Folder);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await File.WriteAllBytesAsync(temp, image.Bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temp, path, overwrite: true);
        return image.Bytes;
    }
}
