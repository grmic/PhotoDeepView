using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core;

/// <summary>Résultat de « Analyse par l'IA › Description » pour une photo.</summary>
public enum RedescribeOutcome
{
    Described,

    /// <summary>
    /// Fiche modifiée à la main : laissée telle quelle (l'utilisateur n'a pas confirmé l'écrasement,
    /// ou l'a modifiée pendant que le modèle répondait).
    /// </summary>
    SkippedUserEdited,

    /// <summary>Le fichier n'est plus à son emplacement.</summary>
    FileMissing,

    /// <summary>Format que l'application ne sait pas convertir pour le modèle.</summary>
    NotConvertible,

    /// <summary>La photo n'est plus dans la base.</summary>
    NotFound,
}

/// <summary>
/// Rédige ou refait la description d'une photo déjà indexée avec le prompt actuel (Paramètres › Prompts).
/// La description remplacée est gardée dans l'historique.
/// Le prompt envoyé, le modèle et la date sont enregistrés dans la fiche. Une fiche modifiée à la main
/// n'est remplacée que si <c>overwriteUserEdited</c> est vrai ; elle reste alors marquée comme modifiée,
/// pour que ses autres champs corrigés (date, appareil, position) survivent aux réindexations.
/// </summary>
public sealed class PhotoRedescriber(PhotoDatabase database, IVisionClient vision, IImagePreparer preparer, VisionSettings settings)
{
    /// <summary>Lot sous lequel les descriptions remplacées sont gardées (le même pour toute une tâche).</summary>
    public string HistoryBatch { get; init; } = PhotoDatabase.Iso(DateTimeOffset.UtcNow);

    public async Task<RedescribeOutcome> RedescribeAsync(long photoId, bool overwriteUserEdited, CancellationToken cancellationToken = default)
    {
        var stamp = database.GetUpdatedStamp(photoId);
        var photo = database.GetById(photoId);
        if (photo is null || stamp is null)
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
        // Seuls les champs de description sont écrits, et seulement si la fiche n'a pas changé pendant la réponse du modèle.
        if (!database.SetAiDescription(photoId, description, settings.Language, settings.Model, prompt, stamp, overwriteUserEdited, HistoryBatch))
        {
            return RedescribeOutcome.SkippedUserEdited;
        }
        return RedescribeOutcome.Described;
    }
}
