using System.Security.Cryptography;

namespace PhotoDeepView.Core.Hashing;

/// <summary>Calcule l'empreinte SHA-256 d'un fichier, pour reconnaître une photo déjà traitée même si elle a été déplacée.</summary>
public static class FileHasher
{
    public static async Task<string> Sha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }
}
