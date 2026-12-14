using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Keywords;
using PhotoDeepView.Core.Lightroom;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>v1.6 : thésaurus de mots-clés hiérarchiques, photos de disques externes et fichiers déplacés.</summary>
public class KeywordsAndFilesTests
{
    private static long Add(PhotoDatabase db, string path, string? description = null, long size = 1, string? sha = null) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = sha ?? path, SizeBytes = size, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = description,
            Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });

    private static Dictionary<string, KeywordNode> Tree(PhotoDatabase db) =>
        db.GetKeywordTree().ToDictionary(n => n.Name, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Keywords_come_from_descriptions_and_metadata_with_their_hierarchy()
    {
        var entries = new List<MetadataEntry>
        {
            new("IPTC", "Keywords", "Lavaux;Suisse;vigne"),
            new("XMP", "dc:subject", "Lavaux;Suisse;vigne"),
            new("XMP", "lr:hierarchicalSubject", "Lieux|Suisse|Lavaux"),
        };
        var paths = KeywordParser.FromMetadata(entries).Select(p => string.Join('|', p)).ToList();
        Assert.Equal(["Lieux|Suisse|Lavaux", "vigne"], paths);
        Assert.Equal(["plage", "coucher de soleil", "mer"],
            KeywordParser.FromDescription("Une plage.\nMots-clés : plage, coucher de soleil ; mer.").Select(p => p[0]));

        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Vignes au bord du lac.\nMots-clés : vigne, lac, Lavaux");
        db.ReplaceMetadata(a, entries);
        var b = Add(db, "/p/b.jpg", "Mots-clés : lac, montagne");
        db.SyncKeywords();

        var tree = Tree(db);
        Assert.Equal(tree["Suisse"].Id, tree["Lavaux"].ParentId);         // « Lavaux » seul rejoint « Lieux › Suisse › Lavaux »
        Assert.Equal(tree["Lieux"].Id, tree["Suisse"].ParentId);
        Assert.Null(tree["vigne"].ParentId);
        Assert.Equal(2, tree["lac"].PhotoCount);
        Assert.Equal(["lac", "Lieux › Suisse › Lavaux", "vigne"], db.GetKeywordPathsOfPhoto(a));
        Assert.Equal([a], db.PhotoIdsWithKeyword(tree["Lieux"].Id));      // avec les sous-mots-clés
        Assert.Empty(db.PhotoIdsWithKeyword(tree["Lieux"].Id, includeDescendants: false));

        // La recherche classique trouve les photos d'un mot-clé parent.
        Assert.Equal([a], db.Search("lieux").Select(p => p.Id));
        Assert.Equal([b], db.Search("montagne").Select(p => p.Id));

        // Une description corrigée : les mots-clés suivent, ceux devenus inutiles disparaissent.
        db.UpdateByUser(b, "Mots-clés : lac, forêt", null, null, null, null, ColorMode.Color);
        db.SyncKeywords([b]);
        tree = Tree(db);
        Assert.False(tree.ContainsKey("montagne"));
        Assert.True(tree.ContainsKey("forêt"));
    }

    [Fact]
    public void Renaming_merging_moving_and_removing_keywords_survive_the_next_sync()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Mots-clés : chien, toutou, Lavaux, flou");
        var b = Add(db, "/p/b.jpg", "Mots-clés : chiens, plage");
        db.SyncKeywords();
        var tree = Tree(db);

        // Renommage en masse : « chien » devient « Chien de berger » sur toutes ses photos.
        var renamed = db.RenameKeyword(tree["chien"].Id, "Chien de berger");
        // Fusion : « toutou » et « chiens » rejoignent « Chien de berger ».
        db.MergeKeywords(tree["toutou"].Id, renamed);
        db.MergeKeywords(tree["chiens"].Id, renamed);
        // Rangement : un groupe « Lieux » créé à la main, « Lavaux » dessous.
        var places = db.CreateKeyword("Lieux");
        db.MoveKeyword(tree["Lavaux"].Id, places);
        // Mot-clé écarté : retiré partout, ne revient pas.
        db.DeleteKeyword(tree["flou"].Id);
        Assert.Throws<InvalidOperationException>(() => db.MoveKeyword(places, Tree(db)["Lavaux"].Id));

        db.SyncKeywords();                                                // les descriptions n'ont pas changé
        tree = Tree(db);
        Assert.DoesNotContain(new[] { "chien", "chiens", "toutou", "flou" }, tree.ContainsKey);
        Assert.Equal(2, tree["Chien de berger"].PhotoCount);
        Assert.Equal(places, tree["Lavaux"].ParentId);
        Assert.Equal(["Chien de berger", "Lieux › Lavaux"], db.GetKeywordPathsOfPhoto(a));
        Assert.Equal(["Chien de berger", "plage"], db.GetKeywordPathsOfPhoto(b));

        // Renommer vers le nom d'un voisin fusionne les deux.
        Assert.Equal(tree["plage"].Id, db.RenameKeyword(tree["Chien de berger"].Id, "PLAGE"));
        Assert.Equal(2, Tree(db)["plage"].PhotoCount);

        // L'export prend les noms du thésaurus.
        Assert.Equal(["Lavaux", "plage"], db.GetKeywordNamesOfPhoto(a).Order());
    }

    [Fact]
    public void Lightroom_keywords_are_read_with_their_hierarchy_without_touching_the_catalog()
    {
        using var tmp = new TempFolder();
        var catalog = Path.Combine(tmp.Path, "cat.lrcat");
        using (var c = new SqliteConnection($"Data Source={catalog};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE Adobe_images (id_local INTEGER PRIMARY KEY, rootFile INTEGER, captureTime TEXT);
                CREATE TABLE AgLibraryKeyword (id_local INTEGER PRIMARY KEY, name TEXT, parent INTEGER);
                CREATE TABLE AgLibraryKeywordImage (id_local INTEGER PRIMARY KEY, image INTEGER, tag INTEGER);
                INSERT INTO AgLibraryKeyword VALUES (1, NULL, NULL), (2, 'Lieux', 1), (3, 'Suisse', 2), (4, 'Lavaux', 3), (5, 'Élodie', 1);
                INSERT INTO Adobe_images VALUES (500, 100, NULL), (501, 101, NULL);
                INSERT INTO AgLibraryKeywordImage VALUES (1, 500, 4), (2, 500, 5), (3, 501, 3);
                """;
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(catalog);

        var keywords = new LightroomCatalogReader().ReadKeywords(catalog, [100]);

        Assert.Equal(["Élodie", "Lieux|Suisse|Lavaux"], keywords[100].Select(p => string.Join('|', p)).Order());
        Assert.False(keywords.ContainsKey(101));                          // pas demandé
        Assert.Equal(before, File.ReadAllBytes(catalog));

        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg");
        Assert.Equal(2, db.SetLightroomKeywords(new Dictionary<long, IReadOnlyList<string[]>> { [a] = keywords[100] }));
        db.SyncKeywords();                                                // ne touche pas aux mots-clés de Lightroom
        Assert.Equal(["Élodie", "Lieux › Suisse › Lavaux"], db.GetKeywordPathsOfPhoto(a));
    }

    [Theory]
    [InlineData("/Volumes/Photos/2025/a.jpg", "/Volumes/Photos")]
    [InlineData("/media/zem/Archive/a.jpg", "/media/zem/Archive")]
    [InlineData("/mnt/nas/a.jpg", "/mnt/nas")]
    [InlineData(@"\\nas\photos\2025\a.jpg", @"\\nas\photos")]
    [InlineData(@"E:\Photos\a.jpg", @"E:\")]
    [InlineData("/Users/michel/Pictures/a.jpg", null)]
    public void External_volumes_are_recognised_from_the_path(string path, string? root) =>
        Assert.Equal(root, VolumeInfo.ExternalRootOf(path));

    [Fact]
    public async Task Offline_missing_and_moved_files_are_told_apart_and_relinked_in_the_database_only()
    {
        using var tmp = new TempFolder();
        var photos = Path.Combine(tmp.Path, "Photos");
        Directory.CreateDirectory(Path.Combine(photos, "rangées"));
        File.WriteAllText(Path.Combine(photos, "ici.jpg"), "ici");
        File.WriteAllText(Path.Combine(photos, "rangées", "deplacee.jpg"), "contenu déplacé");
        File.WriteAllText(Path.Combine(photos, "rangées", "homonyme.jpg"), "autre contenu!");
        var movedSha = await Hashing.FileHasher.Sha256Async(Path.Combine(photos, "rangées", "deplacee.jpg"), TestContext.Current.CancellationToken);

        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var here = Add(db, Path.Combine(photos, "ici.jpg"));
        var moved = Add(db, Path.Combine(photos, "deplacee.jpg"), "Une fiche à garder.", size: new FileInfo(Path.Combine(photos, "rangées", "deplacee.jpg")).Length, sha: movedSha);
        var sameName = Add(db, Path.Combine(photos, "homonyme.jpg"), size: new FileInfo(Path.Combine(photos, "rangées", "homonyme.jpg")).Length, sha: "autre");
        var offline = Add(db, "/Volumes/DisqueAbsent-PDV/2025/a.jpg");

        var report = FileChecker.Check(db.GetFileRows(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([here], report.With(FileState.Online));
        Assert.Equal([moved, sameName], report.With(FileState.Missing));
        Assert.Equal([offline], report.OfflineByVolume["/Volumes/DisqueAbsent-PDV"]);

        var missingRows = db.GetFileRows().Where(r => report.States[r.Id] == FileState.Missing).ToList();
        var found = await FileChecker.FindMovedAsync(missingRows, [photos], db.GetAllPaths().ToHashSet(),
            cancellationToken: TestContext.Current.CancellationToken);
        var hit = Assert.Single(found);                                   // l'homonyme n'a pas le même contenu
        Assert.Equal(Path.Combine(photos, "rangées", "deplacee.jpg"), hit.NewPath);

        Assert.True(db.RelinkPhoto(hit.PhotoId, hit.NewPath));
        Assert.Equal("Une fiche à garder.", db.GetByPath(hit.NewPath)!.Description);
        Assert.False(db.RelinkPhoto(sameName, Path.Combine(photos, "ici.jpg"))); // déjà indexé : refusé
        Assert.True(File.Exists(Path.Combine(photos, "rangées", "homonyme.jpg")));
    }
}
