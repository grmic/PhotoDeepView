using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.App.Views;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;

// Une seule fenêtre à la fois : les tests partagent le dossier de données et le fil de l'interface.
[assembly: Xunit.v3.Parallelization(Mode = Xunit.Sdk.ParallelMode.None)]

namespace PhotoDeepView.App.Tests;

/// <summary>
/// Lance la vraie fenêtre principale sans écran (Avalonia Headless), sur une base de test. Le dossier de données est un
/// dossier temporaire (PHOTODEEPVIEW_DATA_FOLDER) : les tests ne touchent jamais la vraie base ni les vrais réglages.
/// </summary>
public static class Ui
{
    public static readonly string DataFolder = Directory.CreateTempSubdirectory("pdv-ui-tests-").FullName;

    [ModuleInitializer]
    internal static void Init()
    {
        Environment.SetEnvironmentVariable("PHOTODEEPVIEW_DATA_FOLDER", DataFolder);
        Core.Imaging.MagickSecurity.Apply();
    }

    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(Ui)));

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    /// <summary>Exécute le test sur le fil de l'interface.</summary>
    public static void Run(Action test) => Session.Value.Dispatch(test, TestContext.Current.CancellationToken).GetAwaiter().GetResult();

    /// <summary>Laisse tourner l'interface (mise en page, travaux de fond qui reviennent sur le fil de l'interface).</summary>
    public static void Pump(int milliseconds = 300)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        do
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
        while (watch.ElapsedMilliseconds < milliseconds);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Attend qu'une condition devienne vraie (10 s au plus).</summary>
    public static bool PumpUntil(Func<bool> condition, int timeoutMs = 10_000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.ElapsedMilliseconds > timeoutMs) return false;
            Pump(20);
        }
        return true;
    }

    /// <summary>
    /// Base de test : <paramref name="count"/> photos IMG_0000… (IMG_0000 la plus ancienne). Avec <paramref name="realFiles"/>,
    /// chaque fiche pointe vers une vraie image (vignettes calculées) ; sinon vers des fichiers absents.
    /// </summary>
    public static string NewDatabase(int count, bool realFiles = false, bool grid = false, ResultsOrder order = ResultsOrder.TakenDesc)
    {
        var folder = Directory.CreateTempSubdirectory("pdv-ui-db-").FullName;
        var dbPath = Path.Combine(folder, "pdv.db");
        var source = Path.Combine(AppContext.BaseDirectory, "Assets", "astronaut.jpg");
        using (var db = new PhotoDatabase(dbPath))
        {
            for (var i = 0; i < count; i++)
            {
                var path = Path.Combine(folder, "photos", $"IMG_{i:0000}.jpg");
                if (realFiles)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.Copy(source, path, overwrite: true);
                }
                db.UpsertPhoto(new PhotoRecord
                {
                    Path = path,
                    Sha256 = (i + 1).ToString("x64"),
                    ModifiedUtc = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(i),
                    Description = $"photo numéro {i}",
                });
            }
        }
        new SettingsStore(Path.Combine(DataFolder, "settings.json")).Save(new AppSettings
        {
            DatabasePath = dbPath,
            ResultsAsGrid = grid,
            ResultsOrder = order,
            NatureAnalysisDeclined = true, // pas de question au démarrage
            OfflinePreviews = false,
            DescribeWithAi = false,
            NaturalLanguageSearch = false,
        });
        return dbPath;
    }

    /// <summary>Ouvre la fenêtre principale sur la base de test.</summary>
    public static (MainWindow Window, MainViewModel Vm, ListBox List, ScrollViewer Scroll) Open(int width = 1400, int height = 900)
    {
        var vm = new MainViewModel();
        var window = new MainWindow { DataContext = vm, Width = width, Height = height };
        window.Show();
        Pump(500);
        var list = window.FindControl<ListBox>("ResultsList")!;
        var scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
        return (window, vm, list, scroll);
    }

    /// <summary>Lignes réellement affichées (les cases recyclées et cachées ne comptent pas).</summary>
    public static List<PhotoItemViewModel> ShownRows(ListBox list) =>
        list.GetRealizedContainers().Where(c => c.IsVisible).Select(c => c.DataContext).OfType<PhotoItemViewModel>().ToList();

    /// <summary>Fait défiler jusqu'à <paramref name="y"/> pixels (comme la barre de défilement).</summary>
    public static void ScrollTo(ScrollViewer scroll, double y)
    {
        scroll.Offset = new Vector(0, y);
        Pump(300);
    }
}
