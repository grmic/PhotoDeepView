using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Tests;

public class LightroomTests
{
    /// <summary>Crée un mini-catalogue avec le sous-ensemble du schéma Lightroom que l'on lit.</summary>
    private static string CreateCatalog(TempFolder tmp, string rootAbsolutePath)
    {
        var path = System.IO.Path.Combine(tmp.Path, "Test.lrcat");
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE AgLibraryRootFolder (id_local INTEGER PRIMARY KEY, absolutePath TEXT, name TEXT);
            CREATE TABLE AgLibraryFolder (id_local INTEGER PRIMARY KEY, rootFolder INTEGER, pathFromRoot TEXT);
            CREATE TABLE AgLibraryFile (id_local INTEGER PRIMARY KEY, folder INTEGER, baseName TEXT, extension TEXT, idx_filename TEXT);
            INSERT INTO AgLibraryRootFolder VALUES (1, $root, 'Photos');
            INSERT INTO AgLibraryFolder VALUES (10, 1, '2024/Été/');
            INSERT INTO AgLibraryFile VALUES (100, 10, 'IMG_0001', 'CR3', 'IMG_0001.CR3');
            INSERT INTO AgLibraryFolder VALUES (11, 1, '');
            INSERT INTO AgLibraryFile VALUES (101, 11, 'racine', 'jpg', 'racine.jpg');
            """;
        cmd.Parameters.AddWithValue("$root", rootAbsolutePath);
        cmd.ExecuteNonQuery();
        return path;
    }

    [Fact]
    public void ReadAll_rebuilds_full_paths_from_mac_catalog()
    {
        using var tmp = new TempFolder();
        var catalog = CreateCatalog(tmp, "/Volumes/Photos/");

        var refs = new LightroomCatalogReader().ReadAll(catalog).OrderBy(r => r.LightroomFileId).ToList();

        Assert.Equal("/Volumes/Photos/2024/Été/IMG_0001.CR3", refs[0].FilePath);
        Assert.Equal("/Volumes/Photos/racine.jpg", refs[1].FilePath);
        Assert.All(refs, r => Assert.Equal(catalog, r.CatalogPath));
    }

    [Fact]
    public void ReadAll_uses_backslashes_for_windows_catalog()
    {
        using var tmp = new TempFolder();
        var catalog = CreateCatalog(tmp, @"D:\Photos\");

        var refs = new LightroomCatalogReader().ReadAll(catalog);

        Assert.Contains(refs, r => r.FilePath == @"D:\Photos\2024\Été\IMG_0001.CR3");
    }

    [Fact]
    public void TryDelete_never_touches_a_user_catalog()
    {
        using var tmp = new TempFolder();
        var userCatalog = tmp.File("Mon Catalogue.lrcat");
        var lookalike = tmp.File("pdv-lrcat-copy-abc.lrcat"); // bon nom mais hors du dossier temporaire du système

        LightroomCatalogReader.TryDelete(userCatalog);
        LightroomCatalogReader.TryDelete(lookalike);

        Assert.True(File.Exists(userCatalog));
        Assert.True(File.Exists(lookalike));
        Assert.True(LightroomCatalogReader.IsOwnTempCopy(Path.Combine(Path.GetTempPath(), "pdv-lrcat-copy-123.lrcat")));
        Assert.False(LightroomCatalogReader.IsOwnTempCopy(Path.Combine(Path.GetTempPath(), "Catalogue.lrcat")));
    }

    [Fact]
    public void FindCatalogs_lists_lrcat_files()
    {
        using var tmp = new TempFolder();
        tmp.File("Lightroom/Mon Catalogue.lrcat");
        tmp.File("Lightroom/Mon Catalogue Previews.lrdata/x.db");

        Assert.Single(LightroomCatalogReader.FindCatalogs(tmp.Path));
    }

    [Fact]
    public void Index_matches_windows_catalog_with_mac_path_through_mapping()
    {
        using var tmp = new TempFolder();
        var catalog = CreateCatalog(tmp, @"D:\Photos\");
        var index = new LightroomIndex(new PathNormalizer(new Dictionary<string, string> { [@"D:\Photos"] = "/Volumes/Photos" }));
        index.Add(new LightroomCatalogReader().ReadAll(catalog));

        // Nom de dossier en forme décomposée (NFD), comme macOS peut le renvoyer.
        var hits = index.Find("/Volumes/PHOTOS/2024/E\u0301te\u0301/img_0001.cr3");

        Assert.Single(hits);
        Assert.Equal(100, hits[0].LightroomFileId);
        Assert.Empty(index.Find("/Volumes/Photos/absente.jpg"));
    }

    [Theory]
    [InlineData("/Volumes/Photos/_DSF1082.RAF", "_dsf1082")]
    [InlineData(@"D:\Export\_DSF1082-c.jpg", "_dsf1082")]
    [InlineData("/x/_DSF1082-Modifier.jpg", "_dsf1082")]
    [InlineData("/x/IMG_1234-Edit-2.jpg", "img_1234")]
    [InlineData("/x/IMG_1234 (1).jpg", "img_1234")]
    [InlineData("/x/IMG_1234.jpg", "img_1234")]
    [InlineData("/x/2024.jpg", "2024")]
    [InlineData("/x/DSC-01.jpg", "dsc-01")]
    public void NameKey_ignores_extension_case_and_export_suffixes(string path, string expected) =>
        Assert.Equal(expected, LightroomIndex.NameKey(path));

    private static LightroomReference Raw(string catalog, long id, DateTime? capture, string? camera = "X-T5") =>
        new(catalog, $"/Volumes/RAW/{id}/_DSF1082.RAF", id) { CaptureTime = capture, CameraModel = camera };

    [Fact]
    public void Index_matches_exported_jpeg_to_raw_by_name_confirmed_by_date()
    {
        var shot = new DateTime(2024, 7, 14, 18, 30, 5);
        var index = new LightroomIndex(new PathNormalizer());
        index.Add([
            Raw("/c/2024.lrcat", 1, shot),
            Raw("/c/2019.lrcat", 2, new DateTime(2019, 3, 2, 10, 0, 0)), // homonyme d'une autre année
            Raw("/c/Vieux.lrcat", 3, null),                              // pas de date dans ce catalogue
            Raw("/c/Autre.lrcat", 4, shot, camera: "Canon EOS R5"),      // autre appareil
        ]);

        var hits = index.Find("/Users/zem/Export/_DSF1082-c.jpg", shot.AddSeconds(1), "X-T5");

        Assert.Equal(2, hits.Count);
        Assert.Equal(LightroomMatch.NameAndDate, hits.Single(h => h.CatalogPath == "/c/2024.lrcat").Match);
        Assert.Equal(LightroomMatch.NameOnly, hits.Single(h => h.CatalogPath == "/c/Vieux.lrcat").Match);
    }

    [Fact]
    public void Index_reports_exact_path_once()
    {
        var index = new LightroomIndex(new PathNormalizer());
        index.Add([new LightroomReference("/c/A.lrcat", "/p/IMG_1.jpg", 1)]);

        var hit = Assert.Single(index.Find("/p/IMG_1.jpg"));
        Assert.Equal(LightroomMatch.ExactPath, hit.Match);
    }

    [Fact]
    public void ReadAll_reads_capture_time_and_camera_when_available()
    {
        using var tmp = new TempFolder();
        var catalog = CreateCatalog(tmp, "/Volumes/Photos/");
        using (var c = new SqliteConnection($"Data Source={catalog};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Adobe_images (id_local INTEGER PRIMARY KEY, rootFile INTEGER, captureTime TEXT);
                CREATE TABLE AgHarvestedExifMetadata (id_local INTEGER PRIMARY KEY, image INTEGER, cameraModelRef INTEGER);
                CREATE TABLE AgInternedExifCameraModel (id_local INTEGER PRIMARY KEY, value TEXT);
                INSERT INTO Adobe_images VALUES (500, 100, '2024-07-14T18:30:05.120');
                INSERT INTO Adobe_images VALUES (501, 100, '2024-07-14T18:30:05'); -- copie virtuelle
                INSERT INTO AgInternedExifCameraModel VALUES (7, 'X-T5');
                INSERT INTO AgHarvestedExifMetadata VALUES (1, 500, 7);
                """;
            cmd.ExecuteNonQuery();
        }

        var refs = new LightroomCatalogReader().ReadAll(catalog);

        var raw = Assert.Single(refs, r => r.LightroomFileId == 100);
        Assert.Equal(new DateTime(2024, 7, 14, 18, 30, 5), raw.CaptureTime);
        Assert.Equal("X-T5", raw.CameraModel);
        Assert.Null(Assert.Single(refs, r => r.LightroomFileId == 101).CaptureTime);
    }

    [Theory]
    [InlineData(@"C:\Users\Zem\Pictures\", "c:/users/zem/pictures")]
    [InlineData("/Users/zem/Pictures/a.JPG", "/users/zem/pictures/a.jpg")]
    public void Normalizer_unifies_separators_and_case(string input, string expected) =>
        Assert.Equal(expected, new PathNormalizer().Normalize(input));

    [Fact]
    public void Normalizer_does_not_map_partial_folder_names()
    {
        var n = new PathNormalizer(new Dictionary<string, string> { ["/Volumes/Photos"] = "d:/photos" });
        Assert.Equal("/volumes/photos2/a.jpg", n.Normalize("/Volumes/Photos2/a.jpg"));
    }
}
