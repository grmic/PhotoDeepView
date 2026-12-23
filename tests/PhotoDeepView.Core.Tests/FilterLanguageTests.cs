using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.7 : langage de filtres (« ? objectif:85mm et iso&gt;=3200 »), traduit, sûr et vérifié avant exécution.</summary>
public class FilterLanguageTests
{
    private static long Add(PhotoDatabase db, string path, string? description = null, DateTimeOffset? taken = null, string? camera = null) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = new string('b', 63) + (path.Length % 10), SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = description, TakenAt = taken, CameraModel = camera,
            Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });

    private static List<MetadataEntry> Exif(string make, string model, string lens, string focal, string fnumber, string iso, string exposure,
        int width, int height, string? rating = null) =>
    [
        new("Exif IFD0", "Make", make),
        new("Exif IFD0", "Model", model),
        new("Exif SubIFD", "Lens Model", lens),
        new("Exif SubIFD", "Focal Length", focal),
        new("Exif SubIFD", "F-Number", fnumber),
        new("Exif SubIFD", "ISO Speed Ratings", iso),
        new("Exif SubIFD", "Exposure Time", exposure),
        new("Exif SubIFD", "Exif Image Width", width + " pixels"),
        new("Exif SubIFD", "Exif Image Height", height + " pixels"),
        .. rating is null ? Array.Empty<MetadataEntry>() : [new MetadataEntry("XMP", "xmp:Rating", rating)],
    ];

    private sealed class Library : IDisposable
    {
        private readonly TempFolder _tmp = new();

        public Library()
        {
            Db = new PhotoDatabase(Path.Combine(_tmp.Path, "pdv.db"));
            A = Add(Db, "/photos/2026/mariage/A001.jpg", "Marie et Paul devant l'église au coucher de soleil",
                new DateTimeOffset(2026, 7, 4, 18, 0, 0, TimeSpan.Zero), "X-T5");
            Db.ReplaceMetadata(A, Exif("FUJIFILM", "X-T5", "XF56mmF1.2 R WR", "56 mm", "f/1.2", "400", "1/250 sec", 6000, 4000, "5"));
            B = Add(Db, "/photos/2024/nuit/B002.CR3", "Une rue la nuit", new DateTimeOffset(2024, 1, 10, 22, 0, 0, TimeSpan.Zero), "EOS R5");
            Db.ReplaceMetadata(B, Exif("Canon", "EOS R5", "RF85mm F1.2 L USM", "85 mm", "f/1.8", "6400", "1/30 sec", 4000, 6000, "3"));
            C = Add(Db, "/archives/C003.heic", null, null, "iPhone 15");
            Db.ReplaceMetadata(C, Exif("Apple", "iPhone 15", "iPhone 15 back camera", "6 mm", "f/1.6", "50", "1/1000 sec", 4000, 4000));
            var marie = Db.GetOrCreatePerson("Marie");
            Db.ReplaceFaces(A, [new Faces.DetectedFace(0.1f, 0.1f, 0.2f, 0.2f, 0.9f, new float[512], [])]);
            Db.AssignFaces([Db.GetFacesOfPhoto(A)[0].Id], marie);
        }

        public PhotoDatabase Db { get; }

        public long A { get; }

        public long B { get; }

        public long C { get; }

        public IReadOnlyList<long> Run(string query) => Db.RunFilter(FilterQuery.Parse(query)).Ids;

        public void Dispose()
        {
            Db.Dispose();
            _tmp.Dispose();
        }
    }

    [Fact]
    public void French_queries_find_the_right_photos()
    {
        using var _ = L.Use("fr");
        using var lib = new Library();
        Assert.Equal([lib.B], lib.Run("? objectif:85mm"));
        Assert.Equal([lib.B], lib.Run("? iso>=3200"));
        Assert.Equal([lib.A], lib.Run("? année=2026 et note>=4"));
        Assert.Equal([lib.A], lib.Run("? personne:marie"));
        Assert.Equal([lib.C, lib.B], lib.Run("? pas personne:*"));
        Assert.Equal([lib.B, lib.A], lib.Run("? appareil:\"eos r5\" ou (focale<60 et format:paysage)"));
        Assert.Equal([lib.C], lib.Run("? format:carré"));
        Assert.Equal([lib.A], lib.Run("? description~\"coucher de soleil\""));
        Assert.Equal([lib.A], lib.Run("? ouverture=f/1.2"));
        Assert.Equal([lib.C], lib.Run("? vitesse<1/500"));
        Assert.Equal([lib.B], lib.Run("? type:raw"));
        Assert.Equal([lib.C], lib.Run("? type=heic"));
        Assert.Equal([lib.B, lib.A], lib.Run("? emplacement:/photos"));
        Assert.Equal([lib.A], lib.Run("? nom:a001"));
        Assert.Equal([lib.A], lib.Run("? mois=juillet"));
        Assert.Equal([lib.A], lib.Run("? date=2026-07"));
        Assert.Equal([lib.B], lib.Run("? date<2025"));
        Assert.Equal([lib.A], lib.Run("? visages>=1"));
        Assert.Equal([lib.B, lib.A], lib.Run("? décrite:oui"));
        Assert.Equal([lib.C], lib.Run("? DÉCRITE = NON"));
        Assert.Equal([lib.B, lib.A, lib.C], lib.Run("? iso>0 tri:date+")); // sans date : à la fin
        Assert.Equal([lib.C, lib.A, lib.B], lib.Run("? tri:iso+"));
        Assert.Equal([lib.B, lib.A], lib.Run("? iso>=100 && iso!=50 || !gps:oui && iso>10000"));
        Assert.Equal([lib.C, lib.B], lib.Run("? état:disponible et pas année=2026"));
    }

    [Fact]
    public void English_words_work_in_every_language_and_queries_are_stored_neutral()
    {
        using var lib = new Library();
        using (L.Use("fr"))
        {
            Assert.Equal([lib.B], lib.Run("? lens:85mm and iso>=3200"));
            var q = FilterQuery.Parse("? personne:Marie et note>=4 tri:date- | au bord de l'eau");
            Assert.Equal("? person:Marie AND rating>=4 sort:date- | au bord de l'eau", q.ToNeutral());
            Assert.Equal("? personne:Marie et note>=4 tri:date- | au bord de l'eau", q.ToDisplay());
            Assert.Equal("au bord de l'eau", q.Text);
            Assert.Equal("? orientation:landscape AND NOT (iso>3200 OR type:raw)",
                FilterQuery.Neutralize("? format:paysage pas (iso>3200 ou type:raw)"));
        }
        using (L.Use("en"))
        {
            Assert.Equal("? person:Marie and rating>=4", FilterQuery.Localize("? person:Marie AND rating>=4"));
            Assert.Equal("? orientation:landscape and not (iso>3200 or type:raw)",
                FilterQuery.Localize("? orientation:landscape AND NOT (iso>3200 OR type:raw)"));
            Assert.Equal([lib.A], lib.Run("? person:marie"));
        }
        using (L.Use("fr"))
        {
            Assert.Equal("? personne:Marie et note>=4", FilterQuery.Localize("? person:Marie AND rating>=4"));
        }
    }

    [Fact]
    public void Each_language_has_unambiguous_words()
    {
        foreach (var (lang, words) in FilterVocabulary.Languages)
        {
            foreach (var table in new[] { words.Fields, words.Logic, words.Values })
            {
                var seen = new Dictionary<string, string>();
                foreach (var (id, list) in table)
                {
                    foreach (var w in list.Select(FilterVocabulary.Fold))
                    {
                        Assert.True(!seen.TryGetValue(w, out var other) || other == id, $"{lang}: « {w} » = {other} et {id}");
                        seen[w] = id;
                    }
                }
            }
            // Chaque champ a ses mots dans chaque langue.
            Assert.All(FilterField.All, f => Assert.True(words.Fields.ContainsKey(f.Id), $"{lang}: {f.Id}"));
        }
        // Un mot français ne doit pas désigner en anglais un autre champ (repli sur l'anglais).
        var en = FilterVocabulary.Languages["en"].Fields.SelectMany(kv => kv.Value.Select(w => (W: FilterVocabulary.Fold(w), kv.Key))).ToList();
        foreach (var (id, list) in FilterVocabulary.Languages["fr"].Fields)
        {
            foreach (var w in list.Select(FilterVocabulary.Fold))
            {
                Assert.All(en.Where(e => e.W == w), e => Assert.Equal(id, e.Key));
            }
        }
    }

    [Theory]
    [InlineData("? objectiv:85mm", 2)] // champ inconnu
    [InlineData("? iso>abc", 6)] // type vérifié
    [InlineData("? iso~3200", 5)] // opérateur interdit pour un nombre
    [InlineData("? objectif<85", 10)]
    [InlineData("? (iso>100", 2)]
    [InlineData("? iso>100)", 9)]
    [InlineData("? iso", 5)]
    [InlineData("? iso>", 6)]
    [InlineData("? note=7", 7)]
    [InlineData("? date=2026-13", 7)]
    [InlineData("? format:rond", 9)]
    [InlineData("? description:\"sans fin", 14)]
    [InlineData("? ()", 2)]
    [InlineData("?", 1)]
    [InlineData("? iso>100 et", 12)]
    [InlineData("? iso>100 ou tri:date-", 13)]
    [InlineData("? tri:objectif", 6)]
    public void Invalid_queries_are_refused_with_a_position(string query, int position)
    {
        using var _ = L.Use("fr");
        var ex = Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse(query));
        Assert.Equal(position, ex.Position);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Theory]
    [InlineData("'; DROP TABLE photos; --")]
    [InlineData("\" OR 1=1 --")]
    [InlineData("x') OR ('1'='1")]
    [InlineData("%_\\")]
    [InlineData("Robert'); DELETE FROM photos;--")]
    [InlineData("ATTACH DATABASE '/tmp/x.db' AS x")]
    [InlineData("\u202Eexe.jpg")]
    [InlineData("é\u0301t\u00e9 \uD83D\uDE00")]
    public void Hostile_values_stay_plain_values(string value)
    {
        using var _ = L.Use("fr");
        using var lib = new Library();
        foreach (var field in new[] { "description", "objectif", "personne", "motclé", "série", "catalogue", "emplacement", "nom", "appareil", "étiquette" })
        {
            foreach (var op in new[] { ":", "=", "~", "!=" })
            {
                var text = "? " + field + op + FilterQuery.Quote(value);
                var query = FilterQuery.Parse(text);
                var (where, parameters) = PhotoDatabase.CompileFilter(query);
                // La valeur n'apparaît jamais dans le SQL : seulement dans les paramètres.
                Assert.DoesNotContain(value, where, StringComparison.Ordinal);
                Assert.DoesNotContain("DROP", where, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("DELETE", where, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(parameters, p => Equals(p.Value, value));
                lib.Run(text); // s'exécute sans erreur
            }
        }
        Assert.Equal(3, lib.Db.CountSearch(""));
        Assert.Equal("Marie", lib.Db.GetPersons().Single().Name);
    }

    [Fact]
    public void Grammar_characters_cannot_escape_a_value()
    {
        using var _ = L.Use("fr");
        // Sans guillemets, la valeur s'arrête à l'espace : la suite doit être une condition valable.
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? description:x'; DROP TABLE photos; --"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? description:x) OR (1=1"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? iso>1; DROP TABLE photos"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? photos.id>0"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? sqlite_master:x"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? iso>1e400"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? iso>-1"));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? description:\"a\u0000b\""));
        // Une valeur entre guillemets avec un guillemet doublé reste une seule valeur.
        var q = FilterQuery.Parse("? description:\"il a dit \"\"bonjour\"\" (ou pas)\"");
        Assert.Equal("il a dit \"bonjour\" (ou pas)", ((FilterCondition)q.Root!).Value.Neutral);
        Assert.Equal(q.ToNeutral(), FilterQuery.Parse(q.ToNeutral()).ToNeutral());
    }

    [Fact]
    public void Limits_protect_against_huge_queries()
    {
        using var _ = L.Use("fr");
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? " + string.Join(" et ", Enumerable.Repeat("iso>1", 300))));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? " + string.Join(" et ", Enumerable.Repeat("iso>1", FilterQuery.MaxConditions + 1))));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? " + new string('(', 9) + "iso>1" + new string(')', 9)));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? description:\"" + new string('x', FilterQuery.MaxValueLength + 1) + "\""));
        Assert.Throws<FilterSyntaxException>(() => FilterQuery.Parse("? " + new string('(', 5000)));
        FilterQuery.Parse("? " + new string('(', 8) + "iso>1" + new string(')', 8));
        FilterQuery.Parse("? " + string.Join(" et ", Enumerable.Repeat("iso>1", FilterQuery.MaxConditions)));
    }

    [Fact]
    public void Filters_run_on_a_read_only_connection_with_a_time_limit()
    {
        using var _ = L.Use("fr");
        using var lib = new Library();
        // Une requête qui dure trop longtemps est arrêtée.
        const string slow = "id IN (WITH RECURSIVE c(x) AS (SELECT 1 UNION ALL SELECT x + 1 FROM c WHERE x < 1000000000) SELECT count(*) FROM c)";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<FilterTimeoutException>(() => lib.Db.ExecuteFilter(slow, [], "id", 10, TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10));
        // Même une condition qui tenterait d'écrire est refusée par la connexion en lecture seule.
        try
        {
            lib.Db.ExecuteFilter("1 = 1 LIMIT 1; DELETE FROM photos; SELECT id FROM photos WHERE 1 = 1", [], "id", 10,
                TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        catch (SqliteException)
        {
        }
        Assert.Equal(3, lib.Db.CountSearch(""));
        // La recherche ne garde rien ouvert en écriture : la base reste modifiable ensuite.
        Add(lib.Db, "/photos/new.jpg");
        Assert.Equal(4, lib.Db.CountSearch(""));
        var limited = lib.Db.RunFilter(FilterQuery.Parse("? iso>0"), limit: 2, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(limited.Truncated);
        Assert.Equal(2, limited.Ids.Count);
    }

    [Fact]
    public void The_text_after_the_bar_is_kept_for_the_usual_search()
    {
        var q = FilterQuery.Parse("? iso>100 || iso<50 | enfants \"qui\" jouent | encore");
        Assert.IsType<FilterOr>(q.Root);
        Assert.Equal("enfants \"qui\" jouent | encore", q.Text);
        Assert.True(FilterQuery.IsFilter("  ? iso>1"));
        Assert.False(FilterQuery.IsFilter("église ?"));
    }
}

public class FilterSuggesterTests
{
    private static IReadOnlyList<string> Texts(string input, Func<string, IReadOnlyList<string>>? values = null) =>
        FilterSuggester.Suggest(input, input.Length, values).Select(s => s.Apply(input)).ToList();

    [Fact]
    public void Fields_logic_words_and_values_are_suggested_in_the_interface_language()
    {
        using (L.Use("fr"))
        {
            Assert.Contains("? objectif:", Texts("? obj"));
            Assert.Contains("? iso>100 et ", Texts("? iso>100 e"));
            Assert.Contains("? format:paysage", Texts("? format:pay"));
            Assert.Contains("? décrite:oui", Texts("? décrite:"));
            Assert.Contains("? tri:date-", Texts("? tri:da"));
            Assert.Contains("? personne:\"Marie Curie\"", Texts("? personne:mar", id => id == "person" ? ["Marie Curie", "Paul"] : []));
            Assert.Contains("? (personne:Paul", Texts("? (personne:p", id => id == "person" ? ["Marie Curie", "Paul"] : []));
            Assert.Empty(Texts("? iso>100 | ob"));
            Assert.Empty(Texts("objectif"));
        }
        using (L.Use("en"))
        {
            Assert.Contains("? lens:", Texts("? le"));
            Assert.Contains("? orientation:landscape", Texts("? orientation:la"));
        }
    }

    [Theory]
    [InlineData("? (personne:Marie ou personne:Paul) et pas visages>2")]
    [InlineData("? année=2025")]
    [InlineData("? appareil:\"Z 8\" et (focale<35 ou orientation:paysage) tri:date-")]
    [InlineData("? catalogue:* et décrite:non")]
    [InlineData("? date>=2026-06 et date<=2026-08 et motclé:Italie et note>=3")]
    [InlineData("? décrite:non")]
    [InlineData("? emplacement~vacances et pas série:* tri:nom+")]
    [InlineData("? gps:non")]
    [InlineData("? iso>=6400")]
    [InlineData("? mois:décembre et description~\"neige\"")]
    [InlineData("? note>=4")]
    [InlineData("? objectif:85")]
    [InlineData("? objectif:85mm et iso>=3200")]
    [InlineData("? orientation:portrait et ratio:4:5 et note=5")]
    [InlineData("? ouverture<=1.8 et vitesse<=1/2000 tri:ouverture+")]
    [InlineData("? personne:Marie")]
    [InlineData("? personne:Marie et note>=4 pas motclé:mariage")]
    [InlineData("? type:raw")]
    [InlineData("? visages=0 tri:date-")]
    [InlineData("? visages>=1 et pas personne:*")]
    [InlineData("? état:horsligne et type:raw et année<2020")]
    [InlineData("? état:introuvable")]
    [InlineData("? appareil:\"Z 8\"")]
    [InlineData("? appareil:fujifilm")]
    [InlineData("? objectif:56mm")]
    [InlineData("? objectif:\"24-70\"")]
    [InlineData("? focale:85")]
    [InlineData("? focale>=200mm")]
    [InlineData("? focale35:50")]
    [InlineData("? ouverture:f/1.8")]
    [InlineData("? vitesse>=1s")]
    [InlineData("? note=0")]
    [InlineData("? étiquette:rouge")]
    [InlineData("? largeur>=6000")]
    [InlineData("? ratio:3:2")]
    [InlineData("? ratio:16:9")]
    [InlineData("? ratio:panoramique")]
    [InlineData("? date:2026-05")]
    [InlineData("? date>=2025-12-24")]
    [InlineData("? mois:juillet")]
    [InlineData("? mois>=6")]
    [InlineData("? motclé~ital")]
    [InlineData("? série:\"Expo 2026\"")]
    [InlineData("? catalogue:Mariages")]
    [InlineData("? emplacement:\"D:\\Photos\\2026\"")]
    [InlineData("? nom:DSCF")]
    [InlineData("? nom=IMG_0001.JPG")]
    [InlineData("? description~\"chapeau de paille\"")]
    [InlineData("? éléments:vélo")]
    [InlineData("? corrigée:oui")]
    [InlineData("? personne~mar")]
    [InlineData("? année=2026 et personne:Léa | enfants qui jouent sur la plage")]
    [InlineData("? type!=raw")]
    [InlineData("? nom:\"photo \"\"finale\"\"\"")]
    [InlineData("? annee=2026")]
    [InlineData("? appareil:xt5")]
    [InlineData("? modèle:qwen")]
    [InlineData("? proposition:oui")]
    [InlineData("? modèle!=\"gemma-3-27b\"")]
    [InlineData("? modèle:llava et note>=4")]
    [InlineData("? nature:photo")]
    [InlineData("? pas nature:photo")]
    [InlineData("? (nature:ia ou nature:illustration) et pas type:raw")]
    public void Guide_examples_are_valid(string query)
    {
        using var _ = L.Use("fr");
        var parsed = FilterQuery.Parse(query);
        Assert.NotNull(parsed);
        PhotoDatabase.CompileFilter(parsed);
    }

    [Theory]
    [InlineData("? rating>=4")]
    [InlineData("? person:Marie")]
    [InlineData("? lens:85")]
    [InlineData("? iso>=6400")]
    [InlineData("? year=2025")]
    [InlineData("? type:raw")]
    [InlineData("? described:no")]
    [InlineData("? gps:no")]
    [InlineData("? state:missing")]
    [InlineData("? faces=0 sort:date-")]
    [InlineData("? lens:85mm and iso>=3200")]
    [InlineData("? person:Marie and rating>=4 not keyword:wedding")]
    [InlineData("? camera:\"Z 8\" and (focal<35 or orientation:landscape) sort:date-")]
    [InlineData("? faces>=1 and not person:*")]
    [InlineData("? date>=2026-06 and date<=2026-08 and keyword:Italy and rating>=3")]
    [InlineData("? (person:Marie or person:Paul) and not faces>2")]
    [InlineData("? state:offline and type:raw and year<2020")]
    [InlineData("? folder~holidays and not series:* sort:name+")]
    [InlineData("? catalog:* and described:no")]
    [InlineData("? orientation:portrait and ratio:4:5 and rating=5")]
    [InlineData("? month:december and description~\"snow\"")]
    [InlineData("? aperture<=1.8 and shutter<=1/2000 sort:aperture+")]
    [InlineData("? person:Marie and rating>=4")]
    [InlineData("? year=2026 and person:Léa | children playing on the beach")]
    [InlineData("? iso:3200")]
    [InlineData("? person=Marie")]
    [InlineData("? year=2026")]
    [InlineData("? type!=raw")]
    [InlineData("? focal<35")]
    [InlineData("? date>=2026-05")]
    [InlineData("? description~\"sunset\"")]
    [InlineData("? camera:\"Z 8\"")]
    [InlineData("? camera:fujifilm")]
    [InlineData("? lens:56mm")]
    [InlineData("? lens:\"24-70\"")]
    [InlineData("? focal:85")]
    [InlineData("? focal>=200mm")]
    [InlineData("? focal35:50")]
    [InlineData("? aperture<=2.8")]
    [InlineData("? aperture:f/1.8")]
    [InlineData("? iso>=3200")]
    [InlineData("? iso:100")]
    [InlineData("? shutter<=1/1000")]
    [InlineData("? shutter>=1s")]
    [InlineData("? rating=0")]
    [InlineData("? label:red")]
    [InlineData("? width>=6000")]
    [InlineData("? orientation:portrait")]
    [InlineData("? ratio:3:2")]
    [InlineData("? ratio:16:9")]
    [InlineData("? ratio:panorama")]
    [InlineData("? date:2026-05")]
    [InlineData("? date>=2025-12-24")]
    [InlineData("? year<2020")]
    [InlineData("? month:july")]
    [InlineData("? month>=6")]
    [InlineData("? person:*")]
    [InlineData("? faces>=3")]
    [InlineData("? faces=0")]
    [InlineData("? keyword:Travel")]
    [InlineData("? keyword~ital")]
    [InlineData("? series:\"Expo 2026\"")]
    [InlineData("? catalog:Weddings")]
    [InlineData("? catalog:*")]
    [InlineData("? folder:\"D:\\Photos\\2026\"")]
    [InlineData("? folder~holidays")]
    [InlineData("? name:DSCF")]
    [InlineData("? name=IMG_0001.JPG")]
    [InlineData("? state:offline")]
    [InlineData("? description~\"straw hat\"")]
    [InlineData("? elements:bicycle")]
    [InlineData("? edited:yes")]
    [InlineData("? YEAR=2026")]
    [InlineData("? camera:x-t5")]
    [InlineData("? camera:X-T5")]
    [InlineData("? name:\"photo \"\"final\"\"\"")]
    [InlineData("? name:\"'; DROP TABLE photos; --\"")]
    [InlineData("? person:\"Anne-Marie Dupont\"")]
    [InlineData("? not keyword:*")]
    [InlineData("? model:qwen")]
    [InlineData("? proposal:yes")]
    [InlineData("? model!=\"gemma-3-27b\"")]
    [InlineData("? model:llava and rating>=4")]
    [InlineData("? nature:photo")]
    [InlineData("? not nature:photo")]
    [InlineData("? (nature:ai or nature:illustration) and not type:raw")]
    public void Guide_examples_are_valid_in_english(string query)
    {
        using var _ = L.Use("en");
        var parsed = FilterQuery.Parse(query);
        Assert.NotNull(parsed);
        PhotoDatabase.CompileFilter(parsed);
    }
}
