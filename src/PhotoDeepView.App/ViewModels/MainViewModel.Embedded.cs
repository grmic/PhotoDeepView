using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.12 : modèles d'IA intégrés (choix, dossier, essai).</summary>
public partial class MainViewModel
{
    /// <summary>Aucun réglage n'existait au démarrage : PhotoDeepView vient d'être installé.</summary>
    public bool IsFirstLaunch { get; }

    /// <summary>Vrai une seule fois, au premier lancement d'une nouvelle installation.</summary>
    public bool ShouldProposeEmbeddedModel()
    {
        if (!IsFirstLaunch || Settings.EmbeddedModelProposed) return false;
        SaveSettings(Settings with { EmbeddedModelProposed = true });
        return true;
    }

    /// <summary>Modèles intégrés utilisés actuellement (vision, recherche) ; null si un serveur fait ce travail.</summary>
    public (string? Vision, string? Embedding) EmbeddedModelsInUse => (
        Settings.Vision.Provider == VisionProvider.Embedded ? Settings.Vision.Model : null,
        Settings.EffectiveEmbedding is { Provider: VisionProvider.Embedded, Enabled: true } e ? e.Model : null);

    /// <summary>Utilise un modèle intégré, tout de suite.</summary>
    public void UseEmbeddedModel(EmbeddedModel model)
    {
        var previous = CurrentDescriptionModel;
        ApplySettings(Settings.WithEmbeddedModel(model));
        Status = L.F("Modèle intégré utilisé : {0}.", model.Name);
        if (model.Kind == EmbeddedModelKind.Vision) SuggestComparisonAfterModelChange(previous);
    }

    public void SetEmbeddedModelsFolder(string folder) => SaveSettings(Settings with { EmbeddedModelsFolder = folder });

    /// <summary>
    /// Essaie un modèle vision installé sur une photo de la base (ou l'icône de l'application si la base est vide). Rien n'est
    /// enregistré. Renvoie la réponse, le nom de la photo et les durées.
    /// </summary>
    public async Task<(string Answer, string Photo, EmbeddedRun Run)> TryEmbeddedModelAsync(EmbeddedModel model, CancellationToken token)
    {
        EmbeddedEngine.Shared.AllowRetry();
        var vision = Settings.Vision with { Provider = VisionProvider.Embedded, Model = model.Id };
        var path = DatabasePath;
        return await Task.Run(async () =>
        {
            var preparer = new MagickImagePreparer(vision.EffectiveImageMaxSide);
            string? sample = null;
            if (File.Exists(path))
            {
                using var db = new PhotoDatabase(path);
                sample = ModelBenchmark.PickSamples(db, preparer, 1).FirstOrDefault();
            }
            PreparedImage image;
            if (sample is not null)
            {
                image = await preparer.PrepareAsync(sample, token);
            }
            else
            {
                await using var icon = Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.png"));
                using var memory = new MemoryStream();
                await icon.CopyToAsync(memory, token);
                image = new PreparedImage(memory.ToArray(), "image/png");
            }
            using var http = Core.Platform.HttpClients.Create(vision.Timeout);
            var answer = await VisionClientFactory.CreateInteractive(http, vision)
                .DescribeAsync(image, PromptBuilder.Build(vision.Language, vision.DescriptionPrompt), token);
            return (answer, sample is null ? L.T("l'icône de PhotoDeepView") : Path.GetFileName(sample), EmbeddedEngine.Shared.LastRun!);
        }, token);
    }

    /// <summary>Essaie le modèle de recherche : une phrase, un vecteur.</summary>
    public static async Task<int> TryEmbeddedSearchModelAsync(EmbeddedModel model, CancellationToken token)
    {
        EmbeddedEngine.Shared.AllowRetry();
        var client = new EmbeddedEmbeddingClient(EmbeddedEngine.Shared, model.Id);
        return (await client.EmbedAsync(["Une femme aux cheveux roux, de dos."], token))[0].Length;
    }
}
