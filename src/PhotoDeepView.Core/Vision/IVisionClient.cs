using PhotoDeepView.Core.Imaging;

namespace PhotoDeepView.Core.Vision;

/// <summary>Demande à un modèle vision de décrire une image.</summary>
public interface IVisionClient
{
    Task<string> DescribeAsync(PreparedImage image, string prompt, CancellationToken cancellationToken = default);
}
