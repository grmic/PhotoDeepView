using System.IO.Compression;
using System.Text;
using ImageMagick;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Sales;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>2.9 : archive à partager, anonymisée et chiffrée, avec aperçus.</summary>
public class Version29Tests
{
    private const string Password = "correct horse battery";

    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Assets", name);

    private static string Sha(int n) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData([(byte)n]));

    // ---------- Chiffrement ----------

    [Fact]
    public void Encryption_round_trips_and_refuses_wrong_passwords_and_tampering()
    {
        using var tmp = new TempFolder();
        var plain = Path.Combine(tmp.Path, "plain.bin");
        var data = new byte[ArchiveCrypto.ChunkSize * 2 + 12345];
        new Random(4).NextBytes(data);
        File.WriteAllBytes(plain, data);
        var enc = Path.Combine(tmp.Path, "enc.bin");
        ArchiveCrypto.Encrypt(plain, enc, Password, iterations: 100_000);
        Assert.True(ArchiveCrypto.IsEncrypted(enc));
        Assert.False(ArchiveCrypto.IsEncrypted(plain));
        Assert.DoesNotContain(Encoding.ASCII.GetString(data, 0, 64), Encoding.ASCII.GetString(File.ReadAllBytes(enc)), StringComparison.Ordinal);

        var back = Path.Combine(tmp.Path, "back.bin");
        ArchiveCrypto.Decrypt(enc, back, Password);
        Assert.Equal(data, File.ReadAllBytes(back));

        // Mauvais mot de passe : rien n'est écrit.
        var wrong = Path.Combine(tmp.Path, "wrong.bin");
        Assert.Throws<WrongPasswordException>(() => ArchiveCrypto.Decrypt(enc, wrong, "pas le bon mot de passe"));
        Assert.False(File.Exists(wrong));

        // Un octet modifié, ou le dernier bloc retiré : refusé.
        var bytes = File.ReadAllBytes(enc);
        bytes[^100] ^= 1;
        File.WriteAllBytes(Path.Combine(tmp.Path, "tampered.bin"), bytes);
        Assert.Throws<WrongPasswordException>(() => ArchiveCrypto.Decrypt(Path.Combine(tmp.Path, "tampered.bin"), Path.Combine(tmp.Path, "t.out"), Password));
        var full = File.ReadAllBytes(enc);
        var truncated = full[..(full.Length - (12345 + 16 + 4))];
        File.WriteAllBytes(Path.Combine(tmp.Path, "truncated.bin"), truncated);
        Assert.Throws<WrongPasswordException>(() => ArchiveCrypto.Decrypt(Path.Combine(tmp.Path, "truncated.bin"), Path.Combine(tmp.Path, "tr.out"), Password));
        Assert.False(File.Exists(Path.Combine(tmp.Path, "tr.out")));

        // Mot de passe trop court refusé.
        Assert.Throws<ArgumentException>(() => ArchiveCrypto.Encrypt(plain, Path.Combine(tmp.Path, "weak.bin"), "1234"));
    }

    // ---------- Anonymisation ----------

    private static (string Db, long Marie, long Other, byte[] Jpeg) BuildLibrary(string folder)
    {
        var dbPath = Path.Combine(folder, "Bibliotheque-de-Michel.db");
        // Image source avec des métadonnées personnelles : elles ne doivent pas se retrouver dans l'aperçu.
        using var image = new MagickImage(Asset("astronaut.jpg"));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Artist, "Michel Secret");
        exif.SetValue(ExifTag.SerialNumber, "SN-998877");
        image.SetProfile(exif);
        var jpeg = image.ToByteArray(MagickFormat.Jpeg);

        using var db = new PhotoDatabase(dbPath);
        var root = "/Users/michel/Photos";
        var marie = db.UpsertPhoto(new PhotoRecord
        {
            Path = root + "/2024/Mariage Marie Dupont/IMG_0001.jpg", Sha256 = Sha(1), SizeBytes = 10, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = "Marie Dupont sourit à côté de Paul. Marie porte une robe blanche.", Status = PhotoStatus.Described,
            Latitude = 46.2044, Longitude = 6.1432,
        });
        var other = db.UpsertPhoto(new PhotoRecord
        {
            Path = root + "/2025/Paysage.jpg", Sha256 = Sha(2), SizeBytes = 10, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = "Un lac de montagne.", Status = PhotoStatus.Described,
        });
        db.ReplaceMetadata(marie,
        [
            new MetadataEntry("GPS", "GPS Latitude", "46° 12' 15.84\""),
            new MetadataEntry("Exif SubIFD", "Body Serial Number", "SN-998877"),
            new MetadataEntry("Exif IFD0", "Artist", "Michel Secret"),
            new MetadataEntry("IPTC", "City", "Genève-Plainpalais"),
            new MetadataEntry("Exif SubIFD", "ISO Speed Ratings", "400"),
        ]);
        db.ReplaceFaces(marie, [new DetectedFace(0.1f, 0.1f, 0.2f, 0.2f, 0.99f, Enumerable.Repeat(0.5f, 512).ToArray(), [1, 2, 3])]);
        var person = db.GetOrCreatePerson("Marie Dupont");
        db.AssignFaces(db.GetFacesOfPhoto(marie).Select(f => f.Id), person);
        db.AddKeywordToPhotos(db.CreateKeyword("Marie Dupont"), [marie]);
        db.ReplaceLightroomRefs(marie, [new LightroomReference("/Users/michel/Lightroom/Catalogue de Michel.lrcat", root + "/2024/Mariage Marie Dupont/IMG_0001.jpg", 7)]);
        db.SavePrintRecord(new PrintRecord { PhotoId = marie, Kind = PrintKind.Sale, Format = "30 × 40", Price = 450m, Client = "Jean Acheteur", Place = "Galerie Lumière" });
        db.AddExclusions(["/Users/michel/Photos/Prive"]);
        db.AddModelTiming("http://192.168.1.77:1234", "qwen", PhotoDatabase.TimingDescription, 3.2, true);
        db.SaveQuery("Photos de Marie", "? personne:\"Marie Dupont\" et emplacement:\"/Users/michel/Photos/2024\"");
        db.MoveToTrash([db.UpsertPhoto(new PhotoRecord { Path = root + "/Prive/secret.jpg", Sha256 = Sha(3), SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, Description = "Document secret de Michel" })]);
        return (dbPath, marie, other, jpeg);
    }

    [Fact]
    public async Task Anonymized_encrypted_archive_leaks_nothing_and_opens_elsewhere_with_previews()
    {
        using var _ = L.Use("fr");
        using var tmp = new TempFolder();
        var (dbPath, marie, _, jpeg) = BuildLibrary(tmp.Path);
        var archive = Path.Combine(tmp.Path, "partage.pdvarchive");
        var manifest = await DatabaseArchive.ExportSharedAsync(dbPath, archive, ["/Users/michel/Photos"], "2.9.0",
            new ShareOptions { Password = Password, PreviewSize = 256 }, (_, _) => Task.FromResult<byte[]?>(jpeg),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(2, manifest.Photos);
        Assert.Equal(2, manifest.Previews);
        Assert.Equal("PhotoDeepView.db", manifest.DatabaseName);
        Assert.NotEmpty(manifest.Anonymized);
        Assert.True(ArchiveCrypto.IsEncrypted(archive));
        Assert.Throws<InvalidDataException>(() => DatabaseArchive.ReadManifest(archive)); // illisible sans mot de passe

        // La base ouverte n'a pas changé.
        using (var original = new PhotoDatabase(dbPath))
        {
            Assert.Equal("Marie Dupont", original.GetPersons().Single().Name);
            Assert.StartsWith("/Users/michel", original.GetById(marie)!.Path, StringComparison.Ordinal);
        }

        var zip = Path.Combine(tmp.Path, "dechiffree.zip");
        ArchiveCrypto.Decrypt(archive, zip, Password);
        var extracted = Path.Combine(tmp.Path, "extrait");
        ZipFile.ExtractToDirectory(zip, extracted);

        // Aucun nom, chemin, lieu, numéro de série, acheteur ni adresse de serveur dans les octets de la base ou des aperçus.
        var everything = string.Concat(Directory.GetFiles(extracted, "*", SearchOption.AllDirectories)
            .Select(f => Encoding.Latin1.GetString(File.ReadAllBytes(f)) + Encoding.UTF8.GetString(File.ReadAllBytes(f))));
        foreach (var secret in new[] { "Marie", "Dupont", "michel", "Michel", "SN-998877", "Genève", "Plainpalais", "46.2044", "46° 12", "Jean Acheteur", "Galerie", "192.168.1.77", "secret", "Prive" })
        {
            Assert.DoesNotContain(secret, everything, StringComparison.Ordinal);
        }

        // Importée ailleurs : pseudonymes, chemins neutres, descriptions lisibles, aperçus disponibles.
        var imported = Path.Combine(tmp.Path, "ailleurs", "base.db");
        var result = DatabaseArchive.Import(zip, imported, []);
        Assert.Equal(2, result.Photos);
        var previews = Path.Combine(tmp.Path, "ailleurs", "previews");
        Assert.Equal(2, DatabaseArchive.ExtractPreviews(zip, previews, "-1600"));
        Assert.True(File.Exists(Path.Combine(previews, Sha(1) + "-1600.jpg")));
        using var other = new PhotoDatabase(imported);
        var photo = other.GetByPath(other.GetAllPaths().Single(p => p.Contains("IMG_0001", StringComparison.Ordinal)))!;
        Assert.StartsWith(PhotoDatabase.AnonymousRoot + "/Dossier 1/2024/", photo.Path, StringComparison.Ordinal);
        Assert.Equal("Personne 1 sourit à côté de Paul. Personne 1 porte une robe blanche.", photo.Description);
        Assert.Null(photo.Latitude);
        Assert.Equal("Personne 1", other.GetPersons().Single().Name);
        Assert.Empty(other.GetFaces().Single().Embedding);
        Assert.Contains(other.GetMetadata(photo.Id), m => m.Tag == "ISO Speed Ratings"); // le reste des métadonnées est gardé
        Assert.Equal("? person:\"Personne 1\" AND folder:\"/PhotoDeepView/Dossier 1/2024\"", other.GetSavedQueries().Single().Query);
        Assert.Equal(0, other.CountTrash());
    }

    [Fact]
    public async Task A_selection_can_be_shared_without_anonymization_or_password()
    {
        using var tmp = new TempFolder();
        var (dbPath, marie, other, _) = BuildLibrary(tmp.Path);
        var archive = Path.Combine(tmp.Path, "selection.pdvarchive");
        var manifest = await DatabaseArchive.ExportSharedAsync(dbPath, archive, ["/Users/michel/Photos"], "2.9.0",
            new ShareOptions { PhotoIds = [other], Anonymize = AnonymizeOptions.None, PreviewSize = 0 },
            (_, _) => Task.FromResult<byte[]?>(null), cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(ArchiveCrypto.IsEncrypted(archive));
        Assert.Equal((1, 0), (manifest.Photos, manifest.Previews));
        Assert.Empty(manifest.Anonymized);
        var imported = Path.Combine(tmp.Path, "copie.db");
        DatabaseArchive.Import(archive, imported, []);
        using var db = new PhotoDatabase(imported);
        Assert.Equal(["/Users/michel/Photos/2025/Paysage.jpg"], db.GetAllPaths());
        Assert.Empty(db.GetPersons()); // la personne n'apparaît plus sur aucune photo partagée
        Assert.Null(db.GetById(marie));
    }

    [Fact]
    public void Hostile_preview_entries_are_ignored_on_import()
    {
        using var tmp = new TempFolder();
        var (dbPath, _, _, jpeg) = BuildLibrary(tmp.Path);
        var plain = Path.Combine(tmp.Path, "plain.pdvarchive");
        DatabaseArchive.Export(dbPath, plain, [], "2.9.0");
        // Archive modifiée à la main : aperçus aux noms piégés, contenu non JPEG, manifeste qui en annonce.
        using (var zip = ZipFile.Open(plain, ZipArchiveMode.Update))
        {
            void Add(string name, byte[] bytes)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(bytes);
            }
            Add("previews/../../evil.jpg", jpeg);
            Add("previews/" + Sha(1).ToUpperInvariant() + ".jpg", jpeg);
            Add("previews/" + Sha(2) + ".jpg", Encoding.ASCII.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'/>"));
            Add("previews/" + Sha(1) + ".jpg", jpeg);
            var manifest = zip.GetEntry("manifest.json")!;
            string json;
            using (var r = new StreamReader(manifest.Open())) json = r.ReadToEnd();
            manifest.Delete();
            Add("manifest.json", Encoding.UTF8.GetBytes(json.Replace("\"previews\": 0", "\"previews\": 10", StringComparison.Ordinal)));
        }
        var target = Path.Combine(tmp.Path, "apercus");
        Assert.Equal(1, DatabaseArchive.ExtractPreviews(plain, target, "-1600"));
        Assert.Equal([Sha(1) + "-1600.jpg"], Directory.GetFiles(target).Select(Path.GetFileName));
        Assert.False(File.Exists(Path.Combine(tmp.Path, "evil.jpg")));
    }

    [Fact]
    public void Clean_previews_have_no_metadata()
    {
        using var image = new MagickImage(Asset("astronaut.jpg"));
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Artist, "Michel Secret");
        image.SetProfile(exif);
        var clean = DatabaseArchive.CleanPreview(image.ToByteArray(MagickFormat.Jpeg), 128)!;
        using var back = new MagickImage(clean);
        Assert.True(back.Width <= 128 && back.Height <= 128);
        Assert.Null(back.GetExifProfile());
        Assert.DoesNotContain("Michel", Encoding.Latin1.GetString(clean), StringComparison.Ordinal);
        Assert.Null(DatabaseArchive.CleanPreview(Encoding.ASCII.GetBytes("<svg/>"), 128));
    }
}
