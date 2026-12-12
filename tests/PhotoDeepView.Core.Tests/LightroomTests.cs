using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Lightroom;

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
