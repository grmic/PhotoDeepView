using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Comparison;

/// <summary>Résultat de la demande d'une nouvelle description à comparer.</summary>
public enum ProposalOutcome
{
    /// <summary>Une proposition différente de la description en place attend l'avis de l'utilisateur.</summary>
    Proposed,

    /// <summary>Le modèle a écrit exactement la même description : rien à comparer.</summary>
    Identical,

    FileMissing,
    NotConvertible,
    NotFound,
}

/// <summary>
/// 2.8 : demande au modèle actuel une nouvelle description d'une photo déjà décrite et la garde comme
/// <b>proposition</b>, sans toucher à la fiche. L'utilisateur compare ensuite l'ancienne et la nouvelle
/// et choisit laquelle garder.
/// </summary>
public sealed class DescriptionProposer(PhotoDatabase database, IVisionClient vision, IImagePreparer preparer, VisionSettings settings)
{
    public async Task<ProposalOutcome> ProposeAsync(long photoId, CancellationToken cancellationToken = default)
    {
        var photo = database.GetById(photoId);
        if (photo is null) return ProposalOutcome.NotFound;
        if (!File.Exists(photo.Path)) return ProposalOutcome.FileMissing;
        if (!preparer.CanPrepare(photo.Path)) return ProposalOutcome.NotConvertible;

        var image = await preparer.PrepareAsync(photo.Path, cancellationToken).ConfigureAwait(false);
        var prompt = PromptBuilder.Build(settings.Language, settings.DescriptionPrompt);
        // La ligne « NATURE: » (2.10) ne fait pas partie de la description proposée.
        var description = Nature.NatureAnswer.Split(await vision.DescribeAsync(image, prompt, cancellationToken).ConfigureAwait(false)).Text;
        if (string.Equals(description.Trim(), (photo.Description ?? string.Empty).Trim(), StringComparison.Ordinal))
        {
            database.RejectProposals([photoId]);
            return ProposalOutcome.Identical;
        }
        return database.SaveProposal(photoId, description, settings.Language, settings.Model, prompt)
            ? ProposalOutcome.Proposed : ProposalOutcome.NotFound;
    }
}
