using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core;

/// <summary>Fichier vide ou abîmé : compté une fois en erreur, avec ce message, puis ignoré tant qu'il ne change pas.</summary>
public sealed class DamagedFileException(string message) : IOException(message);

/// <summary>
/// 2.10.8 : reconnaît les fichiers qui ne peuvent pas contenir d'image : vides (0 octet) ou dont le début n'est que
/// des zéros (copie interrompue, secteurs perdus). Lecture seule : le fichier n'est jamais modifié.
/// </summary>
public static class DamagedFiles
{
    public const string Empty = "empty";
    public const string Zeros = "zeros";

    /// <summary>Octets examinés au début du fichier : tout format d'image a son en-tête bien avant.</summary>
    public const int HeaderBytes = 64 * 1024;

    /// <summary>« empty », « zeros », ou null si le début du fichier contient des données.</summary>
    public static string? Inspect(string path, long length)
    {
        if (length == 0) return Empty;
        var buffer = new byte[(int)Math.Min(length, HeaderBytes)];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }
        return read > 0 && buffer.AsSpan(0, read).IndexOfAnyExcept((byte)0) < 0 ? Zeros : null;
    }

    public static string Message(string reason) => reason == Empty
        ? L.T("Fichier vide (0 octet) : il ne contient aucune image. Il ne sera plus relu tant qu'il ne change pas ; récupérez-en une copie si vous en avez une.")
        : L.T("Fichier abîmé : son début ne contient que des zéros, l'image est perdue. Il ne sera plus relu tant qu'il ne change pas ; récupérez-en une copie si vous en avez une.");

    /// <summary>Fichiers notés comme abîmés, par chemin.</summary>
    public static IReadOnlyDictionary<string, DamagedFile> Index(PhotoDatabase database) =>
        database.GetDamagedFiles().ToDictionary(d => d.Path, StringComparer.Ordinal);

    /// <summary>Noté comme abîmé et inchangé depuis (même taille, même date) : inutile de le relire.</summary>
    public static bool StillDamaged(IReadOnlyDictionary<string, DamagedFile> damaged, string path)
    {
        if (damaged.Count == 0 || !damaged.TryGetValue(path, out var known)) return false;
        try
        {
            var info = new FileInfo(path);
            return info.Exists && info.Length == known.SizeBytes
                && new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero) == known.ModifiedUtc;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
