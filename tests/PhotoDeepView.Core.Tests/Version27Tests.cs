using ImageMagick;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.7 : requêtes enregistrées, table de correspondance des emplacements, fichiers déplacés retrouvés.</summary>
public class Version27Tests
{
    private static long Add(PhotoDatabase db, string path, string? description = null, DateTimeOffset? taken = null, string? sha = null, long size = 1) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = sha ?? new string('c', 63) + (path.Length % 10), SizeBytes = size, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = description, TakenAt = taken, Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });

    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    // ---------- Requêtes enregistrées ----------

    [Fact]
    public void Saved_queries_are_stored_neutral_checked_and_kept_in_the_human_work_backup()
    {
        using var _ = L.Use("fr");
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Une église", new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero));
        Add(db, "/p/b.jpg", "Une plage", new DateTimeOffset(2024, 5, 1, 0, 0, 0, TimeSpan.Zero));

        db.SaveQuery("Cette année", "? année=2026 et décrite:oui");
        Assert.Throws<FilterSyntaxException>(() => db.SaveQuery("Cassée", "? objectiv:85"));
        Assert.Throws<ArgumentException>(() => db.SaveQuery(new string('x', 101), "? iso>1"));
        var saved = db.GetSavedQueries().Single();
        Assert.Equal("? year=2026 AND described:yes", saved.Query);
        Assert.Equal("? année=2026 et décrite:oui", saved.Display);
        using (L.Use("en")) Assert.Equal("? year=2026 and described:yes", saved.Display);
        db.SaveQuery("cette ANNÉE", "? année=2026"); // même nom : remplacée
        Assert.Equal("? year=2026", db.GetSavedQueries().Single().Query);

        // Collection et règle de priorité faites d'une requête.
        db.SaveCollection("2026", "? année=2026 | église", false, 1);
        var collection = db.GetCollections().Single();
        Assert.Equal("? year=2026 | église", collection.Query);
        Assert.Equal([a], db.IdsOfCollection(collection));
        Assert.Equal([a], db.IdsMatching(new PriorityRule { Query = "? year=2026" }));
        Assert.Empty(db.IdsMatching(new PriorityRule { Query = "? n'importe quoi" })); // refusée : aucune photo
        Assert.Equal("année=2026", new PriorityRule { Query = "? year=2026" }.Describe().Replace("? ", string.Empty, StringComparison.Ordinal));

        // Sauvegarde du travail humain : les requêtes sont gardées, et revérifiées à la réapplication.
        var file = db.ExportHumanWork();
        Assert.Equal("? year=2026", file.SavedQueries.Single().Query);
        using var other = new PhotoDatabase(Path.Combine(tmp.Path, "other.db"));
        other.ApplyHumanWork(file with { SavedQueries = [.. file.SavedQueries, new HumanWorkQuery("Piège", "? description:x'; DROP TABLE photos; --")] });
        Assert.Equal(["Cette année"], other.GetSavedQueries().Select(q => q.Name));
        Assert.Equal(0, other.CountSearch(""));
    }

    [Fact]
    public void Migration_to_27_adds_the_saved_queries_table()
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
            cmd.CommandText = "DROP TABLE saved_queries; PRAGMA user_version = 26;";
            cmd.ExecuteNonQuery();
        }
        using var db = new PhotoDatabase(path);
        Assert.NotNull(db.BackupPath);
        db.SaveQuery("x", "? iso>1");
        Assert.Single(db.GetSavedQueries());
    }

    // ---------- Table de correspondance ----------

    [Fact]
    public void Mapping_preview_counts_found_missing_conflicts_and_catalogs()
    {
        var photos = new[]
        {
            "/Users/zem/Photos/2026/a.jpg", "/Users/zem/Photos/2026/b.jpg", "/Users/zem/Photos/c.jpg",
            "/Volumes/Archives/x.jpg", "/Volumes/Archives/y.jpg",
            @"D:\Photos\c.jpg", // existe déjà sous le nouveau nom de /Users/zem/Photos/c.jpg
            "/Volumes/Old/z.jpg",
            "/Users/zem/Ici/ok.jpg",
        };
        var catalogs = new[] { "/Users/zem/Photos/Lightroom/cat.lrcat", "/Users/zem/Ailleurs/autre.lrcat" };
        var mappings = new[] { new RootMapping("/Users/zem/Photos", @"D:\Photos"), new RootMapping("/Volumes/Archives", @"\\nas\archives") };
        var onDisk = new HashSet<string>(StringComparer.Ordinal)
        {
            @"D:\Photos\2026\a.jpg", @"D:\Photos\c.jpg", @"D:\Photos\Lightroom\cat.lrcat", "/Users/zem/Ici/ok.jpg",
        };
        var preview = LocationMapping.Preview(photos, catalogs, mappings, [], allowNetwork: false, exists: onDisk.Contains,
            cancellationToken: TestContext.Current.CancellationToken);

        var photosRow = preview.Rows[0];
        Assert.Equal((3, 1, 1, 0, 1), (photosRow.Photos, photosRow.Found, photosRow.Missing, photosRow.Unchecked, photosRow.Conflicts));
        Assert.Equal((1, 1), (photosRow.Catalogs, photosRow.CatalogsFound));
        var nas = preview.Rows[1];
        Assert.Equal((2, 0, 0, 2), (nas.Photos, nas.Found, nas.Missing, nas.Unchecked)); // réseau : pas contacté
        Assert.Equal(2, preview.UnchangedFound); // ok.jpg et D:\Photos\c.jpg, déjà à leur place
        Assert.Equal(1, preview.UnresolvedPhotos); // /Volumes/Old/z.jpg : aucune correspondance, introuvable
        Assert.Equal("/Volumes/Old", preview.Unresolved.Single().Root);
        Assert.Equal((2, 1), (preview.Catalogs, preview.CatalogsFound));
        Assert.Equal(["/Users/zem/Ailleurs/autre.lrcat"], preview.CatalogsMissing);

        var withNetwork = LocationMapping.Preview(photos, catalogs, mappings, [], allowNetwork: true, exists: onDisk.Contains,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((0, 2), (withNetwork.Rows[1].Unchecked, withNetwork.Rows[1].Missing));

        Assert.Equal(@"E:\Photos", LocationMapping.Suggest("/Users/zem/Photos/", [new RootMapping("/Users/zem/Photos", @"E:\Photos")], []));
    }

    [Fact]
    public void Remapping_the_open_database_resets_the_file_state_and_reads_archive_content()
    {
        using var tmp = new TempFolder();
        var dbPath = Path.Combine(tmp.Path, "pdv.db");
        var newRoot = Path.Combine(tmp.Path, "nouveau");
        Directory.CreateDirectory(newRoot);
        File.WriteAllText(Path.Combine(newRoot, "a.jpg"), "x");
        long a;
        using (var db = new PhotoDatabase(dbPath))
        {
            a = Add(db, "/ancien/a.jpg", sha: new string('d', 64));
            db.MarkMoved([new MovedFile(a, "/ancien/a.jpg", "/ailleurs/a.jpg")]);
        }
        var archive = Path.Combine(tmp.Path, "base" + DatabaseArchive.Extension);
        DatabaseArchive.Export(dbPath, archive, ["/ancien"], "2.7.0");
        var (photos, catalogs) = DatabaseArchive.ReadContent(archive);
        Assert.Equal(["/ancien/a.jpg"], photos);
        Assert.Empty(catalogs);

        using (var db = new PhotoDatabase(dbPath))
        {
            var preview = LocationMapping.Preview(db.GetAllPaths(), db.GetLightroomCatalogs(), [new RootMapping("/ancien", newRoot)], [],
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1, preview.Rows[0].Found);
            Assert.Equal((1, 0), db.RemapPaths(new PathRemapper([new RootMapping("/ancien", newRoot)])));
            Assert.Equal(Path.Combine(newRoot, "a.jpg"), db.GetById(a)!.Path);
            Assert.Empty(db.GetMovedProposals());
            Assert.Equal(1, db.CountFileStates()[FileState.Online]);
        }
    }

    // ---------- Fichiers déplacés ----------

    private static void WriteJpeg(string source, string target, string? date, int? resize = null, int quality = 92)
    {
        using var image = new MagickImage(source);
        if (resize is { } r) image.Resize((uint)r, (uint)r);
        image.Quality = (uint)quality;
        var exif = new ExifProfile();
        if (date is not null) exif.SetValue(ExifTag.DateTimeOriginal, date);
        image.SetProfile(exif);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        image.Write(target, MagickFormat.Jpeg);
    }

    [Fact]
    public async Task Moved_files_are_found_by_name_size_and_date_then_by_image_then_by_content()
    {
        var ct = TestContext.Current.CancellationToken;
        using var tmp = new TempFolder();
        var old = Path.Combine(tmp.Path, "ancien");
        var now = Path.Combine(tmp.Path, "rangé");
        var july = new DateTimeOffset(2026, 7, 4, 18, 0, 0, TimeSpan.Zero);
        var august = new DateTimeOffset(2026, 8, 1, 9, 30, 0, TimeSpan.Zero);

        // 1. Même nom, même taille, même date.
        WriteJpeg(Asset("astronaut.jpg"), Path.Combine(now, "2026", "A001.jpg"), "2026:07:04 18:00:00");
        // 2. Réenregistrée plus petite sous un autre nom : même date, même image.
        WriteJpeg(Asset("cameraman.jpg"), Path.Combine(old, "B002.jpg"), "2026:08:01 09:30:00");
        var printer = new VisualFingerprinter();
        var bPrint = (await printer.ComputeAsync(Path.Combine(old, "B002.jpg"), ct)).Hash;
        WriteJpeg(Path.Combine(old, "B002.jpg"), Path.Combine(now, "export", "portrait-final.jpg"), "2026:08:01 09:30:00", resize: 200, quality: 70);
        // 3. Renommée sans date : même contenu.
        File.WriteAllBytes(Path.Combine(now, "renommee.bin"), [1, 2, 3, 4, 5]);
        // 4. Même nom et même taille, mais autre date : ce n'est pas la même photo.
        WriteJpeg(Asset("astronaut.jpg"), Path.Combine(now, "autre", "D004.jpg"), "2020:01:01 00:00:00");

        var a = new FileInfo(Path.Combine(now, "2026", "A001.jpg"));
        var d = new FileInfo(Path.Combine(now, "autre", "D004.jpg"));
        var missing = new List<FileRow>
        {
            new(1, Path.Combine(old, "A001.jpg"), a.Length, new string('0', 64)) { TakenAt = july },
            new(2, Path.Combine(old, "B002.jpg"), 999, new string('1', 64)) { TakenAt = august, Phash = bPrint },
            new(3, Path.Combine(old, "C003.bin"), 5, await Hashing.FileHasher.Sha256Async(Path.Combine(now, "renommee.bin"), ct)),
            new(4, Path.Combine(old, "D004.jpg"), d.Length, new string('2', 64)) { TakenAt = july },
        };
        File.Delete(Path.Combine(old, "B002.jpg"));

        var found = await FileChecker.FindMovedAsync(missing, [now], new HashSet<string>(), null, ct,
            async (file, token) => printer.CanCompute(file) ? (await printer.ComputeAsync(file, token)).Hash : null);

        Assert.Equal(3, found.Count);
        Assert.Equal((Path.Combine(now, "2026", "A001.jpg"), MovedMatch.NameSizeDate), (found[0].NewPath, found[0].Match));
        Assert.Equal((Path.Combine(now, "export", "portrait-final.jpg"), MovedMatch.Visual), (found[1].NewPath, found[1].Match));
        Assert.Equal((Path.Combine(now, "renommee.bin"), MovedMatch.Content), (found[2].NewPath, found[2].Match));
        Assert.DoesNotContain(found, f => f.PhotoId == 4);
        Assert.Equal(DateTime.SpecifyKind(july.DateTime, DateTimeKind.Unspecified), FileChecker.ReadTakenAt(a.FullName));
    }
}
