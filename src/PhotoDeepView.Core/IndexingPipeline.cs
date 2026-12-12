using PhotoDeepView.Core.Hashing;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core;

/// <summary>Avancement transmis à l'interface.</summary>
public sealed record IndexingProgress(int Processed, string CurrentPath, string? Error = null);

/// <summary>
/// Enchaîne les étapes pour chaque photo : empreinte → métadonnées → description IA → lien Lightroom.
/// Une photo déjà décrite et inchangée est sautée, ce qui permet de reprendre un traitement interrompu.
/// </summary>
public sealed class IndexingPipeline(
    PhotoDatabase database,
    PhotoScanner scanner,
    PhotoMetadataReader metadataReader,
    IImagePreparer imagePreparer,
    IVisionClient? visionClient,
    VisionSettings visionSettings,
    LightroomIndex? lightroomIndex)
{
    public async Task RunAsync(string rootFolder, IProgress<IndexingProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var processed = 0;
        foreach (var path in scanner.Scan(rootFolder, cancellationToken))
        {
            try
            {
                await ProcessAsync(path, cancellationToken).ConfigureAwait(false);
                progress?.Report(new IndexingProgress(++processed, path));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                progress?.Report(new IndexingProgress(++processed, path, ex.Message));
            }
        }
    }

    internal async Task ProcessAsync(string path, CancellationToken cancellationToken)
    {
        var info = new FileInfo(path);
        var existing = database.GetByPath(path);
        var modified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);

        if (existing is { Status: PhotoStatus.Described } && existing.SizeBytes == info.Length && existing.ModifiedUtc == modified)
        {
            LinkLightroom(existing.Id, path);
            return;
        }

        var sha = await FileHasher.Sha256Async(path, cancellationToken).ConfigureAwait(false);
        var metadata = metadataReader.Read(path);

        var record = new PhotoRecord
        {
            Path = path,
            Sha256 = sha,
            SizeBytes = info.Length,
            ModifiedUtc = modified,
            TakenAt = metadata.TakenAt,
            CameraModel = metadata.CameraModel,
            Latitude = metadata.Latitude,
            Longitude = metadata.Longitude,
            Status = PhotoStatus.MetadataExtracted,
        };

        // Fiche modifiée à la main : on garde les changements de l'utilisateur.
        if (existing is { UserEdited: true })
        {
            record = record with
            {
                TakenAt = existing.TakenAt,
                CameraModel = existing.CameraModel,
                Latitude = existing.Latitude,
                Longitude = existing.Longitude,
                Description = existing.Description,
                DescriptionLanguage = existing.DescriptionLanguage,
                DescriptionModel = existing.DescriptionModel,
                Status = string.IsNullOrEmpty(existing.Description) ? record.Status : PhotoStatus.Described,
                UserEdited = true,
            };
        }

        // Même contenu déjà décrit ailleurs (copie ou déplacement) : on réutilise la description.
        var twin = record.Status == PhotoStatus.Described ? null : database.FindDescribedBySha256(sha);
        if (twin is not null)
        {
            record = record with
            {
                Description = twin.Description,
                DescriptionLanguage = twin.DescriptionLanguage,
                DescriptionModel = twin.DescriptionModel,
                Status = PhotoStatus.Described,
            };
        }

        var id = database.UpsertPhoto(record);
        database.ReplaceMetadata(id, metadata.Entries);

        if (record.Status != PhotoStatus.Described && visionClient is not null && imagePreparer.CanPrepare(path))
        {
            var image = await imagePreparer.PrepareAsync(path, cancellationToken).ConfigureAwait(false);
            var description = await visionClient
                .DescribeAsync(image, PromptBuilder.Build(visionSettings.Language), cancellationToken)
                .ConfigureAwait(false);
            database.UpsertPhoto(record with
            {
                Description = description,
                DescriptionLanguage = visionSettings.Language,
                DescriptionModel = visionSettings.Model,
                Status = PhotoStatus.Described,
            });
        }

        LinkLightroom(id, path);
    }

    private void LinkLightroom(long photoId, string path)
    {
        if (lightroomIndex is not null)
        {
            database.ReplaceLightroomRefs(photoId, lightroomIndex.Find(path));
        }
    }
}
