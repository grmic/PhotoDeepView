using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core;

/// <summary>Résultat de « Redécrire avec le prompt actuel » pour une photo.</summary>
public enum RedescribeOutcome
{
    Described,

    /// <summary>Fiche modifiée à la main : laissée telle quelle (l'utilisateur n'a pas confirmé l'écrasement).</summary>
    SkippedUserEdited,

    /// <summary>Le fichier n'est plus à son emplacement.</summary>
    FileMissing,

    /// <summary>Format que l'application ne sait pas convertir pour le modèle.</summary>
    NotConvertible,

    /// <summary>La photo n'est plus dans la base.</summary>
    NotFound,
}

/// <summary>
/// Refait la description d'une photo déjà indexée avec le prompt actuel (Paramètres › Prompts).
/// Le prompt envoyé, le modèle et la date sont enregistrés dans la fiche. Une fiche modifiée à la main
/// n'est remplacée que si <c>overwriteUserEdited</c> est vrai ; elle reste alors marquée comme modifiée,
/// pour que ses autres champs corrigés (date, appareil, position) survivent aux réindexations.
/// </summary>
public sealed class PhotoRedescriber(PhotoDatabase database, IVisionClient vision, IImagePreparer preparer, VisionSettings settings)
{
    public async Task<RedescribeOutcome> RedescribeAsync(long photoId, bool overwriteUserEdited, CancellationToken cancellationToken = default)
    {
        var photo = database.GetById(photoId);
        if (photo is null)
        {
            return RedescribeOutcome.NotFound;
        }
        if (photo.UserEdited && !overwriteUserEdited)
        {
            return RedescribeOutcome.SkippedUserEdited;
        }
        if (!File.Exists(photo.Path))
        {
            return RedescribeOutcome.FileMissing;
        }
        if (!preparer.CanPrepare(photo.Path))
        {
            return RedescribeOutcome.NotConvertible;
        }

        var image = await preparer.PrepareAsync(photo.Path, cancellationToken).ConfigureAwait(false);
        var prompt = PromptBuilder.Build(settings.Language, settings.DescriptionPrompt);
        var description = await vision.DescribeAsync(image, prompt, cancellationToken).ConfigureAwait(false);
        database.UpsertPhoto(photo with
        {
            Description = description,
            DescriptionLanguage = settings.Language,
            DescriptionModel = settings.Model,
            DescriptionPrompt = prompt,
            DescribedUtc = DateTimeOffset.UtcNow,
            Status = PhotoStatus.Described,
        });
        return RedescribeOutcome.Described;
    }
}
