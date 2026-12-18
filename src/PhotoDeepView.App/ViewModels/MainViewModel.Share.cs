using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// 2.9 : archive à partager (anonymisée, chiffrée, avec aperçus) et import d'une archive chiffrée. La base ouverte
/// n'est jamais modifiée : tout se fait sur une copie.
/// </summary>
public partial class MainViewModel
{
    public int PhotoCount()
    {
        using var db = new Core.Storage.PhotoDatabase(DatabasePath);
        return db.GetAllPaths().Count;
    }

    public async Task<string?> ExportSharedArchiveAsync(string archivePath, string appVersion, ShareOptions options)
    {
        if (!File.Exists(DatabasePath)) return Status = L.T("La base est vide : rien à sauvegarder.");
        if (IsRunning) return Status = L.T("Une tâche est déjà en cours : attendez qu'elle se termine.");
        var folders = Settings.EffectivePhotoFolders.Select(f => f.Path).ToList();
        var total = options.PhotoIds?.Count ?? PhotoCount();
        var token = BeginTask(L.T("Archive à partager"), total);
        try
        {
            var preparer = options.PreviewSize > 0 ? new MagickImagePreparer(options.PreviewSize) : null;
            async Task<byte[]?> Source(Core.Models.PhotoRecord photo, CancellationToken ct)
            {
                // Le fichier d'origine d'abord ; s'il n'est pas là (disque débranché), l'aperçu ou la vignette en cache.
                if (preparer is not null && File.Exists(photo.Path) && preparer.CanPrepare(photo.Path))
                {
                    return (await preparer.PrepareAsync(photo.Path, ct).ConfigureAwait(false)).Bytes;
                }
                return OfflineImages.FindCached(photo);
            }
            var progress = new Progress<ShareProgress>(p =>
            {
                TaskDone = p.Done;
                TaskDetail = L.F("Aperçus : {0} sur {1}", p.Done, p.Total);
            });
            TaskDetail = L.T("Copie et anonymisation de la base…");
            var manifest = await Task.Run(() => DatabaseArchive.ExportSharedAsync(DatabasePath, archivePath, folders, appVersion, options, Source, progress, token), token);
            Status = L.F("Archive à partager enregistrée : {0} ({1} photo(s), {2} aperçu(s)).", archivePath, manifest.Photos, manifest.Previews)
                + (manifest.Anonymized.Count > 0 ? " " + L.F("Anonymisée : {0}.", string.Join(", ", manifest.Anonymized)) : string.Empty)
                + (options.Password is not null ? " " + L.T("Chiffrée : transmettez le mot de passe par un autre moyen que l'archive.") : string.Empty);
            return null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return Status = L.T("Arrêté : aucune archive n'a été créée.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException
                                       or Microsoft.Data.Sqlite.SqliteException or System.Security.Cryptography.CryptographicException)
        {
            return Status = L.F("Impossible de créer l'archive : {0}", ex.Message);
        }
        finally
        {
            EndTask();
        }
    }

    /// <summary>Déchiffre une archive vers un fichier temporaire. Lève <see cref="WrongPasswordException"/> si le mot de passe est faux.</summary>
    public static async Task<string> DecryptArchiveAsync(string archivePath, string password)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"pdv-dechiffree-{Guid.NewGuid():N}{DatabaseArchive.Extension}");
        await Task.Run(() => ArchiveCrypto.Decrypt(archivePath, temp, password));
        return temp;
    }

    /// <summary>Après l'import d'une archive à partager : ses aperçus servent à consulter les photos sans leurs fichiers.</summary>
    public void ImportPreviews(string archivePath)
    {
        try
        {
            var copied = DatabaseArchive.ExtractPreviews(archivePath, OfflineImages.Previews.Folder, $"-{OfflineImages.PreviewSize}");
            if (copied > 0)
            {
                Status += " " + L.F("{0} aperçu(s) ajouté(s) pour consulter les photos sans leurs fichiers.", copied);
                _ = SearchAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status += " " + L.F("Aperçus non importés : {0}", ex.Message);
        }
    }
}
