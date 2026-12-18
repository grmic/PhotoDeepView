using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.9.1 : fenêtre Personnes rapide avec beaucoup de visages (calcul parallèle, groupes gardés dans la base).</summary>
public class Version291Tests
{
    /// <summary>Visages synthétiques : <paramref name="identities"/> personnes, chacune vue avec un peu de bruit.</summary>
    private static List<FaceRow> SyntheticFaces(int count, int identities, int seed, int dim = 64)
    {
        var random = new Random(seed);
        var centers = Enumerable.Range(0, identities).Select(_ => Normalized(Enumerable.Range(0, dim).Select(_ => (float)(random.NextDouble() * 2 - 1)).ToArray())).ToList();
        return Enumerable.Range(1, count).Select(id =>
        {
            var center = centers[random.Next(identities)];
            var v = center.Select(x => x + (float)(random.NextDouble() * 2 - 1) * 0.12f).ToArray();
            return new FaceRow(id, id, 0, 0, 0.1f, 0.1f, 0.5f + (float)random.NextDouble() / 2, Normalized(v), null, false);
        }).ToList();
    }

    private static float[] Normalized(float[] v)
    {
        FaceAnalyzer.Normalize(v);
        return v;
    }

    private static HashSet<string> Partition(IEnumerable<FaceCluster> clusters) =>
        clusters.Select(c => string.Join(",", c.Faces.Select(f => f.Id).Order())).ToHashSet();

    /// <summary>Référence : comparaison de toutes les paires, sans parallélisme.</summary>
    private static HashSet<string> SerialPartition(IReadOnlyList<FaceRow> faces, float threshold)
    {
        var parent = Enumerable.Range(0, faces.Count).ToArray();
        int Find(int x) => parent[x] == x ? x : parent[x] = Find(parent[x]);
        for (var i = 0; i < faces.Count; i++)
        {
            for (var j = 0; j < i; j++)
            {
                if (FaceClustering.Similarity(faces[i].Embedding, faces[j].Embedding) >= threshold) parent[Find(i)] = Find(j);
            }
        }
        return Enumerable.Range(0, faces.Count).GroupBy(Find).Where(g => g.Count() >= 2)
            .Select(g => string.Join(",", g.Select(i => faces[i].Id).Order())).ToHashSet();
    }

    [Fact]
    public void Parallel_clustering_matches_the_pairwise_reference()
    {
        var faces = SyntheticFaces(1500, 40, seed: 7);
        var clusters = FaceClustering.Cluster(faces);
        Assert.True(clusters.Count > 5);
        Assert.Equal(SerialPartition(faces, FaceClustering.ClusterThreshold), Partition(clusters));
        Assert.Equal(clusters.Select(c => c.Faces.Count), clusters.Select(c => c.Faces.Count).OrderDescending()); // les plus grands d'abord
    }

