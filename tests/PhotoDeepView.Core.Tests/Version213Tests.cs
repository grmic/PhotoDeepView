using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.13 : analyse par l'IA à la demande (modèle au choix, photos à traiter) et retour à la version précédente.</summary>
public class Version213Tests
{
    private sealed class Vision(Func<string> answer) : IVisionClient
    {
        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer());

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken = default) =>
            Task.FromResult(answer());
    }

    private sealed class Preparer : IImagePreparer
    {
        public bool CanPrepare(string path) => true;
        public Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) => Task.FromResult(new PreparedImage([1], "image/jpeg"));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static long Add(PhotoDatabase db, TempFolder tmp, string name)
    {
        var path = Path.Combine(tmp.Path, name);
        File.WriteAllBytes(path, [1]);
        return db.UpsertPhoto(new PhotoRecord { Path = path, Sha256 = name, SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
    }

    private static IReadOnlyList<ElementGroup> Body(params string[] items) => [new ElementGroup("Corps", items)];

    private static PhotoRedescriber Describer(PhotoDatabase db, string model, string answer, string batch) =>
        new(db, new Vision(() => answer), new Preparer(), new VisionSettings { Model = model }) { HistoryBatch = batch };

    private static ContentAnalyzer Analyzer(PhotoDatabase db, string model, string item, string batch) =>
        new(db, new Vision(() => $$"""{"corps":["{{item}}"]}"""), new Preparer(), new VisionSettings { Model = model }) { HistoryBatch = batch };

    [Fact]
    public async Task An_existing_inventory_is_updated_by_another_model_and_the_old_one_can_come_back()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, tmp, "a.jpg");
        Assert.Equal(AnalysisOutcome.Analyzed, await Analyzer(db, "petit", "mains", "2026-01-01").AnalyzeAsync(id, false, Ct));
        Assert.Equal(AnalysisOutcome.Analyzed, await Analyzer(db, "grand", "visage", "2026-01-02").AnalyzeAsync(id, false, Ct));
        Assert.Equal(("grand", "visage"), (db.GetElements(id).Model, db.GetElements(id).Groups.Single().Items.Single()));

        Assert.Equal(new RestoreResult(0, 1, 0), db.RestorePreviousVersions([id]));
        Assert.Equal(("petit", "mains"), (db.GetElements(id).Model, db.GetElements(id).Groups.Single().Items.Single()));
        // Rien n'est perdu : la même commande remet la plus récente.
        db.RestorePreviousVersions([id]);
        Assert.Equal("grand", db.GetElements(id).Model);
    }

    [Fact]
    public async Task A_first_description_works_and_a_replaced_one_is_kept()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, tmp, "a.jpg");
        Assert.Equal(RedescribeOutcome.Described, await Describer(db, "petit", "Une plage.", "2026-01-01").RedescribeAsync(id, false, Ct));
        Assert.Empty(db.GetDescriptionHistory(id)); // rien avant : rien à garder
        Assert.Equal(new RestoreResult(0, 0, 1), db.RestorePreviousVersions([id]));

        await Describer(db, "grand", "Une plage au soleil couchant.", "2026-01-02").RedescribeAsync(id, false, Ct);
        Assert.Equal("Une plage.", db.GetDescriptionHistory(id).Single().Description);
        // « Revenir en arrière » de la fenêtre de comparaison sait aussi annuler ce lot.
        Assert.Equal(1, db.RevertBatch("2026-01-02"));
        Assert.Equal(("Une plage.", "petit"), (db.GetById(id)!.Description, db.GetById(id)!.DescriptionModel));
    }

    [Fact]
    public async Task What_was_redone_together_comes_back_together_and_only_that()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, tmp, "a.jpg");
        foreach (var (model, batch) in new[] { ("un", "2026-01-01"), ("deux", "2026-01-02") })
        {
            await Describer(db, model, "Texte " + model, batch).RedescribeAsync(id, false, Ct);
            await Analyzer(db, model, model, batch).AnalyzeAsync(id, false, Ct);
        }
        Assert.Equal(new RestoreResult(1, 1, 0), db.RestorePreviousVersions([id]));
        Assert.Equal(("un", "un"), (db.GetById(id)!.DescriptionModel, db.GetElements(id).Model));
        Assert.Equal(new RestoreResult(1, 1, 0), db.RestorePreviousVersions([id]));

        // Inventaire refait seul ensuite : la description ne bouge pas.
        await Analyzer(db, "trois", "pieds", "9999-01-03").AnalyzeAsync(id, false, Ct);
        Assert.Equal(new RestoreResult(0, 1, 0), db.RestorePreviousVersions([id]));
        Assert.Equal(("deux", "deux"), (db.GetById(id)!.DescriptionModel, db.GetElements(id).Model));
    }

    [Fact]
    public void Hand_corrections_are_kept_in_the_history_with_their_mark_and_a_refused_write_adds_nothing()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, tmp, "a.jpg");
        db.SetElementsByUser(id, Body("mains"));
        var stamp = db.GetElements(id).Stamp;
        Assert.False(db.SetAiElements(id, Body("pieds"), "m", stamp, historyBatch: "b1"));
        Assert.Equal(new RestoreResult(0, 0, 1), db.RestorePreviousVersions([id])); // aucun historique écrit
        Assert.True(db.SetAiElements(id, Body("pieds"), "m", stamp, overwriteUserEdited: true, historyBatch: "b1"));
        Assert.False(db.GetElements(id).UserEdited);
        db.RestorePreviousVersions([id]);
        Assert.True(db.GetElements(id).UserEdited);
        Assert.Equal("mains", db.GetElements(id).Groups.Single().Items.Single());

        db.SetAiDescription(id, "Un.", "fr", "m", "p", null);
        Assert.False(db.SetAiDescription(id, "Deux.", "fr", "m", "p", "autre horodatage", historyBatch: "b2"));
        Assert.Empty(db.GetDescriptionHistory(id));
        for (var i = 0; i < 8; i++) db.SetAiDescription(id, $"Version {i}.", "fr", "m", "p", null, historyBatch: "c" + i);
        Assert.Equal(PhotoDatabase.DescriptionHistoryPerPhoto, db.GetDescriptionHistory(id).Count);
    }

    [Fact]
    public void The_plan_counts_models_and_leaves_what_is_up_to_date_or_corrected()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        long current = Add(db, tmp, "a.jpg"), other = Add(db, tmp, "b.jpg"), never = Add(db, tmp, "c.jpg"), edited = Add(db, tmp, "d.jpg"),
            failed = Add(db, tmp, "e.jpg");
        db.SetAiElements(current, Body("x"), "grand", null);
        db.SetAiElements(other, Body("x"), "petit", null);
        db.SetElementsByUser(edited, Body("x"));
        db.SetElementsError(failed, "illisible", "grand"); // un échec n'est pas un inventaire
        var states = db.GetAnalysisStates([failed, edited, never, other, current, 999]);
        Assert.Equal([failed, edited, never, other, current], states.Select(s => s.PhotoId));

        var grand = new HashSet<string> { "grand" };
        IReadOnlyList<long> Select(bool missing, bool withEdited) => AnalysisPlan.Select(states, AnalysisPart.Elements, grand, missing, withEdited);
        Assert.Equal([failed, never, other], Select(true, false));
        Assert.Equal([failed, never, other, current], Select(false, false));
        Assert.Equal([failed, edited, never, other], Select(true, true));
        Assert.Equal(5, Select(false, true).Count);
        using (L.Use("fr"))
        {
            Assert.Equal("1 sans modèle connu, 1 avec grand, 1 avec petit, 2 jamais", AnalysisPlan.Describe(states, AnalysisPart.Elements));
            Assert.Equal("5 jamais", AnalysisPlan.Describe(states, AnalysisPart.Description));
        }
    }

    [Fact]
    public void The_chosen_model_is_the_only_one_used_unless_all_servers_are_asked()
    {
        var main = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://mac:1234"), Model = "grand" };
        VisionServer Extra(string host, string model) => new() { Endpoint = new Uri($"http://{host}:1234"), Model = model };
        var settings = new AppSettings { Vision = main, ExtraVisionServers = [Extra("pc", "petit"), Extra("nas", "grand")] };

        var choices = AnalysisModelChoice.Build(settings, ["qwen3-vl-4b"], ["grand", "llava", "bge-m3"]);
        Assert.Equal(["mac:1234", "nas:1234"], choices[0].Servers.Select(s => s.ServerName)); // même modèle : ensemble
        Assert.Equal(["grand"], choices[0].Models);
        Assert.Equal(["petit"], choices[1].Models);
        Assert.Equal(3, choices[2].Servers.Count);
        Assert.Equal("llava", choices[3].Servers.Single().Model); // sans le modèle de recherche bge-m3
        Assert.Equal(("qwen3-vl-4b", VisionProvider.Embedded), (choices[4].Servers.Single().Model, choices[4].Servers.Single().Provider));
        Assert.Equal(5, choices.Count);
        Assert.Single(AnalysisModelChoice.Build(new AppSettings { Vision = main }, [], []));
        Assert.Empty(AnalysisModelChoice.Build(new AppSettings { Vision = main with { Model = "" } }, [], []));
    }

    [Fact]
    public void A_schema_33_database_is_upgraded()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        long id;
        using (var db = new PhotoDatabase(path))
        {
            id = Add(db, tmp, "a.jpg");
            db.SetAiElements(id, Body("mains"), "petit", null);
        }
        using (var raw = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "DROP TABLE elements_history; PRAGMA user_version = 33;";
            cmd.ExecuteNonQuery();
        }
        using var upgraded = new PhotoDatabase(path);
        Assert.True(upgraded.SetAiElements(id, Body("pieds"), "grand", upgraded.GetElements(id).Stamp, historyBatch: "b"));
        Assert.Equal(1, upgraded.RestorePreviousVersions([id]).Elements);
        Assert.Equal("petit", upgraded.GetElements(id).Model);
    }
}
