using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>v0.3 : collections intelligentes et surveillance des dossiers.</summary>
public class CollectionsAndWatchTests
{
    [Fact]
    public void Collections_are_saved_searches_replaced_by_name_and_deleted_without_touching_photos()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(new Models.PhotoRecord
        {
            Path = "/p/a.jpg", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = "Une plage.",
        });

        var beach = db.SaveCollection("Plages", "plage coucher de soleil", naturalLanguage: true, precision: 3);
        db.SaveCollection("Fuji", "DSF", naturalLanguage: false, precision: 9);
        Assert.Equal(["Fuji", "Plages"], db.GetCollections().Select(c => c.Name));
        var fuji = db.GetCollections()[0];
        Assert.False(fuji.NaturalLanguage);
        Assert.Equal(4, fuji.Precision); // borné

        // Même nom (casse ignorée) : la recherche est remplacée, pas de doublon.
        Assert.Equal(beach, db.SaveCollection("plages", "plage", naturalLanguage: true, precision: 1));
        var plages = db.GetCollections().Single(c => c.Id == beach);
        Assert.Equal("plage", plages.Query);
        Assert.Equal(2, db.GetCollections().Count);

        db.RenameCollection(beach, "Bord de mer");
        Assert.Contains(db.GetCollections(), c => c.Name == "Bord de mer");
        db.DeleteCollection(beach);
        Assert.Single(db.GetCollections());
        Assert.Single(db.Search("plage")); // la photo est toujours là
        Assert.Throws<ArgumentException>(() => db.SaveCollection(" ", "x", false, 1));
    }

    [Fact]
    public async Task Watcher_reports_new_photos_once_the_folder_is_quiet()
    {
        using var tmp = new TempFolder();
        var folder = Path.Combine(tmp.Path, "photos");
        Directory.CreateDirectory(Path.Combine(folder, "sous"));
        var batches = new List<IReadOnlyList<string>>();
        var got = new TaskCompletionSource();
        using var watcher = new FolderWatcher([new PhotoFolderSetting(folder)], TimeSpan.FromMilliseconds(300));
        watcher.PhotosChanged += b =>
        {
            lock (batches) batches.Add(b);
            got.TrySetResult();
        };
        Assert.Equal([folder], watcher.Folders);

        await File.WriteAllBytesAsync(Path.Combine(folder, "a.jpg"), TempFolder.TinyPng, TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(folder, "sous", "b.png"), TempFolder.TinyPng, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "pas une photo", TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(Path.Combine(folder, "._a.jpg"), [0], TestContext.Current.CancellationToken);

        await got.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var all = batches.SelectMany(b => b).Select(Path.GetFileName).Distinct().OrderBy(n => n).ToList();
        Assert.Equal(["a.jpg", "b.png"], all);
    }

    [Fact]
    public void Watcher_ignores_missing_folders()
    {
        using var watcher = new FolderWatcher([new PhotoFolderSetting("/dossier/introuvable")]);
        Assert.Empty(watcher.Folders);
        watcher.Flush(); // rien à signaler, pas d'erreur
    }
}
