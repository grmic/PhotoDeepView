using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Tests;

/// <summary>Interface en français et en anglais : chaque texte a sa traduction, avec les mêmes trous {0}, {1}…</summary>
public partial class LocalizationTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PhotoDeepView.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("dépôt introuvable");
    }

    [GeneratedRegex(@"L\.(?:T|F)\(""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Call();

    [GeneratedRegex(@"\{(\d+)(:[^}]*)?\}")]
    private static partial Regex Hole();

    private static string Unescape(string literal) =>
        Regex.Unescape(literal.Replace("\\\"", "\"", StringComparison.Ordinal));

    private static string Holes(string text) =>
        string.Join(",", Hole().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));

    [Fact]
    public void Every_text_in_the_code_has_an_english_translation_with_the_same_holes()
    {
        var root = Path.Combine(RepoRoot(), "src");
        var texts = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => Call().Matches(File.ReadAllText(f)).Select(m => Unescape(m.Groups[1].Value)))
            .Concat(ExportFields.All.Select(f => f.FrenchLabel)).Concat(ExportFields.Groups)
            .Distinct().ToList();
        Assert.True(texts.Count > 250);

        var missing = texts.Where(t => !English.Texts.ContainsKey(t)).ToList();
        Assert.Empty(missing);
        var holes = texts.Where(t => Holes(t) != Holes(English.Texts[t])).ToList();
        Assert.Empty(holes);
        Assert.All(English.Texts.Values, v => Assert.DoesNotContain("«", v));
    }

    [Fact]
    public void Resource_files_have_the_same_keys_and_holes_in_both_languages()
    {
        var folder = Path.Combine(RepoRoot(), "src", "PhotoDeepView.App", "Resources");
        static Dictionary<string, string> Read(string path) => XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string)d.Element("value")!);
        var french = Read(Path.Combine(folder, "Strings.resx"));
        var english = Read(Path.Combine(folder, "Strings.en.resx"));
        Assert.Equal(french.Keys.Order(), english.Keys.Order());
        Assert.DoesNotContain(french.Keys, k => Holes(french[k]) != Holes(english[k]));
        Assert.DoesNotContain(english, kv => kv.Value.Contains('é') || kv.Value.Contains('«'));
    }

    [Fact]
    public void Language_follows_the_system_unless_chosen()
    {
        Assert.Equal("fr", L.Resolve("", CultureInfo.GetCultureInfo("fr-CA")));
        Assert.Equal("en", L.Resolve("", CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("en", L.Resolve(null, CultureInfo.GetCultureInfo("de-DE"))); // autre langue : anglais
        Assert.Equal("fr", L.Resolve("fr", CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("en", L.Resolve("en", CultureInfo.GetCultureInfo("fr-FR")));
    }

    [Fact]
    public void Exports_use_the_interface_language()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(new Models.PhotoRecord
        {
            Path = "/p/beach.jpg", Sha256 = "x", SizeBytes = 2 * 1024 * 1024, ModifiedUtc = DateTimeOffset.UnixEpoch,
            Description = "Main subject: surfer\nA surfer on a wave.\nKeywords: surf, wave", ColorMode = Models.ColorMode.BlackAndWhite,
        });
        db.ReplaceLightroomRefs(id, [new Models.LightroomReference("/lr/a.lrcat", "/Volumes/X/beach.jpg", 1)]);

        using (L.Use("en"))
        {
            var items = ExportItem.Collect(db, [id]);
            using var stream = new MemoryStream();
            CsvExporter.Write(stream, items, ["name", "subject", "keywords", "description", "color", "size", "lr-match"], ',');
            var text = Encoding.UTF8.GetString(stream.ToArray()[3..]);
            Assert.StartsWith("File name,Main subject,Keywords,Description,Rendering,Size,Lightroom match\r\n", text);
            Assert.Contains("beach.jpg,surfer,\"surf, wave\",A surfer on a wave.,black and white,2.0 MB,same file", text);
            Assert.Equal("Colour", ColorMode.Color.ToFrench());
        }
        Assert.Equal("Couleur", ColorMode.Color.ToFrench()); // le reste du programme n'a pas changé de langue
        Assert.Equal(',', CsvExporter.SystemSeparator(CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal(';', CsvExporter.SystemSeparator(CultureInfo.GetCultureInfo("fr-FR")));
    }

    [Fact]
    public void Element_categories_are_shown_in_english_and_stored_in_french()
    {
        IReadOnlyList<ElementGroup> groups = [new("Corps", ["face", "hands"]), new("Nature et ciel", ["sky"])];
        using (L.Use("en"))
        {
            var shown = PhotoElements.FormatForDisplay(groups);
            Assert.Equal("Body: face, hands\nNature and sky: sky", shown);
            var parsed = PhotoElements.Parse(shown + "\nfeet");
            Assert.Equal(["Corps", "Nature et ciel", "Autres"], parsed.Select(g => g.Category));
        }
        Assert.Equal("Corps : face, hands\nNature et ciel : sky", PhotoElements.FormatForDisplay(groups));
        Assert.Equal(PhotoElements.Format(groups), PhotoElements.FormatForDisplay(groups));
    }
}
