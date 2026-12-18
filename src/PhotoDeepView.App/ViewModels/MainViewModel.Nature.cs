using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.10.2 : nature des photos que les métadonnées ne permettent pas de classer (analyse de leurs images).</summary>
public partial class MainViewModel
{
    /// <summary>Des photos ont une nature inconnue : la fenêtre propose de lire leurs images (le nombre est donné).</summary>
    public event EventHandler<int>? NatureAnalysisSuggested;

    private bool _natureSuggested;

    /// <summary>Après le classement de démarrage : propose une fois par session l'analyse des images, sauf refus définitif.</summary>
    private async Task SuggestNatureAnalysisAsync()
    {
        if (_natureSuggested || Settings.NatureAnalysisDeclined || IsRunning) return;
        var path = DatabasePath;
        var count = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.IdsWithUndeterminedNature().Count;
        });
        if (count == 0 || _shuttingDown) return;
        _natureSuggested = true;
        NatureAnalysisSuggested?.Invoke(this, count);
    }

    /// <summary>« Ne plus proposer » : gardé dans les paramètres.</summary>
    public void DeclineNatureAnalysis() => SaveSettings(Settings with { NatureAnalysisDeclined = true });

    /// <summary>
    /// Lit l'image réduite de chaque photo dont la nature est inconnue et l'analyse en local (aplats, page, nuances),
    /// sans IA. Les fichiers ne sont pas modifiés ; Arrêter garde ce qui est fait.
    /// </summary>
    public async Task AnalyzeNatureAsync()
    {
        if (IsRunning)
        {
            Status = L.T("Une tâche est en cours : relancez l'analyse de la nature après sa fin.");
            return;
        }
        IReadOnlyList<long> ids;
        IReadOnlyDictionary<long, string> names;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            ids = db.IdsWithUndeterminedNature();
            names = db.GetFileNames(ids);
        }
        if (ids.Count == 0)
        {
            Status = L.T("Toutes les photos ont déjà une nature, ou leur image a déjà été analysée.");
            return;
        }
        var token = BeginTask(L.T("Nature des photos (analyse des images)"), ids.Count);
        var databases = new List<PhotoDatabase>();
        var classified = 0;
        try
        {
            var workers = Enumerable.Range(0, Math.Max(1, Settings.EffectiveQuickPassThreads)).Select(_ =>
            {
                var db = new PhotoDatabase(DatabasePath);
                databases.Add(db);
                var analyzer = new ColorAnalyzer();
                return (Func<long, CancellationToken, Task<bool>>)(async (id, ct) =>
                {
                    if (db.GetById(id) is not { } photo || !File.Exists(photo.Path)) return false;
                    Core.Nature.NatureClue? look;
                    try
                    {
                        look = (await analyzer.AnalyzeWithLookAsync(photo.Path, ct)).Look;
                    }
                    catch (Exception ex) when (ex is ImageMagick.MagickException or NotSupportedException or IOException)
                    {
                        return false;
                    }
                    db.SetNatureLook(id, look);
                    if (look is not null) Interlocked.Increment(ref classified);
                    return true;
                });
            }).ToList();
            var result = await Task.Run(() => BatchRunner.RunAsync(ids, workers, _pause,
                new Progress<BatchProgress>(p => ShowBatchProgress(p, names)), token,
                delay: (_, _) => Task.CompletedTask, isFailure: ok => !ok));
            Status = L.F("Images analysées : {0} photo(s), dont {1} classée(s).", result.Outcomes.Values.Count(ok => ok), classified)
                + (result.Failed > 0 ? L.F(" {0} impossible(s) (fichier introuvable ou illisible).", result.Failed) : string.Empty);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.T("Analyse de la nature arrêtée. Relancez-la pour continuer.");
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            foreach (var db in databases) db.Dispose();
            EndTask();
            Detail.ReloadNature();
        }
    }
}
