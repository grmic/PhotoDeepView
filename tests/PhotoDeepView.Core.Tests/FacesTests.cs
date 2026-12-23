using ImageMagick;
using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Tests;

/// <summary>v0.5 : visages détectés en local, personnes nommées par l'utilisateur, recherche par nom.</summary>
public class FacesTests
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    private static FaceAnalyzer Analyzer => FaceAnalyzer.Shared ?? throw new InvalidOperationException(FaceAnalyzer.UnavailableReason);

    /// <summary>Copie de l'astronaute retournée et réduite : même personne, autre image.</summary>
    private static string FlippedCopy(TempFolder tmp, string name)
    {
        using var image = new MagickImage(Asset("astronaut.jpg"));
        image.Flop();
        image.Resize(300, 300);
        image.Quality = 90;
        var path = Path.Combine(tmp.Path, "photos", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        image.Write(path);
        return path;
    }

    [Fact]
    public async Task Faces_are_found_and_the_same_person_is_recognised()
    {
        using var tmp = new TempFolder();
        var ct = TestContext.Current.CancellationToken;
        var astronaut = Assert.Single(await Analyzer.AnalyzeAsync(Asset("astronaut.jpg"), ct));
        var again = Assert.Single(await Analyzer.AnalyzeAsync(FlippedCopy(tmp, "a.jpg"), ct));
        var cameraman = Assert.Single(await Analyzer.AnalyzeAsync(Asset("cameraman.jpg"), ct));

        Assert.Equal(512, astronaut.Embedding.Length);
        Assert.InRange(astronaut.X, 0.2f, 0.7f);
        Assert.InRange(astronaut.Width, 0.05f, 0.5f);
        Assert.NotEmpty(astronaut.Crop);
        Assert.InRange(FaceClustering.Similarity(astronaut.Embedding, astronaut.Embedding), 0.999f, 1.001f);
        Assert.True(FaceClustering.Similarity(astronaut.Embedding, again.Embedding) > 0.6f);
        Assert.True(FaceClustering.Similarity(astronaut.Embedding, cameraman.Embedding) < 0.3f);

        // Sans visage : rien.
        using var landscape = new MagickImage(MagickColors.SkyBlue, 400, 300) { Format = MagickFormat.Jpeg };
        Assert.Empty(Analyzer.AnalyzeImage(landscape.ToByteArray()));
    }

    private static float[] Vector(params (int Index, float Value)[] values)
    {
        var v = new float[8];
        foreach (var (i, x) in values) v[i] = x;
        FaceAnalyzer.Normalize(v);
        return v;
    }

    private static FaceRow Face(long id, float[] embedding, long? person = null, bool ignored = false, float confidence = 0.9f) =>
        new(id, id * 10, 0, 0, 0.1f, 0.1f, confidence, embedding, person, ignored);

    /// <summary>File d'attente de la télémétrie d'ONNX Runtime (macOS ; ailleurs, elle n'existe pas).</summary>
    private static string TelemetryQueue => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support",
        "Microsoft", "DeveloperTools", ".onnxruntime", "onnxruntime.db");

    private static long CountTelemetryEvents()
    {
        if (!File.Exists(TelemetryQueue)) return 0;
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={TelemetryQueue};Mode=ReadOnly;Pooling=False");
        connection.Open();
        var tables = new List<string>();
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table';";
            using var r = cmd.ExecuteReader();
            while (r.Read()) tables.Add(r.GetString(0));
        }
        long count = 0;
        foreach (var table in tables)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT count(*) FROM \"{table.Replace("\"", "\"\"", StringComparison.Ordinal)}\";";
            count += Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        }
        return count;
    }

    [Fact]
    public async Task Onnx_runtime_telemetry_is_off_and_queues_nothing()
    {
        var before = CountTelemetryEvents();
        _ = Analyzer;
        Assert.Equal("1", OnnxTelemetry.NativeValue()); // vue par le code natif, pas seulement par .NET
        await Analyzer.AnalyzeAsync(Asset("astronaut.jpg"), TestContext.Current.CancellationToken);
        Assert.Equal(before, CountTelemetryEvents());
    }

    [Fact]
    public void Clustering_groups_unnamed_faces_and_suggests_named_people_unless_rejected()
    {
        var a = Vector((0, 1));
        var a2 = Vector((0, 1), (1, 0.3f));
        var b = Vector((2, 1));
        var b2 = Vector((2, 1), (3, 0.2f));
        var faces = new List<FaceRow>
        {
            Face(1, a), Face(2, a2), Face(3, b), Face(4, b2), Face(5, Vector((5, 1))),
            Face(6, b, ignored: true),
            Face(7, Vector((0, 1), (4, 0.1f)), person: 100), // Marie
        };

        var clusters = FaceClustering.Cluster(faces);
        Assert.Equal(2, clusters.Count);
        Assert.All(clusters, c => Assert.Equal(2, c.Faces.Count));
        Assert.DoesNotContain(clusters.SelectMany(c => c.Faces), f => f.Id is 5 or 6 or 7);

        var suggestions = FaceClustering.Suggest(faces, new HashSet<(long, long)>(), cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal([1, 2], suggestions.Select(s => s.Face.Id).Order());
        Assert.All(suggestions, s => Assert.Equal(100, s.PersonId));
        Assert.Equal(1, suggestions[0].Face.Id); // le plus ressemblant d'abord

        // « Ce n'est pas Marie » : plus proposé.
        Assert.Equal([2], FaceClustering.Suggest(faces, new HashSet<(long, long)> { (1, 100) }, cancellationToken: TestContext.Current.CancellationToken).Select(s => s.Face.Id));
        Assert.Empty(FaceClustering.Suggest([Face(1, a)], new HashSet<(long, long)>(), cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Person_names_are_found_in_a_natural_language_query()
    {
        var persons = new List<Person> { new(1, "Marie", 3, 3), new(2, "Marie-Claire", 1, 1), new(3, "Élodie Durand", 2, 2), new(4, "Al", 1, 1) };

        var only = PersonQuery.Find("Photos de Marie", persons);
        Assert.Equal(["Marie"], only.Persons.Select(p => p.Name));
        Assert.True(only.OnlyNames);

        var place = PersonQuery.Find("marie-claire à la plage", persons);
        Assert.Equal(["Marie-Claire"], place.Persons.Select(p => p.Name));
        Assert.Equal("à la plage", place.Remaining);
        Assert.False(place.OnlyNames);

        var two = PersonQuery.Find("elodie durand et Marie au restaurant", persons);
        Assert.Equal(["Élodie Durand", "Marie"], two.Persons.Select(p => p.Name));
        Assert.Contains("restaurant", two.Remaining);

        Assert.Empty(PersonQuery.Find("un cheval dans un pré", persons).Persons); // « Al » n'est pas dans « cheval »
        Assert.Empty(PersonQuery.Find("Marielle", persons).Persons);
    }

    private static DetectedFace Detected(float x, float[] embedding) => new(x, 0.2f, 0.2f, 0.3f, 0.9f, embedding, [1, 2, 3]);

    [Fact]
    public void People_are_named_merged_rejected_forgotten_and_found_by_the_keyword_search()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        db.UpsertPhoto(new Models.PhotoRecord { Path = "/p/plage.jpg", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        db.UpsertPhoto(new Models.PhotoRecord { Path = "/p/rue.jpg", Sha256 = "b", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        var beach = db.GetByPath("/p/plage.jpg")!.Id;
        var street = db.GetByPath("/p/rue.jpg")!.Id;
        Assert.Equal([beach, street], db.IdsWithoutFaceAnalysis());

        db.ReplaceFaces(beach, [Detected(0.1f, Vector((0, 1))), Detected(0.6f, Vector((1, 1)))]);
        db.ReplaceFaces(street, []);
        Assert.True(db.HasFaceAnalysis(street)); // examinée, sans visage
        Assert.Empty(db.IdsWithoutFaceAnalysis());
        var faces = db.GetFacesOfPhoto(beach);
        Assert.Equal(2, faces.Count);
        Assert.Equal([1, 2, 3], db.GetFaceCrop(faces[0].Id));
        Assert.Equal(Vector((0, 1)), faces[0].Embedding);

        var marie = db.GetOrCreatePerson("Élodie");
        Assert.Equal(marie, db.GetOrCreatePerson(" élodie ")); // même personne, casse ignorée
        db.AssignFaces([faces[0].Id], marie);
        Assert.Equal(["Élodie"], db.GetPersonNamesOfPhoto(beach));
        Assert.Equal([beach], db.PhotoIdsOfPerson(marie));
        Assert.Equal(1, db.GetPersons().Single().PhotoCount);

        // Recherche classique par le nom (accents et casse ignorés), seule ou avec un autre mot.
        Assert.Equal([beach], db.Search("elodie").Select(p => p.Id));
        Assert.Equal([beach], db.Search("Élo plage").Select(p => p.Id));
        Assert.Empty(db.Search("elodie rue"));

        // Réanalyse de la photo (fichier modifié) : le visage au même endroit garde son nom.
        db.ReplaceFaces(beach, [Detected(0.11f, Vector((0, 1), (2, 0.1f))), Detected(0.6f, Vector((1, 1)))]);
        Assert.Equal(["Élodie"], db.GetPersonNamesOfPhoto(beach));

        // Renommer vers un nom existant : fusion.
        var paul = db.GetOrCreatePerson("Paul");
        var second = db.GetFacesOfPhoto(beach).Single(f => f.PersonId is null);
        db.AssignFaces([second.Id], paul);
        Assert.Equal(marie, db.RenamePerson(paul, "ÉLODIE"));
        Assert.Single(db.GetPersons());
        Assert.Equal(2, db.GetPersons()[0].FaceCount);

        // « Ce n'est pas elle » : le visage perd le nom et le refus est gardé.
        db.RejectFace(second.Id, marie);
        Assert.Contains((second.Id, marie), db.GetFaceRejections());
        Assert.Equal(1, db.GetPersons()[0].FaceCount);
        db.IgnoreFaces([second.Id]);
        Assert.True(db.GetFacesOfPhoto(beach).Single(f => f.Id == second.Id).Ignored);

        // Oublier la personne : les visages et la photo restent.
        db.DeletePerson(marie);
        Assert.Empty(db.GetPersons());
        Assert.Equal(2, db.GetFacesOfPhoto(beach).Count);
        Assert.NotNull(db.GetById(beach));

        // Retirer la photo de l'index efface ses visages.
        db.DeletePhotos([beach]);
        Assert.Empty(db.GetFaces());
        Assert.Throws<ArgumentException>(() => db.GetOrCreatePerson("  "));
    }

    [Fact]
    public async Task Indexing_finds_faces_when_asked()
    {
        using var tmp = new TempFolder();
        var folder = Path.Combine(tmp.Path, "photos");
        Directory.CreateDirectory(folder);
        File.Copy(Asset("astronaut.jpg"), Path.Combine(folder, "astronaute.jpg"));
        FlippedCopy(tmp, "astronaute-retournee.jpg");
        File.Copy(Asset("cameraman.jpg"), Path.Combine(folder, "cameraman.jpg"));
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var ct = TestContext.Current.CancellationToken;

        await new IndexingPipeline(db, new PhotoScanner(), new PhotoMetadataReader(), new MagickImagePreparer(), null,
            new VisionSettings(), null) { FaceDetector = Analyzer }.RunAsync(folder, null, ct);

        Assert.Empty(db.IdsWithoutFaceAnalysis());
        Assert.Equal(3, db.GetFaces().Count);
        var cluster = Assert.Single(FaceClustering.Cluster(db.GetFaces()));
        Assert.Equal(["astronaute-retournee.jpg", "astronaute.jpg"],
            cluster.Faces.Select(f => Path.GetFileName(db.GetById(f.PhotoId)!.Path)).Order());
    }
}
