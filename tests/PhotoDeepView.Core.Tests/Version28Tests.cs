using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Comparison;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.8 : comparer les descriptions quand on change de modèle.</summary>
public class Version28Tests
{
    private sealed class ScriptedVision(Func<string> answer) : IVisionClient
    {
        public int Calls { get; private set; }

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
            ChatAsync(image, turns, null, cancellationToken);

        public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(answer());
        }
    }

    private sealed class StubPreparer : IImagePreparer
    {
        public bool CanPrepare(string path) => true;
        public Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default) =>
            Task.FromResult(new PreparedImage([1, 2, 3], "image/jpeg"));
    }

    private static long Add(PhotoDatabase db, string path, string? description, string? model = "ancien-modele")
    {
        var id = db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = new string('d', 63) + (path.Length % 10), SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = description, Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });
        if (description is not null) db.SetAiDescription(id, description, "fr", model ?? string.Empty, "prompt", null);
        return id;
    }

    // ---------- Comparaison mot à mot ----------

    [Fact]
    public void Word_diff_shows_removed_and_added_words()
    {
        var diff = WordDiff.Compute("Une femme en robe rouge marche sur la plage.", "Une femme en robe bleue marche sur la plage au coucher du soleil.");
        Assert.Equal("Une femme en robe rouge marche sur la plage.", string.Concat(diff.OldSide.Select(p => p.Text)));
        Assert.Equal("Une femme en robe bleue marche sur la plage au coucher du soleil.", string.Concat(diff.NewSide.Select(p => p.Text)));
        Assert.Contains(diff.Parts, p => p.Kind == DiffKind.Removed && p.Text.Contains("rouge", StringComparison.Ordinal));
        Assert.Contains(diff.Parts, p => p.Kind == DiffKind.Added && p.Text.Contains("bleue", StringComparison.Ordinal));
        Assert.Contains(diff.Parts, p => p.Kind == DiffKind.Added && p.Text.Contains("coucher", StringComparison.Ordinal));
        Assert.InRange(diff.Similarity, 0.6, 0.9);

        Assert.Equal(1, WordDiff.Compute("Même texte.", "Même texte.").Similarity);
        Assert.Equal(1, WordDiff.Compute(null, "").Similarity);
        Assert.Equal(0, WordDiff.Compute("chat", "chien").Similarity);
        var fromNothing = WordDiff.Compute(null, "Nouveau texte");
        Assert.All(fromNothing.Parts, p => Assert.Equal(DiffKind.Added, p.Kind));
        // Textes énormes : montrés en entier, sans calcul coûteux.
        var big = string.Join(' ', Enumerable.Repeat("mot", WordDiff.MaxTokens + 10));
        Assert.Equal(2, WordDiff.Compute(big, big + " fin").Parts.Count);
    }

    // ---------- Propositions ----------

    [Fact]
    public async Task Proposals_never_change_the_record_until_accepted()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var file = Path.Combine(tmp.Path, "a.jpg");
        File.WriteAllBytes(file, [1]);
        var id = Add(db, file, "Une plage.");
        var vision = new ScriptedVision(() => "Une plage de sable fin au coucher du soleil.");
        var settings = new VisionSettings { Model = "nouveau-modele", Language = "fr" };
        var proposer = new DescriptionProposer(db, vision, new StubPreparer(), settings);

        Assert.Equal(ProposalOutcome.Proposed, await proposer.ProposeAsync(id, TestContext.Current.CancellationToken));
        Assert.Equal("Une plage.", db.GetById(id)!.Description); // rien n'est remplacé
        var p = db.GetProposals().Single();
        Assert.Equal(("Une plage.", "ancien-modele", "nouveau-modele", false, false),
            (p.OldDescription, p.OldModel, p.Model, p.UserEdited, p.Outdated));
        Assert.Equal(1, db.CountProposals());

        // Le filtre « proposition:oui » et « modèle: » trouvent la photo.
        using (L.Use("fr"))
        {
            Assert.Equal([id], db.RunFilter(FilterQuery.Parse("? proposition:oui et modèle:ancien"), 10, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).Ids);
            Assert.Empty(db.RunFilter(FilterQuery.Parse("? proposition:non"), 10, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken).Ids);
        }

        // Garder l'ancienne : la proposition est oubliée.
        Assert.Equal(1, db.RejectProposals([id]));
        Assert.Empty(db.GetProposals());
        Assert.Equal("Une plage.", db.GetById(id)!.Description);

        // Même texte que la description en place : rien à comparer.
        var same = new DescriptionProposer(db, new ScriptedVision(() => "Une plage. "), new StubPreparer(), settings);
        Assert.Equal(ProposalOutcome.Identical, await same.ProposeAsync(id, TestContext.Current.CancellationToken));
        Assert.Empty(db.GetProposals());

        // Fichier absent.
        var missing = Add(db, Path.Combine(tmp.Path, "absent.jpg"), "Absente.");
        Assert.Equal(ProposalOutcome.FileMissing, await proposer.ProposeAsync(missing, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Accepting_protects_hand_edited_and_changed_records_and_can_be_reverted()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var plain = Add(db, "/p/a.jpg", "Ancienne A.");
        var edited = Add(db, "/p/b.jpg", "Ancienne B.");
        var changed = Add(db, "/p/c.jpg", "Ancienne C.");
        db.UpdateByUser(edited, "Corrigée à la main B.", null, null, null, null, ColorMode.Unknown);
        foreach (var id in new[] { plain, edited, changed }) db.SaveProposal(id, "Nouvelle " + id, "fr", "nouveau-modele", "prompt");
        // La description de C change après la proposition (réindexation, chat…) : la proposition est dépassée.
        db.SetAiDescription(changed, "Changée entre-temps.", "fr", "autre", "prompt", null);

        var rows = db.GetProposals().ToDictionary(p => p.PhotoId);
        Assert.True(rows[edited].UserEdited);
        Assert.True(rows[changed].Outdated);
        Assert.False(rows[plain].Outdated);

        // Par lot : la fiche corrigée et la proposition dépassée restent telles quelles.
        var result = db.AcceptProposals([plain, edited, changed], allowUserEdited: false);
        Assert.Equal((1, 1, 1), (result.Accepted, result.SkippedUserEdited, result.Outdated));
        Assert.Equal("Nouvelle " + plain, db.GetById(plain)!.Description);
        Assert.Equal("nouveau-modele", db.GetById(plain)!.DescriptionModel);
        Assert.Equal("Corrigée à la main B.", db.GetById(edited)!.Description);
        Assert.Equal("Changée entre-temps.", db.GetById(changed)!.Description);
        Assert.Equal("Ancienne A.", db.GetDescriptionHistory(plain).Single().Description);

        // Une par une, avec l'accord explicite : la fiche corrigée est remplacée mais reste marquée corrigée.
        Assert.Equal(1, db.AcceptProposals([edited], allowUserEdited: true).Accepted);
        Assert.Equal("Nouvelle " + edited, db.GetById(edited)!.Description);
        Assert.True(db.GetById(edited)!.UserEdited);

        // Revenir en arrière : le dernier lot (B) est remis, puis le précédent (A).
        Assert.Equal(1, db.GetLastAcceptedBatch()!.Value.Count);
        Assert.Equal(1, db.RevertBatch(db.GetLastAcceptedBatch()!.Value.Batch));
        Assert.Equal("Corrigée à la main B.", db.GetById(edited)!.Description);
        Assert.Equal(1, db.RevertBatch(db.GetLastAcceptedBatch()!.Value.Batch));
        Assert.Equal("Ancienne A.", db.GetById(plain)!.Description);
        Assert.Equal("ancien-modele", db.GetById(plain)!.DescriptionModel);
        Assert.Null(db.GetLastAcceptedBatch());
    }

    [Fact]
    public void Revert_leaves_records_changed_since_and_history_is_capped()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = Add(db, "/p/a.jpg", "Version 0");
        for (var i = 1; i <= PhotoDatabase.DescriptionHistoryPerPhoto + 3; i++)
        {
            db.SaveProposal(id, "Version " + i, "fr", "m" + i, "prompt");
            Assert.Equal(1, db.AcceptProposals([id], false).Accepted);
            Thread.Sleep(2); // lots distincts
        }
        Assert.Equal(PhotoDatabase.DescriptionHistoryPerPhoto, db.GetDescriptionHistory(id).Count);

        // Fiche modifiée après l'acceptation : « Revenir en arrière » ne l'écrase pas.
        db.UpdateByUser(id, "Ma version", null, null, null, null, ColorMode.Unknown);
        Assert.Equal(0, db.RevertBatch(db.GetLastAcceptedBatch()!.Value.Batch));
        Assert.Equal("Ma version", db.GetById(id)!.Description);
    }

    [Fact]
    public void Described_photos_are_chosen_by_model_and_hand_edits_are_left_out_by_default()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "A", "qwen");
        var b = Add(db, "/p/b.jpg", "B", "llava");
        var c = Add(db, "/p/c.jpg", "C", "llava");
        Add(db, "/p/d.jpg", null);
        db.UpdateByUser(c, "C corrigée", null, null, null, null, ColorMode.Unknown);

        Assert.Equal([("llava", 2), ("qwen", 1)], db.GetDescriptionModels());
        Assert.Equal([b], db.GetDescribedPhotoIds(null, "qwen", includeUserEdited: false));
        Assert.Equal([b, c], db.GetDescribedPhotoIds(null, "qwen", includeUserEdited: true));
        Assert.Equal([a], db.GetDescribedPhotoIds("qwen", null, includeUserEdited: false));

        // Une photo retirée de la base emporte sa proposition et son historique.
        db.SaveProposal(b, "Nouvelle B", "fr", "qwen", "p");
        db.MoveToTrash([b], "test");
        Assert.Empty(db.GetProposals());
    }

    [Fact]
    public void Migration_to_28_adds_the_proposal_and_history_tables()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        using (new PhotoDatabase(path))
        {
        }
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE description_proposals; DROP TABLE description_history; PRAGMA user_version = 27;";
            cmd.ExecuteNonQuery();
        }
        using var db = new PhotoDatabase(path);
        var id = Add(db, "/p/a.jpg", "A");
        Assert.True(db.SaveProposal(id, "B", "fr", "m", "p"));
        Assert.Single(db.GetProposals());
        Assert.Empty(db.GetDescriptionHistory(id));
    }
}
