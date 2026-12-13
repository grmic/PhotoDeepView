using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

public class IndexingPipelineTests
{
    private sealed class CountingVision : IVisionClient
    {
        public int Calls { get; private set; }
        public string? LastPrompt { get; private set; }

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            Calls++;
            LastPrompt = turns[^1].Content;
            return Task.FromResult("Un pixel solitaire.");
        }
    }

    /// <summary>Ne prépare que les PNG, pour tester le cas d'un format non convertible.</summary>
    private sealed class PngOnlyPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
        public async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            new(await File.ReadAllBytesAsync(path, ct), "image/png");
    }

    private static IndexingPipeline CreatePipeline(PhotoDatabase db, IVisionClient vision, LightroomIndex? index = null,
        IColorAnalyzer? colors = null, VisionSettings? settings = null) =>
        new(db, new PhotoScanner(), new PhotoMetadataReader(), new PngOnlyPreparer(), vision, settings ?? new VisionSettings(), index, colors);

    [Fact]
    public async Task Redescribe_uses_the_current_prompt_and_protects_hand_edited_records()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        var b = tmp.File("photos/b.png", TempFolder.TinyPng.Concat(new byte[] { 0 }).ToArray());
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var ct = TestContext.Current.CancellationToken;
        await CreatePipeline(db, vision).RunAsync(Path.Combine(tmp.Path, "photos"), new SynchronousProgress(_ => { }), ct);
        var idA = db.GetByPath(a)!.Id;
        var idB = db.GetByPath(b)!.Id;
        db.UpdateByUser(idB, "Ma description corrigée.", null, "X100V", null, null, ColorMode.Unknown);
        var callsBefore = vision.Calls;

        var settings = new VisionSettings { Model = "qwen3-vl", DescriptionPrompt = "Décris en un haïku." };
        var redescriber = new PhotoRedescriber(db, vision, new PngOnlyPreparer(), settings);

        Assert.Equal(RedescribeOutcome.Described, await redescriber.RedescribeAsync(idA, overwriteUserEdited: false, ct));
        Assert.Equal(RedescribeOutcome.SkippedUserEdited, await redescriber.RedescribeAsync(idB, overwriteUserEdited: false, ct));
        Assert.Equal(callsBefore + 1, vision.Calls);

        var expected = PromptBuilder.Build("fr", "Décris en un haïku.");
        var redone = db.GetByPath(a)!;
        Assert.Equal(expected, vision.LastPrompt);
        Assert.Equal(expected, redone.DescriptionPrompt);
        Assert.Equal("qwen3-vl", redone.DescriptionModel);
        Assert.Equal("Ma description corrigée.", db.GetByPath(b)!.Description); // protégée

        // Confirmation explicite : la description est remplacée, les autres corrections restent.
        Assert.Equal(RedescribeOutcome.Described, await redescriber.RedescribeAsync(idB, overwriteUserEdited: true, ct));
        var overwritten = db.GetByPath(b)!;
        Assert.Equal("Un pixel solitaire.", overwritten.Description);
        Assert.Equal("X100V", overwritten.CameraModel);
        Assert.True(overwritten.UserEdited);

        File.Delete(a);
        Assert.Equal(RedescribeOutcome.FileMissing, await redescriber.RedescribeAsync(idA, false, ct));
        Assert.Equal(RedescribeOutcome.NotFound, await redescriber.RedescribeAsync(999, false, ct));
    }

    /// <summary>Simule l'utilisateur qui enregistre la fiche pendant que le modèle rédige.</summary>
    private sealed class EditingVision(Action duringCall) : IVisionClient
    {
        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken ct = default)
        {
            duringCall();
            return Task.FromResult("Description de l'IA.");
        }
    }

    [Fact]
    public async Task Edits_saved_while_the_model_answers_are_never_overwritten()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;

        // Indexation : la fiche est consultable et modifiable pendant que le modèle répond.
        var vision = new EditingVision(() =>
            db.UpdateByUser(db.GetByPath(a)!.Id, "Ma description.", null, "X100V", null, null, ColorMode.Unknown));
        await CreatePipeline(db, vision).RunAsync(Path.Combine(tmp.Path, "photos"), new SynchronousProgress(_ => { }), ct);
        var photo = db.GetByPath(a)!;
        Assert.Equal("Ma description.", photo.Description);
        Assert.Equal("X100V", photo.CameraModel);
        Assert.True(photo.UserEdited);

        // Redécrire en confirmant l'écrasement : une nouvelle modification faite pendant la réponse l'emporte quand même.
        var again = new EditingVision(() =>
            db.UpdateByUser(photo.Id, "Corrigée encore.", null, "X100VI", null, null, ColorMode.Unknown));
        var outcome = await new PhotoRedescriber(db, again, new PngOnlyPreparer(), new VisionSettings())
            .RedescribeAsync(photo.Id, overwriteUserEdited: true, ct);
        Assert.Equal(RedescribeOutcome.SkippedUserEdited, outcome);
        Assert.Equal("Corrigée encore.", db.GetByPath(a)!.Description);
        Assert.Equal("X100VI", db.GetByPath(a)!.CameraModel);

        // Sans modification concurrente, seuls les champs de description changent.
        var quiet = new PhotoRedescriber(db, new EditingVision(() => { }), new PngOnlyPreparer(), new VisionSettings { Model = "m" });
        Assert.Equal(RedescribeOutcome.Described, await quiet.RedescribeAsync(photo.Id, overwriteUserEdited: true, ct));
        var final = db.GetByPath(a)!;
        Assert.Equal("Description de l'IA.", final.Description);
        Assert.Equal("m", final.DescriptionModel);
        Assert.Equal("X100VI", final.CameraModel);
        Assert.True(final.UserEdited);
    }

    [Fact]
    public async Task Custom_description_prompt_is_sent_and_stored_in_the_record()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var settings = new VisionSettings { DescriptionPrompt = "Décris la photo comme un poète." };

        await CreatePipeline(db, vision, settings: settings)
            .RunAsync(Path.Combine(tmp.Path, "photos"), new SynchronousProgress(_ => { }), TestContext.Current.CancellationToken);

        var expected = PromptBuilder.Build("fr", "Décris la photo comme un poète.");
        Assert.Equal(expected, vision.LastPrompt);
        Assert.StartsWith("Décris la photo comme un poète.", expected);
        Assert.Equal(expected, db.GetByPath(a)!.DescriptionPrompt);
    }

    private sealed class FixedColor(ColorMode mode) : IColorAnalyzer
    {
        public int Calls { get; private set; }
        public Task<ColorMode> AnalyzeAsync(string path, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(mode);
        }
    }

    [Fact]
    public async Task Color_mode_is_saved_and_filled_in_for_photos_indexed_before()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        var folder = Path.Combine(tmp.Path, "photos");
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;

        await CreatePipeline(db, new CountingVision()).RunAsync(folder, null, ct); // sans analyse couleur
        Assert.Equal(ColorMode.Unknown, db.GetByPath(a)!.ColorMode);

        var colors = new FixedColor(ColorMode.BlackAndWhite);
        await CreatePipeline(db, new CountingVision(), colors: colors).RunAsync(folder, null, ct);
        await CreatePipeline(db, new CountingVision(), colors: colors).RunAsync(folder, null, ct);

        Assert.Equal(ColorMode.BlackAndWhite, db.GetByPath(a)!.ColorMode);
        Assert.Equal(1, colors.Calls); // déjà analysée au 3e passage
    }

    [Fact]
    public async Task Pause_holds_indexing_and_stop_keeps_finished_photos()
    {
        using var tmp = new TempFolder();
        tmp.File("photos/a.png", TempFolder.TinyPng);
        tmp.File("photos/b.png", [.. TempFolder.TinyPng, 1]);
        var folder = Path.Combine(tmp.Path, "photos");
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var pipeline = CreatePipeline(db, vision);
        var pause = new PauseController();
        var processed = 0;
        var firstDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource();
        var progress = new SynchronousProgress(_ =>
        {
            // Après la première photo : pause.
            if (Interlocked.Increment(ref processed) == 1)
            {
                pause.Pause();
                firstDone.SetResult();
            }
        });

        var run = Task.Run(() => pipeline.RunAsync(folder, progress, cts.Token, pause), TestContext.Current.CancellationToken);
        // On attend la première photo (sans délai fixe : la machine de test peut être lente), puis un court moment.
        await firstDone.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(run.IsCompleted); // en pause
        Assert.Equal(1, processed);

        cts.Cancel(); // arrêt pendant la pause
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Single(db.Search("pixel")); // la photo terminée est bien enregistrée

        pause.Resume();
        await pipeline.RunAsync(folder, null, TestContext.Current.CancellationToken, pause);
        Assert.Equal(2, db.Search("pixel").Count); // la reprise traite le reste
        Assert.Equal(2, vision.Calls);
    }

    [Fact]
    public async Task Excluded_files_are_not_indexed_again_until_removed_from_the_list()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        var folder = Path.Combine(tmp.Path, "photos");
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var pipeline = CreatePipeline(db, new CountingVision());
        var ct = TestContext.Current.CancellationToken;

        await pipeline.RunAsync(folder, null, ct);
        db.DeletePhotos([db.GetByPath(a)!.Id]);
        db.AddExclusions([a.ToUpperInvariant()]); // la casse ne compte pas (macOS, Windows)
        await pipeline.RunAsync(folder, null, ct);
        Assert.Null(db.GetByPath(a));
        Assert.Single(db.GetExclusions());

        db.RemoveExclusions(db.GetExclusions());
        await pipeline.RunAsync(folder, null, ct);
        Assert.NotNull(db.GetByPath(a));
        Assert.Empty(db.GetExclusions());
    }

    [Fact]
    public async Task Reindexing_a_modified_file_keeps_user_edits()
    {
        using var tmp = new TempFolder();
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var pipeline = CreatePipeline(db, vision);
        var ct = TestContext.Current.CancellationToken;

        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);
        var id = db.GetByPath(a)!.Id;
        db.UpdateByUser(id, "Ma description à moi", null, "Leica M6", 48.85, 2.35, ColorMode.BlackAndWhite);

        File.WriteAllBytes(a, [.. TempFolder.TinyPng, 0, 0]); // le fichier change
        File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddMinutes(5));
        await pipeline.RunAsync(Path.Combine(tmp.Path, "photos"), null, ct);

        var stored = db.GetByPath(a)!;
        Assert.Equal(1, vision.Calls);
        Assert.True(stored.UserEdited);
        Assert.Equal("Ma description à moi", stored.Description);
        Assert.Equal("Leica M6", stored.CameraModel);
        Assert.Equal(ColorMode.BlackAndWhite, stored.ColorMode);
        Assert.Equal(TempFolder.TinyPng.Length + 2, stored.SizeBytes);
    }

    [Fact]
    public async Task Pipeline_describes_links_and_skips_already_described_photos()
    {
        using var tmp = new TempFolder();
        var photos = Path.Combine(tmp.Path, "photos");
        var a = tmp.File("photos/a.png", TempFolder.TinyPng);
        var aCopy = tmp.File("photos/copie/a-copie.png", TempFolder.TinyPng);
        var raw = tmp.File("photos/b.dng", [.. TempFolder.TinyPng, 0]); // pas encore convertible : métadonnées seulement

        var index = new LightroomIndex(new PathNormalizer());
        index.Add([new LightroomReference("/c/Main.lrcat", a, 1)]);

        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var vision = new CountingVision();
        var pipeline = CreatePipeline(db, vision, index);

        var errors = new List<string>();
        var ids = new List<long?>();
        var progress = new SynchronousProgress(p => { ids.Add(p.PhotoId); if (p.Error is not null) errors.Add(p.Error); });
        var ct = TestContext.Current.CancellationToken;

        await pipeline.RunAsync(photos, progress, ct);
        await pipeline.RunAsync(photos, progress, ct);

        Assert.Empty(errors);
        Assert.All(ids, id => Assert.NotNull(id)); // chaque photo est consultable dès qu'elle est traitée
        Assert.Equal(1, vision.Calls); // la copie identique réutilise la description, le 2e passage ne refait rien
        var stored = db.GetByPath(a)!;
        Assert.Equal(PhotoStatus.Described, stored.Status);
        Assert.Equal("Un pixel solitaire.", stored.Description);
        Assert.Equal("fr", stored.DescriptionLanguage);
        Assert.Equal(PromptBuilder.Build("fr"), stored.DescriptionPrompt); // consigne gardée dans la fiche
        Assert.NotNull(stored.DescribedUtc);
        var copy = db.GetByPath(aCopy)!;
        Assert.Equal(stored.DescriptionPrompt, copy.DescriptionPrompt); // la copie hérite de la traçabilité
        Assert.Equal(stored.DescribedUtc, copy.DescribedUtc);
        Assert.NotEmpty(db.GetMetadata(stored.Id));
        Assert.Equal("/c/Main.lrcat", Assert.Single(db.GetLightroomRefs(stored.Id)).CatalogPath);
        Assert.Equal(PhotoStatus.MetadataExtracted, db.GetByPath(raw)!.Status);
    }

    private sealed class SynchronousProgress(Action<IndexingProgress> onReport) : IProgress<IndexingProgress>
    {
        public void Report(IndexingProgress value) => onReport(value);
    }
}
