using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Sales;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.6 : recherche avancée, états des fichiers et corbeille, travail humain, priorités de l'IA.</summary>
public class Version26Tests
{
    private static long Add(PhotoDatabase db, string path, string? description = null, long size = 1, string? sha = null,
        DateTimeOffset? taken = null, string? camera = null) =>
        db.UpsertPhoto(new PhotoRecord
        {
            Path = path, Sha256 = sha ?? new string('a', 63) + (path.Length % 10), SizeBytes = size, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = description, TakenAt = taken, CameraModel = camera,
            Status = description is null ? PhotoStatus.MetadataExtracted : PhotoStatus.Described,
        });

    private static List<MetadataEntry> Exif(string make, string model, string lens, string focal, string fnumber, string iso, string exposure,
        int width, int height, string orientation = "Top, left side (Horizontal / normal)") =>
    [
        new("Exif IFD0", "Make", make),
        new("Exif IFD0", "Model", model),
        new("Exif IFD0", "Orientation", orientation),
        new("Exif SubIFD", "Lens Model", lens),
        new("Exif SubIFD", "Focal Length", focal),
        new("Exif SubIFD", "F-Number", fnumber),
        new("Exif SubIFD", "ISO Speed Ratings", iso),
        new("Exif SubIFD", "Exposure Time", exposure),
        new("Exif SubIFD", "Exif Image Width", width + " pixels"),
        new("Exif SubIFD", "Exif Image Height", height + " pixels"),
    ];

    // ---------- D : recherche avancée ----------

    [Fact]
    public void Technical_values_are_read_from_the_metadata()
    {
        var info = TechnicalInfo.FromEntries(Exif("FUJIFILM", "X-T5", "XF56mmF1.2 R WR", "56 mm", "f/1.2", "400", "1/250 sec", 7728, 5152,
            "Right side, top (Rotate 90 CW)").Append(new MetadataEntry("XMP", "xmp:Rating", "4")).Append(new MetadataEntry("XMP", "xmp:Label", "Rouge")));
        Assert.Equal("FUJIFILM", info.Make);
        Assert.Equal("XF56mmF1.2 R WR", info.Lens);
        Assert.Equal(56, info.FocalMm);
        Assert.Equal(1.2, info.Aperture);
        Assert.Equal(400, info.Iso);
        Assert.Equal(0.004, info.ExposureSeconds!.Value, 6);
        Assert.Equal((5152, 7728), (info.Width, info.Height)); // tournée de 90° : verticale
        Assert.Equal(4, info.Rating);
        Assert.Equal("Rouge", info.Label);
        Assert.Equal(2.0, TechnicalInfo.Seconds("2 sec"));
        Assert.Equal("1/250 s", TechnicalInfo.FormatSeconds(0.004));
    }

    [Fact]
    public void Technical_criteria_are_taken_out_of_the_typed_query()
    {
        var (f, rest) = TechnicalFilter.Extract("portrait femme 85mm f/1.8 ISO 3200+ 1/1000 s format vertical 3:2");
        Assert.Equal("portrait femme", rest); // « portrait » seul reste un sujet
        Assert.Equal((84.5, 85.5), (f.FocalMin, f.FocalMax));
        Assert.Equal((1.75, 1.85), (f.ApertureMin, f.ApertureMax));
        Assert.Equal(3200, f.IsoMin);
        Assert.Null(f.IsoMax);
        Assert.Equal(0.001, f.ShutterMin);
        Assert.Equal(PhotoOrientation.Portrait, f.Orientation);
        Assert.Equal("3:2", f.Ratio);

        var (zoom, rest2) = TechnicalFilter.Extract("_DSF3548 24-70mm iso 100-400 30s");
        Assert.Equal("_DSF3548", rest2); // nom de fichier gardé
        Assert.Equal((23.5, 70.5), (zoom.FocalMin, zoom.FocalMax));
        Assert.Equal((100, 400), (zoom.IsoMin, zoom.IsoMax));
        Assert.Equal(30, zoom.ShutterMin);
        Assert.True(TechnicalFilter.Extract("DSCF2345 église").Filter.IsEmpty);
    }

