using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Publishing;
using PhotoDeepView.Core.Series;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Textes de publication et ordre d'exposition (v1.7). Rien n'est enregistré sans validation.</summary>
public partial class MainViewModel
{
    /// <summary>Langue des textes de publication : celle choisie, sinon celle des descriptions.</summary>
    public string PublishLanguage => Settings.PublishLanguage is { Length: > 0 } l ? l : Settings.Vision.Language;

    public void SavePublishPreferences(string language, string instructions)
    {
        if (Settings.PublishLanguage != language || Settings.PublishInstructions != instructions)
        {
            SaveSettings(Settings with { PublishLanguage = language, PublishInstructions = instructions });
        }
    }

    public void SaveExhibitionInstructions(string instructions)
    {
        if (Settings.ExhibitionInstructions != instructions) SaveSettings(Settings with { ExhibitionInstructions = instructions });
    }

    /// <summary>Fait rédiger les trois textes d'une photo par le modèle (sans les enregistrer).</summary>
    public async Task<PublishDraft> WritePublishTextsAsync(long photoId, string language, string instructions, CancellationToken cancellationToken)
    {
        var path = DatabasePath;
        var context = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            var photo = db.GetById(photoId) ?? throw new InvalidOperationException(L.T("Cette photo n'est plus dans la base."));
            var place = db.GetMetadata(photoId)
                .Where(m => m.Tag is "City" or "Sub-location" or "Province/State" or "Country/Primary Location Name"
                    && !string.IsNullOrWhiteSpace(m.Value))
                .Select(m => m.Value!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new PublishContext(photo, db.GetKeywordNamesOfPhoto(photoId), db.GetPersonNamesOfPhoto(photoId),
                place.Count > 0 ? string.Join(", ", place) : null);
        }, cancellationToken);
        if (!File.Exists(context.Photo.Path)) throw new IOException(L.T("Le fichier de cette photo est introuvable ou hors ligne : le modèle a besoin de l'image."));
        var vision = Settings.Vision;
        using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
        var client = VisionClientFactory.CreateInteractive(http, vision);
        return await Task.Run(() => PublishingTextWriter.WriteAsync(client, new MagickImagePreparer(vision.EffectiveImageMaxSide), context,
            language, instructions, cancellationToken), cancellationToken);
    }

    public IReadOnlyList<PublishText> GetPublishTexts(long photoId)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetPublishTexts(photoId);
    }

    /// <summary>Enregistre les textes validés d'une photo (un texte vide efface celui qui était enregistré).</summary>
    public void SavePublishTexts(long photoId, string language, PublishDraft texts, string? model)
    {
        using var db = new PhotoDatabase(DatabasePath);
        foreach (var kind in PublishKinds.All) db.SavePublishText(photoId, kind, language, texts.Get(kind), model);
    }

    /// <summary>Propose un ordre pour la série : par le modèle (récit) ou sur l'ordinateur (transitions visuelles).</summary>
    public async Task<OrderProposal> ProposeExhibitionOrderAsync(PhotoSeries series, bool useAi, string instructions, CancellationToken cancellationToken)
    {
        var path = DatabasePath;
        var photos = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.GetOrderPhotos(series.Id);
        }, cancellationToken);
        if (!useAi) return ExhibitionOrder.VisualFlow(photos);
        var vision = Settings.Vision;
        using var http = PhotoDeepView.Core.Platform.HttpClients.Create(vision.Timeout);
        var client = VisionClientFactory.CreateInteractive(http, vision);
        return await Task.Run(() => ExhibitionOrder.AskAsync(client, photos, L.Language, series.Note, instructions, cancellationToken), cancellationToken);
    }

    /// <summary>Applique un ordre à la série et l'affiche s'il s'agit de la série montrée.</summary>
    public void ApplySeriesOrder(PhotoSeries series, IReadOnlyList<long> order)
    {
        using (var db = new PhotoDatabase(DatabasePath)) db.ReorderSeries(series.Id, order);
        if (ShownSeries?.Id == series.Id) ShowSeries(series);
        Status = L.F("Nouvel ordre appliqué à la série « {0} ».", series.Name);
    }

    /// <summary>Photos (dans l'ordre demandé) pour un aperçu, avec leurs vignettes.</summary>
    public IReadOnlyList<PhotoItemViewModel> LoadItems(IReadOnlyList<long> ids)
    {
        using var db = new PhotoDatabase(DatabasePath);
        var items = ids.Select(db.GetById).OfType<Core.Models.PhotoRecord>().Select(p => new PhotoItemViewModel(p)).ToList();
        foreach (var item in items) _ = item.LoadThumbnailAsync(Thumbnails, CancellationToken.None);
        return items;
    }
}