    [Fact]
    public void Cached_groups_give_the_same_result_and_only_new_faces_are_compared()
    {
        var faces = SyntheticFaces(1200, 30, seed: 11);
        var full = Partition(FaceClustering.Cluster(faces));

        FaceClustering.Cluster(faces.Take(800).ToList(), null, out var firstRoots, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(800, firstRoots.Count);
        var progress = new List<double>();
        var incremental = FaceClustering.Cluster(faces, firstRoots, out var roots, progress: new SyncProgress(progress.Add),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(full, Partition(incremental));
        Assert.Equal(1200, roots.Count);
        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.InRange(p, 0, 1));

        // Rien de nouveau : pas de comparaison, mêmes groupes.
        Assert.Equal(full, Partition(FaceClustering.Cluster(faces, roots, out var again, cancellationToken: TestContext.Current.CancellationToken)));
        Assert.Equal(roots.Count, again.Count);
    }

    [Fact]
    public void Named_or_ignored_faces_leave_their_cached_group()
    {
        var faces = SyntheticFaces(300, 6, seed: 3);
        var clusters = FaceClustering.Cluster(faces, null, out var roots, cancellationToken: TestContext.Current.CancellationToken);
        var biggest = clusters[0].Faces;
        var named = biggest.Take(3).Select(f => f.Id).ToHashSet();
        var ignored = biggest[3].Id;
        var changed = faces.Select(f => named.Contains(f.Id) ? f with { PersonId = 1 } : f.Id == ignored ? f with { Ignored = true } : f).ToList();

        var after = FaceClustering.Cluster(changed, roots, out var newRoots, cancellationToken: TestContext.Current.CancellationToken);
        Assert.DoesNotContain(after.SelectMany(c => c.Faces), f => named.Contains(f.Id) || f.Id == ignored);
        Assert.Equal(biggest.Count - 4, after.Single(c => c.Faces.Contains(biggest[4])).Faces.Count);
        Assert.False(newRoots.ContainsKey(ignored));
    }

    [Fact]
    public void Suggestions_compare_at_most_a_sample_of_each_person()
    {
        var faces = SyntheticFaces(400, 2, seed: 5);
        var person = faces[0].Embedding;
        var named = faces.Select(f => FaceClustering.Similarity(f.Embedding, person) > 0.6f && f.Id % 2 == 0 ? f with { PersonId = 9 } : f).ToList();
        Assert.True(named.Count(f => f.PersonId == 9) > FaceClustering.SuggestionSamplesPerPerson);

        var suggestions = FaceClustering.Suggest(named, new HashSet<(long, long)>(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotEmpty(suggestions);
        Assert.All(suggestions, s => Assert.Equal(9, s.PersonId));
        Assert.Equal(suggestions.Select(s => s.Similarity), suggestions.Select(s => s.Similarity).OrderDescending());
    }

    [Fact]
    public void Face_groups_are_saved_read_and_cleared_in_the_database()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        Assert.True(PhotoDatabase.SchemaVersion >= 29);
        db.UpsertPhoto(new Models.PhotoRecord { Path = "/p/a.jpg", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        var photo = db.GetByPath("/p/a.jpg")!.Id;
        float[] v = [1, 0, 0, 0];
        db.ReplaceFaces(photo, [new DetectedFace(0.1f, 0.1f, 0.2f, 0.2f, 0.9f, v, [1]), new DetectedFace(0.5f, 0.1f, 0.2f, 0.2f, 0.9f, v, [1])]);
        var ids = db.GetFaces().Select(f => f.Id).ToList();

        Assert.Empty(db.GetFaceGroups());
        db.SaveFaceGroups(new Dictionary<long, long> { [ids[0]] = ids[0], [ids[1]] = ids[0], [999_999] = ids[0] });
        var groups = db.GetFaceGroups();
        Assert.Equal(2, groups.Count); // un visage disparu n'est pas enregistré
        Assert.Equal(ids[0], groups[ids[1]]);

        // Photo réanalysée : ses anciens visages et leurs groupes disparaissent.
        db.ReplaceFaces(photo, [new DetectedFace(0.1f, 0.1f, 0.2f, 0.2f, 0.9f, v, [1])]);
        Assert.DoesNotContain(db.GetFaceGroups().Keys, k => ids.Contains(k));

        db.SaveFaceGroups(new Dictionary<long, long> { [db.GetFaces()[0].Id] = 1 });
        Assert.Single(db.GetFaceGroups());
        db.ClearFaceGroups();
        Assert.Empty(db.GetFaceGroups());
    }

    [Fact]
    public void A_version_28_database_gets_the_face_groups_table()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        using (var db = new PhotoDatabase(path)) { }
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "DROP TABLE face_groups; PRAGMA user_version = 28;";
            cmd.ExecuteNonQuery();
        }
        using (var db = new PhotoDatabase(path))
        {
            db.SaveFaceGroups(new Dictionary<long, long>());
            Assert.Empty(db.GetFaceGroups());
        }
    }

    /// <summary>Progress&lt;T&gt; rappelle sur le pool : celui-ci rappelle tout de suite, pour le test.</summary>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        private readonly Lock _lock = new();

        public void Report(double value)
        {
            lock (_lock) report(value);
        }
    }
}