    [Fact]
    public void Advanced_search_combines_text_and_technical_criteria()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Une église au soleil", taken: new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero), camera: "X-T5");
        db.ReplaceMetadata(a, Exif("FUJIFILM", "X-T5", "XF56mmF1.2 R WR", "56 mm", "f/1.2", "400", "1/250 sec", 6000, 4000));
        var b = Add(db, "/p/b.jpg", "Une église la nuit", taken: new DateTimeOffset(2024, 1, 1, 22, 0, 0, TimeSpan.Zero), camera: "EOS R5");
        db.ReplaceMetadata(b, Exif("Canon", "EOS R5", "RF24-70mm F2.8 L IS USM", "24 mm", "f/2.8", "6400", "1/30 sec", 4000, 6000));
        var c = Add(db, "/p/c.jpg", "Un carré", camera: "X-T5");
        db.ReplaceMetadata(c, Exif("FUJIFILM", "X-T5", "XF56mmF1.2 R WR", "56 mm", "f/8", "200", "2 sec", 3000, 3000));

        Assert.Equal([a], db.Search("église 56mm").Select(p => p.Id));
        Assert.Equal([b], db.Search("église ISO 3200+").Select(p => p.Id));
        Assert.Equal([b], db.Search("", tech: new TechnicalFilter { Camera = "canon r5" }).Select(p => p.Id));
        Assert.Equal([b], db.Search("", tech: new TechnicalFilter { Lens = "rf24-70" }).Select(p => p.Id));
        Assert.Equal([a], db.Search("", tech: new TechnicalFilter { DateFrom = new DateOnly(2026, 1, 1) }).Select(p => p.Id));
        Assert.Equal([b], db.Search("", tech: new TechnicalFilter { Orientation = PhotoOrientation.Portrait }).Select(p => p.Id));
        Assert.Equal([c], db.Search("", tech: new TechnicalFilter { Ratio = "1:1" }).Select(p => p.Id));
        Assert.Equal([b, a], db.Search("", tech: new TechnicalFilter { Ratio = "3:2" }).Select(p => p.Id));
        Assert.Equal([c], db.Search("", tech: new TechnicalFilter { ShutterMin = 1 }).Select(p => p.Id));
        Assert.Equal([a], db.Search("", tech: new TechnicalFilter { ApertureMax = 2 }).Select(p => p.Id));
        Assert.Equal(2, db.CountSearch("", tech: new TechnicalFilter { Camera = "x-t5" }));
        Assert.True(db.Matches(a, "église", tech: new TechnicalFilter { FocalMin = 50, FocalMax = 60 }));
        Assert.Equal(new HashSet<long> { a, c }, db.IdsMatching(new TechnicalFilter { Camera = "fuji" }).ToHashSet());
        Assert.Contains("FUJIFILM X-T5", db.GetCameraChoices());
        Assert.Equal("XF56mmF1.2 R WR", db.GetLensChoices()[0]);

        // Sans visage : seulement les photos où les visages ont été cherchés.
        Assert.Empty(db.Search("", tech: new TechnicalFilter { Faces = FacePresence.Without }));
        db.ReplaceFaces(c, []);
        Assert.Equal([c], db.Search("", tech: new TechnicalFilter { Faces = FacePresence.Without }).Select(p => p.Id));

