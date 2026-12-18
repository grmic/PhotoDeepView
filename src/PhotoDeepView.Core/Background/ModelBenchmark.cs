using System.Diagnostics;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Background;

/// <summary>Résultat d'un test de vitesse sur un serveur.</summary>
/// <param name="Average">Durée moyenne d'une réponse réussie, en secondes (null si aucune).</param>
public sealed record BenchmarkResult(string Server, string Model, int Succeeded, int Failed, double? Average, string? LastError)
{
    public double? PerMinute => Average is > 0 ? 60 / Average : null;
}

/// <summary>Avancement d'un test : photo <paramref name="Done"/> sur <paramref name="Total"/> pour un serveur.</summary>
public sealed record BenchmarkProgress(string Server, string Model, int Done, int Total, string? CurrentPath);

/// <summary>
/// Test de vitesse (2.2, fenêtre « Performances des modèles ») : le modèle décrit quelques photos avec le prompt
/// de description habituel, et seule la durée de la réponse est mesurée. Les descriptions obtenues ne sont jamais
/// enregistrées : la base ne reçoit que les durées (tâche « benchmark »).
/// </summary>
public static class ModelBenchmark
{
    /// <summary>Choisit au hasard des photos de la base que le modèle peut recevoir (fichier présent, format préparable).</summary>
    public static IReadOnlyList<string> PickSamples(PhotoDatabase database, IImagePreparer preparer, int count)
    {
        var paths = database.GetRandomPhotoPaths(Math.Max(count * 4, 20));
        return paths.Where(p => preparer.CanPrepare(p) && File.Exists(p)).Take(count).ToList();
    }

    /// <summary>
    /// Mesure un serveur. La préparation de l'image (réduction, extraction de l'aperçu RAW) n'est pas comptée : elle
    /// est la même quel que soit le serveur. Chaque durée est passée à <paramref name="record"/> au fil du test.
    /// </summary>
    public static async Task<BenchmarkResult> RunAsync(string server, IVisionClient client, IImagePreparer preparer, VisionSettings settings,
        IReadOnlyList<string> paths, Action<double, bool>? record, IProgress<BenchmarkProgress>? progress, CancellationToken cancellationToken)
    {
        var prompt = PromptBuilder.Build(settings.Language, settings.DescriptionPrompt);
        var durations = new List<double>();
        var failed = 0;
        string? lastError = null;
        for (var i = 0; i < paths.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new BenchmarkProgress(server, settings.Model, i, paths.Count, paths[i]));
            PreparedImage image;
            try
            {
                image = await preparer.PrepareAsync(paths[i], cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                // Photo illisible : elle ne dit rien de la vitesse du modèle, on passe à la suivante.
                lastError = ex.Message;
                continue;
            }
            var watch = Stopwatch.StartNew();
            try
            {
                var answer = await client.DescribeAsync(image, prompt, cancellationToken).ConfigureAwait(false);
                watch.Stop();
                if (string.IsNullOrWhiteSpace(answer)) throw new InvalidOperationException("Empty answer");
                durations.Add(watch.Elapsed.TotalSeconds);
                record?.Invoke(watch.Elapsed.TotalSeconds, true);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                failed++;
                lastError = ex.Message;
                record?.Invoke(watch.Elapsed.TotalSeconds, false);
            }
        }
        progress?.Report(new BenchmarkProgress(server, settings.Model, paths.Count, paths.Count, null));
        return new BenchmarkResult(server, settings.Model, durations.Count, failed, durations.Count == 0 ? null : durations.Average(), lastError);
    }
}
