using System.IO.Compression;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Series;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>v1.5 : séries et projets, propositions de séances, archive de sauvegarde et transfert entre machines.</summary>
public class SeriesAndTransferTests
{
    private static long Add(PhotoDatabase db, string path, DateTimeOffset? taken = null, double? lat = null, double? lon = null, string? camera = null) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = Sha(path), SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch,
            TakenAt = taken, Latitude = lat, Longitude = lon, CameraModel = camera,
        });

    internal static string Sha(string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void A_series_keeps_its_order_and_deleting_it_never_touches_the_photos()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg");
        var b = Add(db, "/p/b.jpg");
        var c = Add(db, "/p/c.jpg");

        var id = db.CreateSeries("Exposition « Brumes »", [c, a]);
        Assert.Throws<InvalidOperationException>(() => db.CreateSeries("exposition « brumes »", [b]));
        Assert.Equal(1, db.AddToSeries(id, [a, b, 999]));          // a y est déjà, 999 n'existe pas
        Assert.Equal([c, a, b], db.GetSeriesPhotoIds(id));
        db.ReorderSeries(id, [b]);
        Assert.Equal([b, c, a], db.GetSeriesPhotoIds(id));
        Assert.Equal(1, db.RemoveFromSeries(id, [c]));
        db.RenameSeries(id, "Brumes");
        db.SetSeriesNote(id, "Tirages 30 × 40");
        var series = Assert.Single(db.GetSeries());
        Assert.Equal(("Brumes", "Tirages 30 × 40", 2), (series.Name, series.Note, series.Count));
        Assert.Equal([a, b], db.PhotosInSeries().Order());

        db.DeletePhotos([a]);                                     // une photo retirée de l'index quitte la série
        Assert.Equal([b], db.GetSeriesPhotoIds(id));
        db.DeleteSeries(id);
        Assert.Empty(db.GetSeries());
        Assert.NotNull(db.GetById(b));
        Assert.NotNull(db.GetById(c));
    }

    private static SessionPhoto P(long id, string taken, string folder = "Sortie", double? lat = null, double? lon = null, params string[] people) =>
        new(id, $"/photos/{folder}/{id}.jpg", DateTimeOffset.Parse(taken, System.Globalization.CultureInfo.InvariantCulture), "X-T5", lat, lon, people);

    [Fact]
    public void Sessions_are_split_by_time_gaps_and_distance_and_small_ones_are_not_proposed()
    {
        using var _ = L.Use("fr");
        var photos = new List<SessionPhoto>
        {
            // Matinée à Lavaux : 5 photos en 40 minutes, au même endroit.
            P(1, "2025-07-14T09:00:00+02:00", "Lavaux", 46.49, 6.74, "Élodie"),
            P(2, "2025-07-14T09:10:00+02:00", "Lavaux", 46.491, 6.741, "Élodie"),
            P(3, "2025-07-14T09:20:00+02:00", "Lavaux"),
            P(4, "2025-07-14T09:30:00+02:00", "Lavaux", 46.492, 6.742),
            P(5, "2025-07-14T09:40:00+02:00", "Lavaux"),
            // 30 minutes plus tard mais à 60 km : autre séance, de 4 photos.
            P(6, "2025-07-14T10:10:00+02:00", "Gruyère", 46.58, 7.08),
            P(7, "2025-07-14T10:15:00+02:00", "Gruyère"),
            P(8, "2025-07-14T10:20:00+02:00", "Gruyère"),
            P(9, "2025-07-14T10:25:00+02:00", "Gruyère"),
            // Le soir : 2 photos seulement, pas proposées.
            P(10, "2025-07-14T21:00:00+02:00", "2025-07-14"),
            P(11, "2025-07-14T21:05:00+02:00", "2025-07-14"),
        };

        var proposals = SessionSuggester.Suggest(photos);

        Assert.Equal(2, proposals.Count);
        Assert.Equal([6, 7, 8, 9], proposals[0].PhotoIds);       // la plus récente d'abord
        Assert.Equal([1, 2, 3, 4, 5], proposals[1].PhotoIds);
        Assert.Equal("14 juillet 2025 · Lavaux", proposals[1].Name);
        Assert.Contains("5 photos en 40 min", proposals[1].Details);
        Assert.Contains("même lieu (GPS)", proposals[1].Details);
        Assert.Equal(["Élodie"], proposals[1].People);

        // Les photos déjà rangées dans une série ne sont plus proposées.
        Assert.Single(SessionSuggester.Suggest(photos, new HashSet<long> { 6, 7 }));
    }

    [Fact]
    public void Dated_or_camera_folders_do_not_name_a_session_but_people_do()
    {
        Assert.False(SessionSuggester.IsMeaningfulFolder("2025-07-14"));
        Assert.False(SessionSuggester.IsMeaningfulFolder("100CANON"));
        Assert.False(SessionSuggester.IsMeaningfulFolder("DCIM"));
        Assert.True(SessionSuggester.IsMeaningfulFolder("Mariage Julie"));

        using var _ = L.Use("en");
        var photos = Enumerable.Range(1, 4).Select(i => P(i, $"2025-03-0{i}T10:00:00Z".Replace($"0{i}T", "01T").Replace("10:00", $"10:0{i}"), "100CANON", people: "Paul")).ToList();
        var proposal = Assert.Single(SessionSuggester.Suggest(photos));
        Assert.Equal("1 March 2025 · Paul", proposal.Name);
    }

    [Fact]
    public void Roots_are_replaced_between_mac_and_windows_with_the_right_separators()
    {
        var toWindows = new PathRemapper([new RootMapping("/Users/michel/Pictures", @"D:\Photos\"), new RootMapping("/Users/michel/Pictures/Lightroom", @"E:\LR")]);
        Assert.Equal(@"D:\Photos\2025\Lavaux\a.jpg", toWindows.Map("/Users/michel/Pictures/2025/Lavaux/a.jpg"));
        Assert.Equal(@"E:\LR\cat.lrcat", toWindows.Map("/users/MICHEL/pictures/Lightroom/cat.lrcat")); // le plus précis, casse ignorée
        Assert.Null(toWindows.Map("/Volumes/Disque/a.jpg"));

        var toMac = new PathRemapper([new RootMapping(@"C:\Users\Michel\Photos", "/Volumes/Photos")]);
        Assert.Equal("/Volumes/Photos/Été 2025/b.CR3", toMac.Map(@"C:\Users\Michel\Photos\Été 2025\b.CR3"));
        Assert.Equal('\\', PathRemapper.SeparatorOf(@"\\nas\photos"));
        Assert.Equal('/', PathRemapper.SeparatorOf("/Volumes/nas"));
    }

    [Fact]
    public void Roots_prefer_the_photo_folders_then_join_neighbour_folders()
    {
        var roots = PathRemapper.FindRoots(
        [
            "/Users/michel/Pictures/2024/a.jpg",
            "/Users/michel/Pictures/2025/Lavaux/b.jpg",
            "/Users/michel/Pictures/2025/Gruyère/c.jpg",
            "/Volumes/Archive/Scans/1998/d.tif",
            "/Volumes/Archive/Scans/1999/e.tif",
            "/Users/michel/Desktop/f.jpg",
        ], ["/Users/michel/Pictures/"]);

        Assert.Equal(
        [
            ("/Users/michel/Pictures", 3),
            ("/Volumes/Archive/Scans", 2),
            ("/Users/michel/Desktop", 1),
        ], roots);
    }

    [Fact]
    public void An_archive_moves_a_database_to_another_machine_and_the_replaced_base_is_backed_up()
    {
        using var tmp = new TempFolder();
        var source = Path.Combine(tmp.Path, "mac", "pdv.db");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        long a;
        using (var db = new PhotoDatabase(source))
        {
            a = Add(db, "/Users/michel/Pictures/2025/a.jpg", new DateTimeOffset(2025, 7, 14, 9, 0, 0, TimeSpan.Zero));
            Add(db, "/Users/michel/Pictures/2025/b.jpg");
            db.AddExclusions(["/Users/michel/Pictures/2025/floue.jpg"]);
            db.CreateSeries("Lavaux", [a]);
        }
        var archive = Path.Combine(tmp.Path, "transfert" + DatabaseArchive.Extension);

        var manifest = DatabaseArchive.Export(source, archive, ["/Users/michel/Pictures"], "1.5.0");
        Assert.Equal(2, manifest.Photos);
        Assert.Equal(PhotoDatabase.SchemaVersion, manifest.Schema);
        Assert.Equal([new ArchiveRoot("/Users/michel/Pictures", 2)], manifest.Roots);
        Assert.Throws<IOException>(() => DatabaseArchive.Export(source, archive, [], "1.5.0")); // jamais d'écrasement
        Assert.Equal(manifest.Roots, DatabaseArchive.ReadManifest(archive).Roots);

        // Sur « l'autre machine », une base existe déjà : elle est sauvegardée avant d'être remplacée.
        var photos = Path.Combine(tmp.Path, "pc", "Photos");
        Directory.CreateDirectory(Path.Combine(photos, "2025"));
        File.WriteAllText(Path.Combine(photos, "2025", "a.jpg"), "x");
        var destination = Path.Combine(tmp.Path, "pc", "pdv.db");
        using (var old = new PhotoDatabase(destination)) Add(old, "/ancienne.jpg");

        var result = DatabaseArchive.Import(archive, destination, [new RootMapping("/Users/michel/Pictures", photos)]);

        Assert.Equal((2, 2, 0, 1), (result.Photos, result.Remapped, result.Conflicts, result.MissingFiles));
        Assert.NotNull(result.BackupPath);
        using (var backup = new PhotoDatabase(result.BackupPath!)) Assert.NotNull(backup.GetByPath("/ancienne.jpg"));
        using (var db = new PhotoDatabase(destination))
        {
            Assert.Null(db.GetByPath("/ancienne.jpg"));
            var moved = db.GetByPath(Path.Combine(photos, "2025", "a.jpg"));
            Assert.NotNull(moved);
            Assert.Equal([moved!.Id], db.GetSeriesPhotoIds(Assert.Single(db.GetSeries()).Id));
            Assert.Equal([Path.Combine(photos, "2025", "floue.jpg")], db.GetExclusions());
            Assert.Single(db.Search("a.jpg"));                    // l'index plein texte suit le nouveau chemin
        }
        Assert.Empty(Directory.GetFiles(Path.Combine(tmp.Path, "pc"), ".pdv-import-*"));
    }

    [Fact]
    public void Import_gives_up_when_the_database_to_replace_is_still_open_elsewhere()
    {
        using var tmp = new TempFolder();
        var source = Path.Combine(tmp.Path, "source.db");
        using (var db = new PhotoDatabase(source)) Add(db, "/p/nouvelle.jpg");
        var archive = Path.Combine(tmp.Path, "a" + DatabaseArchive.Extension);
        DatabaseArchive.Export(source, archive, [], "1.5.0");
        var destination = Path.Combine(tmp.Path, "dest.db");
        using (var db = new PhotoDatabase(destination)) Add(db, "/p/ancienne.jpg");

        // Une autre connexion (autre instance) garde la base ouverte, avec son journal WAL.
        using var other = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={destination};Pooling=False");
        other.Open();
        using (var cmd = other.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode = WAL; INSERT INTO exclusions (path, added_utc) VALUES ('/p/x.jpg', '2026-01-01');";
            cmd.ExecuteNonQuery();
        }

        var ex = Assert.Throws<IOException>(() => DatabaseArchive.Import(archive, destination, []));
        Assert.Contains("encore ouverte", ex.Message);
        other.Close();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (var db = new PhotoDatabase(destination))
        {
            Assert.NotNull(db.GetByPath("/p/ancienne.jpg"));       // rien n'a été remplacé
            Assert.Null(db.GetByPath("/p/nouvelle.jpg"));
            Assert.Equal(["/p/x.jpg"], db.GetExclusions());
        }
        Assert.Empty(Directory.GetFiles(tmp.Path, ".pdv-import-*"));
    }

    [Fact]
    public void An_archive_from_a_newer_version_or_another_zip_is_refused()
    {
        using var tmp = new TempFolder();
        var other = Path.Combine(tmp.Path, "autre.zip");
        using (var zip = ZipFile.Open(other, ZipArchiveMode.Create)) zip.CreateEntry("hello.txt");
        Assert.Throws<InvalidDataException>(() => DatabaseArchive.ReadManifest(other));

        var source = Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(source)) Add(db, "/p/a.jpg");
        var archive = Path.Combine(tmp.Path, "a" + DatabaseArchive.Extension);
        DatabaseArchive.Export(source, archive, [], "1.5.0");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            zip.GetEntry("manifest.json")!.Delete();
            using var w = new StreamWriter(zip.CreateEntry("manifest.json").Open());
            w.Write($$"""{"format":1,"schema":{{PhotoDatabase.SchemaVersion + 1}},"photos":1,"roots":[]}""");
        }
        var destination = Path.Combine(tmp.Path, "dest.db");
        Assert.Throws<NewerDatabaseException>(() => DatabaseArchive.Import(archive, destination, []));
        Assert.False(File.Exists(destination));
    }
}
