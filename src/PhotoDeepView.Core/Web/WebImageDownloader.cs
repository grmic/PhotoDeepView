using System.Security.Cryptography;
using System.Text;
using ImageMagick;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Web;

/// <summary>Résultat d'un téléchargement : le fichier en cache, ou la raison pour laquelle l'image est ignorée.</summary>
public sealed record WebDownload(string? Path, string? Skipped, bool FromCache = false);

/// <summary>
/// Télécharge les images d'un site dans le cache de PhotoDeepView, une seule fois chacune
/// (« cache-du-site/empreinte-de-l-adresse/nom.jpg »). Seuls JPEG, PNG et WebP sont gardés, reconnus d'après leur contenu
/// (pas d'après ce que dit le serveur) et enregistrés avec la bonne extension. Les petites images (icônes, logos) sont ignorées.
/// </summary>
public sealed class WebImageDownloader(HttpClient http, WebCrawlOptions options)
{
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    /// <summary>Pause entre deux téléchargements (celle du site, robots.txt compris).</summary>
    public TimeSpan Delay { get; set; } = options.Delay;

    /// <summary>Dossier d'une image dans le cache du site : dérivé de son adresse, donc stable d'une mise à jour à l'autre.</summary>
    public static string FolderFor(string cacheFolder, Uri url) =>
        Path.Combine(cacheFolder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url.AbsoluteUri)))[..16]);

    /// <summary>Fichier déjà téléchargé pour cette adresse, s'il existe.</summary>
    public static string? CachedFile(string cacheFolder, Uri url)
    {
        var folder = FolderFor(cacheFolder, url);
        return Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder).FirstOrDefault(f => HtmlImageExtractor.ImageExtensions.Contains(Path.GetExtension(f)))
            : null;
    }

    public async Task<WebDownload> DownloadAsync(Uri url, string cacheFolder, CancellationToken cancellationToken)
    {
        if (CachedFile(cacheFolder, url) is { } cached) return new WebDownload(cached, null, FromCache: true);

        var wait = _lastRequest + Delay - DateTimeOffset.UtcNow;
        if (wait > TimeSpan.Zero) await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        _lastRequest = DateTimeOffset.UtcNow;

        byte[] bytes;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("image/webp, image/jpeg, image/png;q=0.9, image/*;q=0.5");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new WebDownload(null, L.F("erreur {0}", (int)response.StatusCode));
            if (response.Content.Headers.ContentLength > options.MaxImageBytes) return new WebDownload(null, L.T("image trop volumineuse"));
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > options.MaxImageBytes) return new WebDownload(null, L.T("image trop volumineuse"));
                buffer.Write(chunk, 0, read);
            }
            bytes = buffer.ToArray();
        }
        catch (HttpRequestException ex)
        {
            return new WebDownload(null, ex.Message);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new WebDownload(null, L.T("délai dépassé"));
        }

        if (Sniff(bytes) is not { } format) return new WebDownload(null, L.T("pas une image JPEG, PNG ou WebP"));
        if (!IsLargeEnough(bytes, format.Format)) return new WebDownload(null, L.T("image trop petite"));

        var folder = FolderFor(cacheFolder, url);
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, NameFor(url) + format.Extension);
        var temp = target + ".part";
        await File.WriteAllBytesAsync(temp, bytes, cancellationToken).ConfigureAwait(false);
        File.Move(temp, target, overwrite: true);
        return new WebDownload(target, null);
    }

    /// <summary>Format d'après les premiers octets du fichier ; null si ce n'est ni JPEG, ni PNG, ni WebP.</summary>
    internal static (MagickFormat Format, string Extension)? Sniff(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return (MagickFormat.Jpeg, ".jpg");
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return (MagickFormat.Png, ".png");
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8)) return (MagickFormat.WebP, ".webp");
        return null;
    }

    private bool IsLargeEnough(byte[] bytes, MagickFormat format)
    {
        MagickSecurity.Apply();
        try
        {
            using var image = new MagickImage();
            image.Ping(bytes, new MagickReadSettings { Format = format });
            return Math.Max(image.Width, image.Height) >= (uint)Math.Max(1, options.MinImageSide);
        }
        catch (MagickException)
        {
            return false; // illisible
        }
    }

    /// <summary>Nom lisible tiré de l'adresse (« papillon-blanc »), sans caractère interdit.</summary>
    internal static string NameFor(Uri url)
    {
        var name = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(url.AbsolutePath.TrimEnd('/')));
        name = SafeName(name);
        return string.IsNullOrWhiteSpace(name) ? "image" : name.Length > 80 ? name[..80] : name;
    }

    private static string SafeName(string text)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['\\', '/', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var sb = new StringBuilder(text.Length);
        foreach (var c in text) sb.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);
        return sb.ToString().Trim().Trim('.');
    }
}