        // Enregistré avec une collection.
        var filter = new TechnicalFilter { Camera = "x-t5", IsoMax = 400, Orientation = PhotoOrientation.Landscape };
        db.SaveCollection("Fuji", "église", false, 1, technical: filter);
        Assert.Equal(filter, db.GetCollections().Single().Technical);
        Assert.Equal("x-t5 · ≤ ISO 400 · horizontale", filter.Describe());
    }

    [Fact]
    public void Migration_to_26_fills_the_technical_values_from_the_stored_metadata()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "pdv.db");
        long a;
        using (var db = new PhotoDatabase(path))
        {
            a = Add(db, "/p/a.jpg", "photo");
            db.ReplaceMetadata(a, Exif("Canon", "EOS R5", "RF50mm F1.2", "50 mm", "f/1.2", "100", "1/500 sec", 6000, 4000));
        }
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                DROP TABLE photo_tech; DROP TABLE trash; DROP TABLE pending_faces;
                ALTER TABLE photos DROP COLUMN file_state; ALTER TABLE photos DROP COLUMN file_checked_utc; ALTER TABLE photos DROP COLUMN moved_to;
                ALTER TABLE collections DROP COLUMN tech_filter;
                PRAGMA user_version = 25;
                """;
            cmd.ExecuteNonQuery();
        }
        using (var db = new PhotoDatabase(path))
        {
            Assert.NotNull(db.BackupPath);
            Assert.Equal(50, db.GetTech(a).FocalMm);
            Assert.Equal([a], db.Search("50mm f/1.2").Select(p => p.Id));
        }
    }

    // ---------- B : états des fichiers et corbeille ----------

    [Fact]
    public void File_states_are_saved_with_the_moved_proposals()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var here = tmp.File("photos/a.jpg");
        var a = Add(db, here);
        var b = Add(db, Path.Combine(tmp.Path, "photos", "b.jpg"));
        var c = Add(db, Path.Combine(tmp.Path, "photos", "c.jpg"));
        var moved = tmp.File("ailleurs/c.jpg");
        var report = FileChecker.Check(db.GetFileRows(), cancellationToken: TestContext.Current.CancellationToken);
        db.SaveFileStates(report, [new MovedFile(c, Path.Combine(tmp.Path, "photos", "c.jpg"), moved)]);

        var counts = db.CountFileStates();
        Assert.Equal(1, counts[FileState.Online]);
        Assert.Equal(1, counts[FileState.Missing]);
        Assert.Equal(1, counts[FileState.Moved]);
        Assert.Equal([b], db.Search("", tech: new TechnicalFilter { FileState = FileState.Missing }).Select(p => p.Id));
        Assert.Equal(moved, db.GetMovedProposals().Single().NewPath);
        Assert.NotNull(db.LastFileCheck());

        Assert.True(db.RelinkPhoto(c, moved));
        Assert.Empty(db.GetMovedProposals());
        Assert.Equal(2, db.CountFileStates()[FileState.Online]);
        Assert.Equal("Déplacée", FileStates.Label(FileState.Moved));
        _ = a;
    }

    [Fact]
    public void Trash_keeps_the_whole_record_and_restores_it()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Un phare");
        db.ReplaceMetadata(a, Exif("Canon", "EOS R5", "RF50mm F1.2", "50 mm", "f/1.2", "100", "1/500 sec", 6000, 4000));
        db.UpdateByUser(a, "Le phare de Brest", null, "EOS R5", null, null, ColorMode.Color);
        db.AddAnnotation(a, "Lumière", "?", "Lumière du soir", "m");
        var keyword = db.CreateKeyword("Bretagne");
        db.AddKeywordToPhotos(keyword, [a]);
        var series = db.CreateSeries("Phares", [a]);
        db.SavePrintRecord(new PrintRecord { PhotoId = a, Kind = PrintKind.Sale, Format = "30 × 40", Price = 450m, Client = "M." });
        db.ReplaceFaces(a, [new Faces.DetectedFace(0.1f, 0.1f, 0.2f, 0.2f, 0.9f, new float[512], [1, 2])]);
        var person = db.GetOrCreatePerson("Élodie");
        db.AssignFaces([db.GetFacesOfPhoto(a).Single().Id], person);

        Assert.Equal(1, db.MoveToTrash([a], "test"));
        Assert.Null(db.GetById(a));
        Assert.Empty(db.Search("phare"));
        var entry = db.GetTrash().Single();
        Assert.Equal("a.jpg", entry.FileName);
        Assert.Equal(30, entry.DaysLeft(30, entry.DeletedUtc));

        var (outcome, id) = db.RestoreFromTrash(entry.Id);
        Assert.Equal(RestoreOutcome.Restored, outcome);
        Assert.Equal(a, id); // même identifiant : les liens restent valables
        var back = db.GetById(id)!;
        Assert.Equal("Le phare de Brest", back.Description);
        Assert.True(back.UserEdited);
        Assert.Single(db.GetAnnotations(id));
        Assert.Equal(["Bretagne"], db.GetKeywordNamesOfPhoto(id));
        Assert.Equal([id], db.GetSeriesPhotoIds(series));
        Assert.Equal(450m, db.GetPrintRecords(id).Single().Price);
        Assert.Equal(["Élodie"], db.GetPersonNamesOfPhoto(id));
        Assert.Equal(50, db.GetTech(id).FocalMm);
        Assert.Single(db.GetMetadata(id), m => m.Tag == "Lens Model");
        Assert.Equal([id], db.Search("brest").Select(p => p.Id)); // texte intégral rétabli
        Assert.Empty(db.GetTrash());
    }

    [Fact]
    public void Trash_restore_merges_into_a_reindexed_photo_and_purges_old_entries()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "Un phare");
        db.UpdateByUser(a, "Corrigée", null, null, null, null, ColorMode.Color);
        db.MoveToTrash([a]);
        var again = Add(db, "/p/a.jpg", "Nouvelle description de l'IA"); // réindexée entre-temps
        var (outcome, id) = db.RestoreFromTrash(db.GetTrash().Single().Id);
        Assert.Equal(RestoreOutcome.Merged, outcome);
        Assert.Equal(again, id);
        Assert.Equal("Corrigée", db.GetById(again)!.Description);

        var b = Add(db, "/p/b.jpg");
        db.MoveToTrash([b]);
        Assert.Equal(0, db.PurgeTrash(30));
        Assert.Equal(1, db.PurgeTrash(30, DateTimeOffset.UtcNow.AddDays(31)));
        Assert.Equal(0, db.CountTrash());
    }

    // ---------- F : travail humain ----------

    [Fact]
    public void Human_work_survives_a_full_rebuild_of_the_database()
    {
        using var tmp = new TempFolder();
        var sha = new string('b', 64);
        HumanWorkFile work;
        using (var db = new PhotoDatabase(Path.Combine(tmp.Path, "old.db")))
        {
            var a = Add(db, "/Volumes/Photos/a.jpg", "IA", sha: sha);
            Add(db, "/Volumes/Photos/sans-travail.jpg", "IA");
            db.UpdateByUser(a, "Description corrigée", null, null, null, null, ColorMode.BlackAndWhite);
            db.SetElementsByUser(a, Content.PhotoElements.Parse("Personnes : femme\nObjets : vélo"));
            db.AddAnnotation(a, "Note", "?", "Prise à Lausanne", null);
            var place = db.EnsureKeywordPath(["Lieux", "Suisse", "Lausanne"]);
            db.AddKeywordToPhotos(place, [a]);
            db.CreateSeries("Expo 2026", [a], "Galerie");
            db.SavePrintRecord(new PrintRecord { PhotoId = a, Kind = PrintKind.Print, Format = "A3" });
            db.SavePublishText(a, "caption", "fr", "Légende", null);
            db.SaveTranslation(a, "en", "Corrected text", "h", null, userEdited: true);
            db.ReplaceFaces(a, [new Faces.DetectedFace(0.4f, 0.2f, 0.2f, 0.3f, 0.9f, new float[512], [1])]);
            db.AssignFaces([db.GetFacesOfPhoto(a).Single().Id], db.GetOrCreatePerson("Élodie"));
            db.SaveCollection("Vélos", "vélo", false, 1);
            db.AddExclusions(["/Volumes/Photos/flou.jpg"]);
            work = db.ExportHumanWork();
        }
        Assert.Single(work.Photos);
        var json = work.ToJson();
        Assert.Contains("Élodie", json); // lisible, accents compris
        Assert.Contains("Description corrigée", json);
        Assert.DoesNotContain("\"IA\"", json); // les descriptions de l'IA n'y sont pas
        var parsed = HumanWorkFile.Parse(json);

        // Base reconstruite sur un autre ordinateur : autre chemin, même contenu.
        using var rebuilt = new PhotoDatabase(Path.Combine(tmp.Path, "new.db"));
        var id = Add(rebuilt, @"D:\Photos\a.jpg", "Nouvelle IA", sha: sha);
        var preview = rebuilt.PreviewHumanWork(parsed);
        Assert.Equal((1, 1, 0), (preview.Photos, preview.BySha256, preview.Unmatched.Count));
        var report = rebuilt.ApplyHumanWork(parsed);
        Assert.Equal(1, report.Applied);
        Assert.Equal(1, report.PendingFaces); // visages pas encore détectés : le nom attend

        var photo = rebuilt.GetById(id)!;
        Assert.Equal("Description corrigée", photo.Description);
        Assert.Equal(ColorMode.BlackAndWhite, photo.ColorMode);
        Assert.True(rebuilt.GetElements(id).UserEdited);
        Assert.Single(rebuilt.GetAnnotations(id));
        Assert.Equal(["Lieux › Suisse › Lausanne"], rebuilt.GetKeywordPathsOfPhoto(id));
        Assert.Equal([id], rebuilt.GetSeriesPhotoIds(rebuilt.FindSeries("Expo 2026")!.Id));
        Assert.Single(rebuilt.GetPrintRecords(id));
        Assert.Single(rebuilt.GetPublishTexts(id));
        Assert.True(rebuilt.GetTranslations(id).Single().UserEdited);
        Assert.Single(rebuilt.GetCollections());
        Assert.Single(rebuilt.GetExclusions());

        // Détection des visages plus tard : le nom en attente est posé sur le visage qui recouvre.
        rebuilt.ReplaceFaces(id, [new Faces.DetectedFace(0.41f, 0.21f, 0.2f, 0.3f, 0.9f, new float[512], [1])]);
        Assert.Equal(["Élodie"], rebuilt.GetPersonNamesOfPhoto(id));

        // Réappliquer deux fois ne duplique rien.
        rebuilt.ApplyHumanWork(parsed);
        Assert.Single(rebuilt.GetAnnotations(id));
        Assert.Single(rebuilt.GetPrintRecords(id));
        Assert.Single(rebuilt.GetSeriesPhotoIds(rebuilt.FindSeries("Expo 2026")!.Id));
    }

    [Fact]
    public void Human_work_does_not_overwrite_hand_edits_unless_asked()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var a = Add(db, "/p/a.jpg", "IA");
        db.UpdateByUser(a, "Version du fichier", null, null, null, null, ColorMode.Color);
        var work = db.ExportHumanWork();
        db.UpdateByUser(a, "Version plus récente", null, null, null, null, ColorMode.Color);

        Assert.Equal(1, db.PreviewHumanWork(work).Conflicts);
        db.ApplyHumanWork(work);
        Assert.Equal("Version plus récente", db.GetById(a)!.Description);
        db.ApplyHumanWork(work, replaceConflicts: true);
        Assert.Equal("Version du fichier", db.GetById(a)!.Description);

        // Fichier retouché (empreinte changée) : retrouvé par son chemin.
        var moved = work with { Photos = [work.Photos[0] with { Sha256 = new string('c', 64) }] };
        Assert.Equal(1, db.PreviewHumanWork(moved).ByPath);
        Assert.Throws<InvalidDataException>(() => HumanWorkFile.Parse("{\"format\":\"autre\"}"));
    }

    [Fact]
    public void Automatic_backup_writes_one_file_per_day_only_when_something_changed()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "Photos.db");
        using var db = new PhotoDatabase(path);
        var folder = HumanWorkBackup.DefaultFolder(path);
        Assert.EndsWith("Photos-travail-humain", folder);
        Assert.Null(HumanWorkBackup.Run(db, folder)); // rien encore

        var a = Add(db, "/p/a.jpg", "IA");
        db.UpdateByUser(a, "Corrigée", null, null, null, null, ColorMode.Color);
        var day1 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        Assert.NotNull(HumanWorkBackup.Run(db, folder, now: day1));
        Assert.Null(HumanWorkBackup.Run(db, folder, now: day1.AddDays(1))); // inchangé
        db.AddAnnotation(a, "t", "p", "c", null);
        for (var d = 1; d <= 4; d++)
        {
            db.AddAnnotation(a, "t" + d, "p", "c", null);
            HumanWorkBackup.Run(db, folder, keep: 3, now: day1.AddDays(d));
        }
        var files = HumanWorkBackup.List(folder);
        Assert.Equal(3, files.Count);
        Assert.Equal("travail-humain-2026-12-05.json", files[0].Name);
    }

    // ---------- Priorités de la description par l'IA ----------

    [Fact]
    public void Priority_queue_orders_pending_photos_by_rule_then_continues_or_stops()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var old = Add(db, "/p/2024/a.jpg", taken: new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero));
        var recent1 = Add(db, "/p/2026/b.jpg", taken: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var recent2 = Add(db, "/p/2026/c.raf", taken: new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        var starred = Add(db, "/q/d.jpg");
        db.ReplaceMetadata(starred, [new MetadataEntry("XMP", "xmp:Rating", "5")]);
        Add(db, "/q/e.jpg", "déjà décrite");

        var pending = db.GetPendingDescription();
        Assert.Equal(4, pending.Count);
        var queue = new PriorityQueue
        {
            Rules =
            [
                new PriorityRule { Name = "2026", Technical = new TechnicalFilter { DateFrom = new DateOnly(2026, 1, 1), DateTo = new DateOnly(2026, 12, 31) }, Order = PriorityOrder.NewestTaken },
                new PriorityRule { Name = "Étoiles", MinRating = 4 },
            ],
        };
        var plan = DescriptionPriority.Order(pending, queue, db.IdsMatching);
        Assert.Equal(["/p/2026/c.raf", "/p/2026/b.jpg", "/q/d.jpg", "/p/2024/a.jpg"], plan.Paths);
        Assert.Equal([2, 1], plan.PerRule);

        var stop = DescriptionPriority.Order(pending, queue with { StopAfterRules = true }, db.IdsMatching);
        Assert.Equal(3, stop.Paths.Count);
        Assert.Equal(1, stop.Others);

        Assert.Equal([recent2], db.IdsMatching(new PriorityRule { FileTypes = PriorityFileTypes.Raw }));
        Assert.Equal(new HashSet<long> { old, recent1, recent2 }, db.IdsMatching(new PriorityRule { Folders = ["/p"] }).ToHashSet());
        Assert.Equal([starred, old], DescriptionPriority.Order(pending,
            new PriorityQueue { Rules = [new PriorityRule { PhotoIds = [starred, old] }], StopAfterRules = true }, db.IdsMatching).Paths
            .Select(p => db.GetByPath(p)!.Id));
        Assert.Equal(PriorityFileTypes.Heic, PriorityRule.TypeOf("x.HEIC"));
    }
}
