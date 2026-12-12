using PhotoDeepView.Core.Scanning;

namespace PhotoDeepView.Core.Imaging;

/// <summary>Prépare une image pour le modèle vision : format accepté (JPEG/PNG) et taille raisonnable.</summary>
public interface IImagePreparer
{
    /// <summary>Indique si ce format peut être préparé pour le modèle.</summary>
    bool CanPrepare(string path);

    /// <returns>Les octets à envoyer et leur type MIME.</returns>
    Task<PreparedImage> PrepareAsync(string path, CancellationToken cancellationToken = default);
}

public sealed record PreparedImage(byte[] Bytes, string MimeType);

/// <summary>
/// Implémentation minimale : transmet tels quels les JPEG, PNG et WebP.
/// La conversion des RAW et HEIC (et le redimensionnement) reste à faire, voir docs/architecture.md.
/// </summary>
public sealed class PassthroughImagePreparer : IImagePreparer
{
    public bool CanPrepare(string path) => SupportedFormats.Direct.Contains(Path.GetExtension(path));

    public async Task<PreparedImage> PrepareAsync(string path, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!SupportedFormats.Direct.Contains(ext))
        {
            throw new NotSupportedException($"Conversion pas encore disponible pour {ext}.");
        }

        var mime = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg",
        };
        return new PreparedImage(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false), mime);
    }
}
