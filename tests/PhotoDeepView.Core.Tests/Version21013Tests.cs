using System.Diagnostics;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.10.13 : doublons sur une grande base (groupes en chaîne, même fichier indexé deux fois, rapidité).</summary>
public class Version21013Tests
{
    private static FingerprintRow Row(long id, string path, string sha, ulong hash, DateTimeOffset? taken = null, string? camera = null) =>
        new(id, path, sha, hash, 100, 1000, taken, camera, false, false);

    /// <summary>Empreinte informative (32 bits à 1), puis <paramref name="flips"/> bits inversés à partir de <paramref name="from"/>.</summary>
    private static ulong Hash(int from, int flips)
    {
        var h = 0x00000000FFFFFFFFUL;
        for (var b = from; b < from + flips; b++) h ^= 1UL << (b % 64);
        return h;
    }

    [Fact]
    public void A_chain_of_slightly_different_images_is_not_merged_into_one_huge_group()
    {
        // Chaque image ne diffère de la précédente que de 4 bits, mais la 1re et la 20e n'ont plus rien à voir.
        var rows = new List<FingerprintRow>();
        var h = 0x00000000FFFFFFFFUL;
        for (var i = 0; i < 20; i++)
        {
            rows.Add(Row(i + 1, $"/p/{i}.jpg", $"s{i}", h));
            for (var b = 0; b < 4; b++) h ^= 1UL << ((i * 4 + b) % 64);
        }
        Assert.True(VisualFingerprint.Distance(rows[0].Hash, rows[^1].Hash) > DuplicateFinder.BurstDistance);

        var groups = DuplicateFinder.Find(rows);
        Assert.True(groups.Count > 1);
        foreach (var g in groups)
            foreach (var m in g.Members)
                foreach (var o in g.Members)
                    Assert.True(VisualFingerprint.Distance(m.Hash, o.Hash) <= 2 * DuplicateFinder.SimilarDistance);
        Assert.Equal(groups.Sum(g => g.Members.Count), groups.SelectMany(g => g.Members).Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public void The_same_file_indexed_under_two_spellings_is_flagged_and_real_copies_are_not()
    {
        var rows = new List<FingerprintRow>
        {
            Row(1, @"D:\Photos\2020\IMG_1.jpg", "a", Hash(0, 0)),
            Row(2, @"d:\photos\2020\img_1.JPG", "a", Hash(0, 0)),
            Row(3, @"D:\Photos\IMG_2.jpg", "b", Hash(10, 20)),
            Row(4, @"E:\Sauvegarde\IMG_2.jpg", "b", Hash(10, 20)),
        };
        var groups = DuplicateFinder.Find(rows);
        Assert.Equal(2, groups.Count);
        Assert.True(groups.Single(g => g.Members.Any(m => m.Id == 1)).IndexedTwice);
        Assert.False(groups.Single(g => g.Members.Any(m => m.Id == 3)).IndexedTwice);
        Assert.All(groups, g => Assert.Equal(DuplicateKind.Identical, g.Kind));
        Assert.Equal(DuplicateFinder.PathKey("/a/B.jpg"), DuplicateFinder.PathKey(@"\A\b.JPG"));
    }

    [Fact]
    public void Identical_files_are_compared_once_and_stay_together_in_a_similar_group()
    {
        var rows = new List<FingerprintRow>
        {
            Row(1, "/a/x.jpg", "same", Hash(0, 0)),
            Row(2, "/b/x.jpg", "same", Hash(0, 0)),
            Row(3, "/c/x-web.jpg", "other", Hash(3, 3)),
        };
        var group = Assert.Single(DuplicateFinder.Find(rows));
        Assert.Equal(DuplicateKind.Similar, group.Kind);
        Assert.Equal(3, group.Members.Count);
    }

    [Fact]
    public void Sixty_thousand_photos_are_grouped_quickly()
    {
        var random = new Random(3);
        var rows = new List<FingerprintRow>(60_000);
        var start = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 60_000; i++)
        {
            // Un tiers de copies ou de versions proches d'une photo précédente.
            var hash = i > 0 && i % 3 == 0 ? rows[random.Next(i)].Hash ^ (1UL << random.Next(64)) : (ulong)random.NextInt64();
            rows.Add(Row(i + 1, $"/p/{i}.jpg", $"s{i}", hash, start.AddSeconds(i * 7), "X"));
        }
        var watch = Stopwatch.StartNew();
        var groups = DuplicateFinder.Find(rows);
        watch.Stop();
        Assert.NotEmpty(groups);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.Elapsed}");
    }

    [Fact]
    public void Lookup_by_path_can_ignore_case_and_records_are_read_in_batches()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var record = new PhotoRecord
        {
            Path = @"D:\Photos\IMG_1.jpg",
            Sha256 = "abc",
            SizeBytes = 42,
            ModifiedUtc = new DateTimeOffset(2024, 7, 14, 10, 0, 0, TimeSpan.Zero),
            Status = PhotoStatus.MetadataExtracted,
        };
        var id = db.UpsertPhoto(record);
        var id2 = db.UpsertPhoto(record with { Path = "/autre.jpg" });

        Assert.Null(db.FindByPath(@"d:\photos\img_1.JPG", ignoreCase: false));
        Assert.Equal(id, db.FindByPath(@"d:\photos\img_1.JPG", ignoreCase: true)?.Id);
        Assert.Equal(id, db.FindByPath(@"D:\Photos\IMG_1.jpg", ignoreCase: false)?.Id);
        Assert.Equal([id, id2], db.GetByIds([id2, id, 999, id]).Select(r => r.Id).Order());
    }
}
