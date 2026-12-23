using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.11.1 : la date de première indexation est gardée, pour l'afficher dans la liste triée par date d'indexation.</summary>
public class Version2111Tests
{
    private static PhotoRecord Photo(string path, string description = "") => new()
    {
        Path = path,
        Sha256 = new string('a', 64),
        ModifiedUtc = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
        Description = description,
    };

    [Fact]
    public void The_indexing_date_is_set_once_and_survives_updates()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var id = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "a.jpg")));
        var first = db.GetById(id)!.IndexedUtc;
        Assert.NotNull(first);
        Assert.InRange(first.Value, before, DateTimeOffset.UtcNow.AddSeconds(1));

        Thread.Sleep(20);
        db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "a.jpg"), "réindexée"));
        var again = db.GetById(id)!;
        Assert.Equal("réindexée", again.Description);
        Assert.Equal(first, again.IndexedUtc);
        Assert.Equal(first, db.GetByIds([id]).Single().IndexedUtc);
    }

    [Fact]
    public void A_version_32_database_gets_the_indexing_date_from_the_last_write()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        long id;
        using (var db = new PhotoDatabase(path))
        {
            id = db.UpsertPhoto(Photo(Path.Combine(tmp.Path, "a.jpg")));
        }
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE photos DROP COLUMN indexed_utc;
                UPDATE photos SET updated_utc = '2023-05-04T10:00:00.0000000+00:00';
                PRAGMA user_version = 32;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var db = new PhotoDatabase(path))
        {
            Assert.Equal(new DateTimeOffset(2023, 5, 4, 10, 0, 0, TimeSpan.Zero), db.GetById(id)!.IndexedUtc);
        }
    }
}
