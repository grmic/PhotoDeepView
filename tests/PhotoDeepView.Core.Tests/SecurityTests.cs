using System.Runtime.CompilerServices;
using System.Text;
using ImageMagick;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Platform;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>Comme l'application : les règles d'ImageMagick avant toute lecture d'image.</summary>
internal static class MagickSecurityForTests
{
#pragma warning disable CA2255 // initialiseur de module voulu : ImageMagick ne lit ses règles qu'à son démarrage
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Apply() => MagickSecurity.Apply();
}

/// <summary>Correctifs de l'audit de sécurité (1.9.2).</summary>
public class SecurityTests
{
    private const string SvgIncludingAnotherFile =
        "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='50' height='50'>"
        + "<image xlink:href='{0}' width='50' height='50'/></svg>";

    [Fact]
    public async Task A_jpg_that_is_really_an_svg_is_refused()
    {
        using var tmp = new TempFolder();
        using (var red = new MagickImage(MagickColors.Red, 50, 50) { Format = MagickFormat.Png })
        {
            tmp.File("private.png", red.ToByteArray());
        }
        var fake = tmp.File("vacances.jpg", Encoding.UTF8.GetBytes(string.Format(SvgIncludingAnotherFile, Path.Combine(tmp.Path, "private.png"))));

        await Assert.ThrowsAnyAsync<MagickException>(() => new MagickImagePreparer().PrepareAsync(fake, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_policy_refuses_formats_that_are_not_photos_even_when_guessed_from_the_content()
    {
        var svg = Encoding.UTF8.GetBytes(string.Format(SvgIncludingAnotherFile, "/nothing.png"));
        Assert.ThrowsAny<MagickException>(() => new MagickImage(svg));
        Assert.ThrowsAny<MagickException>(() => new MagickImage(Encoding.UTF8.GetBytes("%!PS-Adobe-3.0\n%%EOF\n")));
    }

    [Fact]
    public void Images_larger_than_the_limit_are_refused()
    {
        Assert.Equal(MagickSecurity.MaxSide, ResourceLimits.Width);
        Assert.ThrowsAny<MagickException>(() => new MagickImage(MagickColors.Red, (uint)MagickSecurity.MaxSide + 1, 1));
    }

    [Fact]
    public void Each_extension_has_its_own_decoder()
    {
        Assert.Equal(MagickFormat.Jpeg, MagickImagePreparer.FormatFor("a.JPG"));
        Assert.Equal(MagickFormat.Png, MagickImagePreparer.FormatFor("a.png"));
        Assert.Equal(MagickFormat.WebP, MagickImagePreparer.FormatFor("a.webp"));
        Assert.Equal(MagickFormat.Tiff, MagickImagePreparer.FormatFor("a.tif"));
        Assert.ThrowsAny<MagickException>(() => MagickImagePreparer.FormatFor("a.svg"));
    }

    private static long Add(PhotoDatabase db, string path, string? sha = null) =>
        db.UpsertPhoto(new PhotoRecord { Path = path, Sha256 = sha ?? SeriesAndTransferTests.Sha(path), SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });

    /// <summary>Archive d'une base préparée par <paramref name="prepare"/>, comme si elle venait d'un autre ordinateur.</summary>
    private static string Archive(TempFolder tmp, Action<PhotoDatabase> prepare, Action<SqliteConnection>? tamper = null)
    {
        var source = Path.Combine(tmp.Path, "source.db");
        using (var db = new PhotoDatabase(source)) prepare(db);
        if (tamper is not null)
        {
            using var c = new SqliteConnection($"Data Source={source};Pooling=False");
            c.Open();
            tamper(c);
        }
        SqliteConnection.ClearAllPools();
        var archive = Path.Combine(tmp.Path, "a" + DatabaseArchive.Extension);
        DatabaseArchive.Export(source, archive, [], "1.9.2");
        return archive;
    }

    private static void Run(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void An_archive_with_a_hidden_trigger_or_view_is_refused()
    {
        using var tmp = new TempFolder();
        var archive = Archive(tmp, db => Add(db, "/p/a.jpg"),
            c => Run(c, "CREATE TRIGGER efface AFTER UPDATE ON photos BEGIN DELETE FROM photos; END;"));
        var destination = Path.Combine(tmp.Path, "dest.db");

        var ex = Assert.Throws<InvalidDataException>(() => DatabaseArchive.Import(archive, destination, []));
        Assert.Contains("efface", ex.Message);
        Assert.False(File.Exists(destination));
    }

    [Fact]
    public void A_known_trigger_rewritten_in_the_archive_is_restored_to_the_original()
    {
        using var tmp = new TempFolder();
        var archive = Archive(tmp, db => Add(db, "/p/a.jpg"), c =>
        {
            Run(c, "DROP TRIGGER photos_au;");
            Run(c, "CREATE TRIGGER photos_au AFTER UPDATE ON photos BEGIN DELETE FROM photos; END;");
        });
        var destination = Path.Combine(tmp.Path, "dest.db");

        DatabaseArchive.Import(archive, destination, [new RootMapping("/p", "/q")]);

        using var db = new PhotoDatabase(destination);
        Assert.NotNull(db.GetByPath("/q/a.jpg"));
        Assert.Single(db.Search("a.jpg"));
    }

    [Fact]
    public void The_canonical_triggers_are_those_of_a_new_database()
    {
        using var tmp = new TempFolder();
        var path = Path.Combine(tmp.Path, "neuve.db");
        using (var db = new PhotoDatabase(path)) Add(db, "/p/a.jpg");
        using var c = new SqliteConnection($"Data Source={path};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'trigger';";
        using var r = cmd.ExecuteReader();
        var found = new Dictionary<string, string>();
        while (r.Read()) found[r.GetString(0)] = r.GetString(1);
        static string Norm(string sql) => string.Join(' ', sql.Replace("IF NOT EXISTS ", "").Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)).TrimEnd(';');
        Assert.Equal(PhotoDatabase.CanonicalTriggers.Keys.Order(), found.Keys.Order());
        foreach (var (name, sql) in PhotoDatabase.CanonicalTriggers) Assert.Equal(Norm(sql), Norm(found[name]));
    }

    [Fact]
    public void An_archive_with_a_forged_fingerprint_is_refused_and_never_used_as_a_file_name()
    {
        using var tmp = new TempFolder();
        var archive = Archive(tmp, db => Add(db, "/p/a.jpg", sha: "../../../evil"));
        var ex = Assert.Throws<InvalidDataException>(() => DatabaseArchive.Import(archive, Path.Combine(tmp.Path, "dest.db"), []));
        Assert.Contains("empreintes", ex.Message);

        var cache = new ThumbnailCache(Path.Combine(tmp.Path, "thumbs"));
        Assert.Throws<InvalidDataException>(() => cache.PathFor(new PhotoRecord { Path = "/p/a.jpg", Sha256 = "../../evil" }));
        Assert.True(ThumbnailCache.IsSha256(SeriesAndTransferTests.Sha("x")));
    }

    [Fact]
    public void Network_paths_are_only_imported_with_consent_and_never_contacted_before()
    {
        using var tmp = new TempFolder();
        var archive = Archive(tmp, db =>
        {
            Add(db, "\\\\nas-pirate\\partage\\a.jpg");
            Add(db, "/p/b.jpg");
        });
        var destination = Path.Combine(tmp.Path, "dest.db");

        var ex = Assert.Throws<NetworkPathsException>(() => DatabaseArchive.Import(archive, destination, []));
        Assert.Equal(["nas-pirate"], ex.Servers);
        Assert.False(File.Exists(destination));

        // Le dossier réseau remplacé par un dossier local : accepté sans rien demander.
        var local = DatabaseArchive.Import(archive, destination, [new RootMapping("\\\\nas-pirate\\partage", "/photos")]);
        Assert.Equal(2, local.Photos);

        // Ou accepté avec l'accord de l'utilisateur.
        File.Delete(destination);
        Assert.Equal(2, DatabaseArchive.Import(archive, Path.Combine(tmp.Path, "dest2.db"), [], allowNetworkPaths: true).Photos);
    }

    [Theory]
    [InlineData("\\\\nas\\photos\\a.jpg", true)]
    [InlineData("//nas/photos/a.jpg", true)]
    [InlineData("C:\\Photos\\a.jpg", false)]
    [InlineData("/Users/michel/a.jpg", false)]
    [InlineData("/Volumes/NAS/a.jpg", false)]
    public void Network_paths_are_recognised(string path, bool network)
    {
        Assert.Equal(network, PhotoDatabase.IsNetworkPath(path));
    }

    [Fact]
    public void Only_photos_are_opened_never_programs()
    {
        using var tmp = new TempFolder();
        var program = tmp.File("photo.jpg.exe");
        var error = FileLauncher.Open(program);
        Assert.NotNull(error);
        Assert.Contains("photo reconnue", error);
    }

    [Fact]
    public void Csv_cells_starting_with_a_tab_or_carriage_return_are_neutralised()
    {
        Assert.Equal("'\t=1+1", CsvExporter.Escape("\t=1+1"));
        Assert.StartsWith("\"'\r=1", CsvExporter.Escape("\r=1+1"));
    }

    [Fact]
    public void Http_clients_cap_the_size_of_answers()
    {
        using var http = HttpClients.Create(TimeSpan.FromSeconds(5));
        Assert.Equal(HttpClients.MaxResponseBytes, http.MaxResponseContentBufferSize);
    }
}
