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
