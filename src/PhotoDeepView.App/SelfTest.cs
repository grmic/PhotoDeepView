using ImageMagick;
using PhotoDeepView.Core.Export;
using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App;

/// <summary>
/// « PhotoDeepView --self-test &lt;rapport&gt; » : vérifie, sans fenêtre, que la version compilée trouve toutes ses
/// bibliothèques natives (SQLite, Magick.NET, QuestPDF, ONNX Runtime et modèles de visages). Utilisé par la
/// publication automatique avant de mettre un exécutable en ligne. Rien n'est écrit hors d'un dossier temporaire.
/// </summary>
internal static class SelfTest
{
    public static int Run(string? reportPath)
    {
        var lines = new List<string>();
        var ok = true;
        var work = Path.Combine(Path.GetTempPath(), "pdv-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        void Check(string name, Action action)
        {
            try
            {
                action();
                lines.Add("OK    " + name);
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add($"ÉCHEC {name} : {ex.GetType().Name} {ex.Message}");
            }
        }

        var photo = Path.Combine(work, "test.jpg");
        Check("Magick.NET", () =>
        {
            using var image = new MagickImage(MagickColors.SteelBlue, 640, 480) { Format = MagickFormat.Jpeg };
            image.Write(photo);
            _ = new MagickImagePreparer(maxLongSide: 200).PrepareAsync(photo).GetAwaiter().GetResult();
        });
        var dbPath = Path.Combine(work, "test.db");
        Check("SQLite", () =>
        {
            using var db = new PhotoDatabase(dbPath);
            db.UpsertPhoto(new Core.Models.PhotoRecord { Path = photo, Sha256 = "x", ModifiedUtc = DateTimeOffset.UtcNow, Description = "test" });
            if (db.Search("test").Count != 1) throw new InvalidOperationException("recherche plein texte");
        });
        Check("QuestPDF", () =>
        {
            using var db = new PhotoDatabase(dbPath);
            var pdf = Path.Combine(work, "test.pdf");
            ContactSheet.CreateAsync(pdf, ExportItem.Collect(db, [1]), new ContactSheetOptions()).GetAwaiter().GetResult();
            if (new FileInfo(pdf).Length < 1000) throw new InvalidOperationException("PDF vide");
        });
        Check("ONNX Runtime (visages)", () =>
        {
            if (FaceAnalyzer.Shared is not { } analyzer) throw new InvalidOperationException(FaceAnalyzer.UnavailableReason);
            _ = analyzer.AnalyzeAsync(photo).GetAwaiter().GetResult();
        });
        Check("Moteur du modèle intégré (llama.cpp)", Core.Embedded.NativeRuntime.EnsureReady);
        PhotoDatabase.CloseAll(dbPath);
        try
        {
            Directory.Delete(work, recursive: true);
        }
        catch (IOException)
        {
            // dossier temporaire : le système le videra
        }
        lines.Add(ok ? "Tout fonctionne." : "Au moins une bibliothèque manque.");
        var report = string.Join(Environment.NewLine, lines);
        Console.WriteLine(report);
        if (!string.IsNullOrWhiteSpace(reportPath)) File.WriteAllText(reportPath, report);
        return ok ? 0 : 1;
    }
}
