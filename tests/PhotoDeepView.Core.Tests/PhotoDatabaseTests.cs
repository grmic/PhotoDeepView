using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

public class PhotoDatabaseTests
{
    private static PhotoRecord Sample(string path, string? description = null) => new()
    {
        Path = path,
        Sha256 = "abc",
        SizeBytes = 42,
        ModifiedUtc = new DateTimeOffset(2024, 7, 14, 10, 0, 0, TimeSpan.Zero),
        Description = description,
        Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
    };

    [Fact]
    public void Upsert_inserts_then_updates_the_same_path()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));

        var id1 = db.UpsertPhoto(Sample("/p/a.jpg"));
        var id2 = db.UpsertPhoto(Sample("/p/a.jpg", "Un chat"));

        Assert.Equal(id1, id2);
        var stored = db.GetByPath("/p/a.jpg")!;
        Assert.Equal("Un chat", stored.Description);
        Assert.Equal(PhotoStatus.Described, stored.Status);
        Assert.Equal(new DateTimeOffset(2024, 7, 14, 10, 0, 0, TimeSpan.Zero), stored.ModifiedUtc);
    }

    [Fact]
    public void Search_ignores_accents_and_matches_prefixes()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Sample("/p/a.jpg", "Une église romane au coucher du soleil."));
        db.UpsertPhoto(Sample("/p/b.jpg", "Un chien sur la plage."));

        var hits = db.Search("eglise couch");

        Assert.Equal("/p/a.jpg", Assert.Single(hits).Path);
    }

    [Fact]
    public void Search_survives_fts_special_characters()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Sample("/p/a.jpg", "test"));

        Assert.Empty(db.Search("\"AND OR * ("));
    }

    [Fact]
    public void Metadata_and_lightroom_refs_are_replaced()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Sample("/p/a.jpg"));

        db.ReplaceMetadata(id, [new("Exif IFD0", "Model", "X100V"), new("XMP", "Rating", null)]);
        db.ReplaceMetadata(id, [new("Exif IFD0", "Model", "X-T5")]);
        db.ReplaceLightroomRefs(id, [new("/c/A.lrcat", "/p/a.jpg", 7), new("/c/B.lrcat", "/p/a.jpg", 9)]);

        Assert.Equal("X-T5", Assert.Single(db.GetMetadata(id)).Value);
        Assert.Equal(2, db.GetLightroomRefs(id).Count);
    }

    [Fact]
    public void Reopening_an_existing_database_keeps_data()
    {
        using var tmp = new TempFolder();
        var file = Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(file))
        {
            db.UpsertPhoto(Sample("/p/a.jpg", "Montagne"));
        }

        using var reopened = new PhotoDatabase(file);
        Assert.Single(reopened.Search("montagne"));
    }
}
