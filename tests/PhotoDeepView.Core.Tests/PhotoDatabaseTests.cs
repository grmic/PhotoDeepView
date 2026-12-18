using Microsoft.Data.Sqlite;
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
    public void Matches_tells_whether_a_photo_is_in_the_search_results()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var church = db.UpsertPhoto(Sample("/p/a.jpg", "Une église romane."));

        Assert.True(db.Matches(church, ""));
        Assert.True(db.Matches(church, "eglise"));
        Assert.False(db.Matches(church, "plage"));
    }

    [Fact]
    public void DeletePhotos_removes_entries_and_everything_attached_but_not_the_files()
    {
        using var tmp = new TempFolder();
        var file = tmp.File("a.jpg");
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = db.UpsertPhoto(Sample(file, "Une église."));
        var b = db.UpsertPhoto(Sample("/p/b.jpg", "Une plage."));
        db.ReplaceMetadata(a, [new("Exif IFD0", "Model", "X100V")]);
        db.ReplaceLightroomRefs(a, [new("/c/A.lrcat", file, 1)]);
        db.AddAnnotation(a, "Critique", "?", "Belle église.", null);

        Assert.Equal(1, db.DeletePhotos([a, a, 999]));

        Assert.Null(db.GetById(a));
        Assert.Empty(db.GetMetadata(a));
        Assert.Empty(db.GetLightroomRefs(a));
        Assert.Empty(db.GetAnnotations(a));
        Assert.Empty(db.Search("eglise"));
        Assert.NotNull(db.GetById(b));
        Assert.True(File.Exists(file));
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
        db.ReplaceLightroomRefs(id, [new("/c/A.lrcat", "/p/a.jpg", 7), new("/c/B.lrcat", "/p/a.raf", 9) { Match = LightroomMatch.NameAndDate }]);

        Assert.Equal("X-T5", Assert.Single(db.GetMetadata(id)).Value);
        var refs = db.GetLightroomRefs(id);
        Assert.Equal(2, refs.Count);
        Assert.Equal(LightroomMatch.NameAndDate, refs.Single(r => r.CatalogPath == "/c/B.lrcat").Match);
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

    [Fact]
    public void Annotations_are_saved_edited_searched_and_deleted()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Sample("/p/IMG3456.jpg", "Un portrait."));

        var noteId = db.AddAnnotation(id, "Critique artistique", "Donne une critique", "Cadrage serré, clair-obscur réussi.", "gemma3");
        Assert.Equal("/p/IMG3456.jpg", Assert.Single(db.Search("clair obscur")).Path);

        db.UpdateAnnotation(noteId, "Critique", "Lumière douce.");
        var note = Assert.Single(db.GetAnnotations(id));
        Assert.Equal(("Critique", "Lumière douce.", "Donne une critique"), (note.Title, note.Content, note.Prompt));
        Assert.Empty(db.Search("clair obscur"));
        Assert.Single(db.Search("lumiere"));

        db.DeleteAnnotation(noteId);
        Assert.Empty(db.GetAnnotations(id));
    }

    [Fact]
    public void UpdateByUser_saves_fields_and_flags_the_photo()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(Sample("/p/a.jpg"));
        var taken = new DateTimeOffset(2023, 5, 1, 9, 30, 0, TimeSpan.FromHours(2));

        db.UpdateByUser(id, "Le Mont-Saint-Michel à marée haute", taken, "X100V", 48.636, -1.511, ColorMode.Toned);

        var p = db.GetById(id)!;
        Assert.True(p.UserEdited);
        Assert.Equal(PhotoStatus.Described, p.Status);
        Assert.Equal(taken, p.TakenAt);
        Assert.Equal(-1.511, p.Longitude);
        Assert.Equal(ColorMode.Toned, p.ColorMode);
        Assert.Single(db.Search("marée"));
    }

    [Fact]
    public void FindByFileName_matches_name_case_insensitively_on_both_separators()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(Sample("/Users/zem/Pictures/2024/IMG3456.JPG"));
        db.UpsertPhoto(Sample(@"D:\Photos\img3456.jpg"));
        db.UpsertPhoto(Sample("/Users/zem/Pictures/XIMG3456.JPG"));
        db.UpsertPhoto(Sample("/Users/zem/Pictures/IMG_3456.jpg"));

        var hits = db.FindByFileName("IMG3456.Jpg");

        Assert.Equal(2, hits.Count);
        Assert.Single(db.FindByFileName("IMG_3456.jpg"));
    }

    [Fact]
    public void Foreign_sqlite_files_are_refused_and_left_untouched()
    {
        using var tmp = new TempFolder();
        var foreign = Path.Combine(tmp.Path, "Catalogue.lrcat");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={foreign};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE AgLibraryFile (id_local INTEGER PRIMARY KEY);";
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(foreign);
        var notSqlite = tmp.File("notes.db", "pas une base"u8.ToArray());

        Assert.False(PhotoDatabase.IsPhotoDeepViewDatabase(foreign));
        Assert.False(PhotoDatabase.IsPhotoDeepViewDatabase(notSqlite));
        Assert.Throws<InvalidDataException>(() => new PhotoDatabase(foreign));
        Assert.Equal(before, File.ReadAllBytes(foreign));
        Assert.False(File.Exists(foreign + "-wal"));
    }

    [Fact]
    public void New_database_is_signed_and_recognised()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "Famille.db");
        using (new PhotoDatabase(path)) { }

        Assert.True(PhotoDatabase.IsPhotoDeepViewDatabase(path));
    }

    [Fact]
    public void WithDatabase_puts_the_base_first_in_recent_list_without_duplicates()
    {
        var s = new Core.Settings.AppSettings { RecentDatabases = ["/a.db", "/b.db", "/c.db"] };

        var updated = s.WithDatabase("/b.db", maxRecent: 3).WithDatabase("/d.db", maxRecent: 3);

        Assert.Equal("/d.db", updated.DatabasePath);
        Assert.Equal(["/d.db", "/b.db", "/a.db"], updated.RecentDatabases);
    }

    [Fact]
    public void A_database_from_a_newer_version_is_refused_and_left_untouched()
    {
        using var tmp = new TempFolder();
        var path = System.IO.Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(path)) db.UpsertPhoto(Sample("/p/a.jpg", "Une église."));
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"PRAGMA user_version = {PhotoDatabase.SchemaVersion + 1};";
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(path);

        var ex = Assert.Throws<NewerDatabaseException>(() => new PhotoDatabase(path));
        Assert.Equal(PhotoDatabase.SchemaVersion + 1, ex.FileVersion);
        Assert.Contains("version plus récente", ex.Message);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(tmp.Path, "*.bak"));
        File.Delete(path); // le fichier n'est plus verrouillé
    }

    [Fact]
    public void A_v23_database_from_a_2_0_preview_without_web_candidates_is_repaired()
    {
        using var tmp = new TempFolder();
        var path = System.IO.Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(path)) db.UpsertPhoto(Sample("/p/a.jpg", "Une église."));
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "DROP TABLE web_candidates; PRAGMA user_version = 23;";
            cmd.ExecuteNonQuery();
        }

        using (var db = new PhotoDatabase(path))
        {
            Assert.Empty(db.GetWebCandidates(1)); // « no such table: web_candidates » avant la réparation
            Assert.Equal("pdv.db.v23.bak", System.IO.Path.GetFileName(db.BackupPath));
        }
        // Une base déjà complète passe aussi sans erreur (CREATE TABLE IF NOT EXISTS).
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 23;";
            cmd.ExecuteNonQuery();
        }
        using (var db = new PhotoDatabase(path)) Assert.Empty(db.GetWebCandidates(1));
    }

    [Fact]
    public void Upgrading_a_v5_database_to_the_current_version_backs_it_up_and_keeps_its_data()
    {
        using var tmp = new TempFolder();
        var path = System.IO.Path.Combine(tmp.Path, "pdv.db");
        long id;
        using (var db = new PhotoDatabase(path))
        {
            id = db.UpsertPhoto(Sample("/p/a.jpg", "Une église romane."));
            db.AddAnnotation(id, "Critique artistique", "Donne-moi une critique", "Belle lumière.", "gemma3:27b");
            db.AddExclusions(["/p/exclue.jpg"]);
            Assert.Null(db.BackupPath); // base neuve : rien à sauvegarder
        }

        DowngradeToV5(path);

        using (var db = new PhotoDatabase(path))
        {
            // Nom seul : sur macOS, SQLite renvoie le chemin réel (/private/var/… au lieu de /var/…).
            Assert.Equal("pdv.db.v5.bak", System.IO.Path.GetFileName(db.BackupPath));
            Assert.True(File.Exists(path + ".v5.bak"));
            var photo = db.GetById(id)!;
            Assert.Equal("Une église romane.", photo.Description);
            Assert.Null(photo.DescriptionPrompt);
            Assert.Equal("Belle lumière.", Assert.Single(db.GetAnnotations(id)).Content);
            Assert.Contains("/p/exclue.jpg", db.GetExclusions());
            Assert.Single(db.Search("eglise"));
        }

        // La copie de sécurité est une base v5 complète.
        using (var c = new SqliteConnection($"Data Source={path}.v5.bak;Mode=ReadOnly;Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT (SELECT user_version FROM pragma_user_version), (SELECT description FROM photos);";
            using var r = cmd.ExecuteReader();
            Assert.True(r.Read());
            Assert.Equal(5, r.GetInt32(0));
            Assert.Equal("Une église romane.", r.GetString(1));
        }

        // Une deuxième migration ne remplace jamais une copie existante.
        DowngradeToV5(path);
        using (var db = new PhotoDatabase(path))
        {
            Assert.Equal("pdv.db.v5-2.bak", System.IO.Path.GetFileName(db.BackupPath));
            Assert.True(File.Exists(path + ".v5-2.bak"));
        }
        Assert.True(File.Exists(path + ".v5.bak"));
    }

    [Fact]
    public void Classic_search_finds_parts_of_file_names_and_word_beginnings_while_typing()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(System.IO.Path.Combine(tmp.Path, "pdv.db"));
        var raf = db.UpsertPhoto(Sample("/Volumes/Photos/Été 2024/_DSF3548.RAF", "Une église romane au coucher du soleil.\nMots-clés : église, roman"));
        var img = db.UpsertPhoto(Sample(@"D:\Archives\IMG_3552.jpg", "Un chien noir court sur la plage."));
        var other = db.UpsertPhoto(Sample("/p/a.jpg", "Une femme allongée."));
        db.SetAiElements(other, [new Content.ElementGroup("Corps", ["seins", "mains"])], "m", null);
        IReadOnlyList<long> Ids(string q) => db.Search(q).Select(p => p.Id).ToList();

        Assert.Equal([raf], Ids("3548"));        // milieu du nom de fichier
        Assert.Equal([raf], Ids("dsf35"));       // début, sans tenir compte de la casse
        Assert.Equal([raf], Ids("_DSF"));        // le « _ » n'est pas un joker
        Assert.Equal([img], Ids("img_35"));
        Assert.Equal([img], Ids(@"archives\img"));
        Assert.Equal([raf], Ids("ete 2024"));    // dossier, sans accents
        Assert.Equal([raf], Ids("eglis"));       // début de mot de la description
        Assert.Equal([raf], Ids("ÉGLISE coucher"));
        Assert.Equal([other], Ids("sein"));      // éléments visibles
        Assert.Empty(Ids("3548 chien"));         // tous les mots doivent correspondre
        Assert.Empty(Ids("%"));
        Assert.Equal(3, db.Search("").Count);
        Assert.Equal(3, db.CountSearch("  "));
        Assert.Equal(2, db.CountSearch("jpg"));
        Assert.True(db.Matches(img, "3552"));
        Assert.False(db.Matches(img, "3548"));
        Assert.Single(db.Search("jpg", limit: 1));
    }

    /// <summary>Ramène une base à la version 5 (avant description_prompt / described_utc, la table embeddings et les éléments visibles).</summary>
    private static void DowngradeToV5(string path)
    {
        SqliteConnection.ClearAllPools(); // la connexion de PhotoDatabase ne doit pas garder l'ancien schéma en cache
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            DROP TABLE model_timings;
            DROP TABLE web_image_pages;
            DROP TABLE web_candidates;
            DROP TABLE web_images;
            DROP TABLE web_sites;
            DROP TABLE print_records;
            DROP TABLE description_translations;
            DROP TABLE publish_texts;
            DROP TABLE keyword_aliases;
            DROP TABLE photo_keywords;
            DROP TABLE keywords;
            DROP TABLE series_photos;
            DROP TABLE series;
            DROP TABLE embeddings;
            DROP TABLE collections;
            DROP TABLE face_rejections;
            DROP TABLE faces;
            DROP TABLE persons;
            ALTER TABLE photos DROP COLUMN faces_utc;
            DROP INDEX IF EXISTS ix_photos_sha256;
            ALTER TABLE photos DROP COLUMN phash;
            ALTER TABLE photos DROP COLUMN sharpness;
            ALTER TABLE photos DROP COLUMN dominant_colors;
            ALTER TABLE photos DROP COLUMN visual_signature;
            DROP TRIGGER photos_ai;
            DROP TRIGGER photos_ad;
            DROP TRIGGER photos_au;
            DROP TABLE photos_fts;
            ALTER TABLE photos DROP COLUMN elements;
            ALTER TABLE photos DROP COLUMN elements_model;
            ALTER TABLE photos DROP COLUMN elements_utc;
            ALTER TABLE photos DROP COLUMN elements_edited;
            ALTER TABLE photos DROP COLUMN elements_updated;
            ALTER TABLE photos DROP COLUMN elements_error;
            ALTER TABLE photos DROP COLUMN elements_prompt;
            CREATE VIRTUAL TABLE photos_fts USING fts5(
                description, path, content='photos', content_rowid='id', tokenize='unicode61 remove_diacritics 2');
            CREATE TRIGGER photos_ai AFTER INSERT ON photos BEGIN
                INSERT INTO photos_fts(rowid, description, path) VALUES (new.id, new.description, new.path);
            END;
            CREATE TRIGGER photos_ad AFTER DELETE ON photos BEGIN
                INSERT INTO photos_fts(photos_fts, rowid, description, path) VALUES ('delete', old.id, old.description, old.path);
            END;
            CREATE TRIGGER photos_au AFTER UPDATE ON photos BEGIN
                INSERT INTO photos_fts(photos_fts, rowid, description, path) VALUES ('delete', old.id, old.description, old.path);
                INSERT INTO photos_fts(rowid, description, path) VALUES (new.id, new.description, new.path);
            END;
            INSERT INTO photos_fts(photos_fts) VALUES ('rebuild');
            ALTER TABLE photos DROP COLUMN description_prompt;
            ALTER TABLE photos DROP COLUMN described_utc;
            PRAGMA user_version = 5;
            """;
        cmd.ExecuteNonQuery();
    }
}
