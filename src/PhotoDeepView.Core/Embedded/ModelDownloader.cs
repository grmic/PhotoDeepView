using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Embedded;

/// <summary>Avancement d'un téléchargement (tous les fichiers du modèle).</summary>
/// <param name="Verifying">Téléchargement fini, contrôle de l'empreinte en cours.</param>
/// <param name="BytesPerSecond">Vitesse récente ; 0 si elle n'est pas encore connue.</param>
public sealed record DownloadProgress(long Done, long Total, bool Verifying, double BytesPerSecond)
{
    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)Done / Total, 0, 1);
}

/// <summary>Téléchargement impossible, avec un message pour l'utilisateur.</summary>
public sealed class ModelDownloadException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Télécharge les fichiers d'un modèle. Un téléchargement interrompu (arrêt, réseau coupé, application fermée) reprend où il en
/// était. Chaque fichier est contrôlé (taille et empreinte SHA-256) avant d'être utilisable : jusque-là il garde l'extension .part.
/// </summary>
public sealed class ModelDownloader(HttpClient http, Func<string, long?>? freeSpace = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    /// <summary>Espace gardé libre sur le disque en plus du modèle.</summary>
    internal const long DiskMargin = 1L << 30;

    /// <summary>Coupures de suite sans rien recevoir avant d'abandonner.</summary>
    internal const int MaxFailures = 5;

    /// <summary>Sans aucune donnée pendant ce temps, la connexion est refaite.</summary>
    internal TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);

    private readonly Func<string, long?> _freeSpace = freeSpace ?? FreeSpace;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public async Task DownloadAsync(EmbeddedModel model, string folder, IProgress<DownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        var missing = model.Files.Where(f => !IsComplete(folder, f)).ToList();
        var remaining = missing.Sum(f => f.Size - PartialLength(folder, f));
        if (_freeSpace(folder) is { } free && free < remaining + DiskMargin)
        {
            throw new ModelDownloadException(L.F("Pas assez de place sur le disque : il faut {0} Go libres, il y en a {1}.",
                Gigabytes(remaining + DiskMargin), Gigabytes(free)));
        }

        var done = model.DownloadSize - missing.Sum(f => f.Size);
        foreach (var file in missing)
        {
            await DownloadFileAsync(file, folder, done, model.DownloadSize, progress, cancellationToken).ConfigureAwait(false);
            done += file.Size;
        }
        progress?.Report(new DownloadProgress(model.DownloadSize, model.DownloadSize, false, 0));
    }

    /// <summary>Le fichier est là, entier (son empreinte a été contrôlée avant qu'il prenne son nom définitif).</summary>
    public static bool IsComplete(string folder, EmbeddedModelFile file) =>
        new FileInfo(Path.Combine(folder, file.Name)) is { Exists: true } info && info.Length == file.Size;

    internal static string PartialPath(string folder, EmbeddedModelFile file) => Path.Combine(folder, file.Name + ".part");

    private static long PartialLength(string folder, EmbeddedModelFile file) =>
        new FileInfo(PartialPath(folder, file)) is { Exists: true } info ? Math.Min(info.Length, file.Size) : 0;

    private async Task DownloadFileAsync(EmbeddedModelFile file, string folder, long before, long total,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var part = PartialPath(folder, file);
        var failures = 0;
        while (true)
        {
            var start = PartialLength(folder, file);
            if (start >= file.Size) break;
            try
            {
                await ReceiveAsync(file, part, start, before, total, progress, cancellationToken).ConfigureAwait(false);
                failures = 0;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && IsTransient(ex))
            {
                // Des données reçues depuis la dernière coupure : la connexion est mauvaise mais avance, on continue.
                failures = PartialLength(folder, file) > start ? 1 : failures + 1;
                if (failures >= MaxFailures)
                {
                    throw new ModelDownloadException(L.T("Téléchargement interrompu : connexion Internet coupée ou trop instable. Relancez-le, il reprendra où il en était."), ex);
                }
                await _delay(TimeSpan.FromSeconds(Math.Pow(2, failures)), cancellationToken).ConfigureAwait(false);
            }
        }

        progress?.Report(new DownloadProgress(before + file.Size, total, true, 0));
        if (new FileInfo(part).Length != file.Size || !await HashMatchesAsync(part, file.Sha256, cancellationToken).ConfigureAwait(false))
        {
            File.Delete(part);
            throw new ModelDownloadException(L.F("Le fichier reçu ({0}) n'est pas celui attendu : il a été effacé. Relancez le téléchargement.", file.Name));
        }
        File.Move(part, Path.Combine(folder, file.Name), overwrite: true);
    }

    private async Task ReceiveAsync(EmbeddedModelFile file, string part, long start, long before, long total,
        IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(StallTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
        // Nom du logiciel seulement : aucune information sur l'utilisateur ni sur l'ordinateur.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("PhotoDeepView", null));
        if (start > 0) request.Headers.Range = new RangeHeaderValue(start, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
        if ((int)response.StatusCode is >= 400 and < 500 and not 408 and not 429)
        {
            throw new ModelDownloadException(L.F("Le site de téléchargement a refusé la demande (erreur {0}) : {1}", (int)response.StatusCode, file.Url));
        }
        response.EnsureSuccessStatusCode();

        // Un serveur qui ne sait pas reprendre renvoie tout le fichier : on repart de zéro.
        var resumed = start > 0 && response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == start;
        var written = resumed ? start : 0;
        await using var output = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
        await using var input = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
        var buffer = new byte[1 << 18];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long sinceReport = 0;
        var speed = 0.0;
        while (written < file.Size)
        {
            stall.CancelAfter(StallTimeout);
            var read = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
            if (read == 0) throw new IOException("Réponse incomplète.");
            if (written + read > file.Size)
            {
                output.Close();
                File.Delete(part);
                throw new ModelDownloadException(L.F("Le fichier reçu ({0}) n'est pas celui attendu : il a été effacé. Relancez le téléchargement.", file.Name));
            }
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            written += read;
            sinceReport += read;
            if (clock.ElapsedMilliseconds >= 500)
            {
                var recent = sinceReport / clock.Elapsed.TotalSeconds;
                speed = speed == 0 ? recent : speed * 0.8 + recent * 0.2;
                progress?.Report(new DownloadProgress(before + written, total, false, speed));
                clock.Restart();
                sinceReport = 0;
            }
        }
    }

    private static bool IsTransient(Exception ex) => ex switch
    {
        ModelDownloadException => false,
        // Disque plein ou interdit en écriture : réessayer n'y changerait rien.
        IOException io when (io.HResult & 0xFFFF) is 0x70 or 0x27 or 28 => false,
        UnauthorizedAccessException => false,
        HttpRequestException or IOException or OperationCanceledException => true,
        _ => false,
    };

    private static async Task<bool> HashMatchesAsync(string path, string expected, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return string.Equals(Convert.ToHexString(hash), expected, StringComparison.OrdinalIgnoreCase);
    }

    private static long? FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null; // dossier réseau : place inconnue
        }
    }

    public static string Gigabytes(long bytes) =>
        (bytes / 1e9).ToString(bytes >= 10_000_000_000 ? "0" : "0.0", System.Globalization.CultureInfo.CurrentCulture);
}
