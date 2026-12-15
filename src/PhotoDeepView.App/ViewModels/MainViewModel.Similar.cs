using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Duplicates;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Similarity;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// Recherche par image (« Photos semblables ») : tout se calcule sur l'ordinateur, sans IA ni connexion.
/// La photo de référence est une photo de la base (menu contextuel) ou un fichier déposé / choisi.
/// </summary>
public partial class MainViewModel
{
    /// <summary>Photo de référence de la recherche par image en cours, ou null hors de ce mode.</summary>
    private sealed record SimilarSource(string Name, long? PhotoId, float[]? Signature, float[]? SubjectVector);

    private SimilarSource? _similarSource;

    /// <summary>Modes de ressemblance, dans l'ordre de <see cref="SimilarityMode"/>.</summary>
    public IReadOnlyList<string> SimilarityModes { get; } =
    [
        L.T("Ensemble"),
        L.T("Composition"),
        L.T("Lumière"),
        L.T("Couleurs et ambiance"),
        L.T("Sujet (descriptions)"),
    ];

    /// <summary>La liste montre les photos semblables à une photo de référence.</summary>
    public bool IsSimilarMode => _similarSource is not null;

    [ObservableProperty]
    public partial string SimilarTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial int SimilarModeIndex { get; set; }

    partial void OnSimilarModeIndexChanged(int value)
    {
        if (_similarSource is not null) _ = RunSimilarAsync();
    }

    /// <summary>Nombre de photos de la base sans signature visuelle : elles ne peuvent pas être proposées.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMissingSignatures), nameof(MissingSignaturesText))]
    public partial int MissingSignatures { get; private set; }

    public bool HasMissingSignatures => IsSimilarMode && MissingSignatures > 0;

    public string MissingSignaturesText =>
        L.F("{0} photo(s) n'ont pas encore de signature visuelle et ne peuvent pas être proposées.", MissingSignatures);

    private bool _similarBusy;

    /// <summary>« Photos semblables » sur une photo de la base.</summary>
    public async Task ShowSimilarAsync(PhotoRecord photo)
    {
        if (!File.Exists(DatabasePath)) return;
        var model = Settings.Embedding.Enabled ? Settings.EffectiveEmbedding.Model : null;
        var (signature, subject) = await Task.Run(async () =>
        {
            using var db = new PhotoDatabase(DatabasePath);
            var signature = db.GetVisualSignature(photo.Id);
            if (signature is null && File.Exists(photo.Path))
            {
                // Signature pas encore calculée (base d'une version antérieure) : on la calcule pour cette photo.
                var fingerprinter = new VisualFingerprinter();
                if (fingerprinter.CanCompute(photo.Path))
                {
                    var fingerprint = await fingerprinter.ComputeAsync(photo.Path);
                    db.SetFingerprint(photo.Id, fingerprint);
                    signature = fingerprint.Signature;
                }
            }
            var subject = string.IsNullOrEmpty(model) ? null
                : db.GetEmbeddings(model).FirstOrDefault(e => e.PhotoId == photo.Id).Vector;
            return (signature, subject);
        });
        if (signature is null && subject is null)
        {
            Status = L.F("Impossible d'analyser « {0} » : fichier introuvable ou illisible.", photo.FileName);
            return;
        }
        await StartSimilarAsync(new SimilarSource(photo.FileName, photo.Id, signature, subject));
    }

    /// <summary>Recherche par image à partir d'un fichier choisi ou déposé (dans la base ou non).</summary>
    public async Task ShowSimilarToFileAsync(string path)
    {
        if (!File.Exists(DatabasePath)) return;
        var fullPath = Path.GetFullPath(path);
        PhotoRecord? known;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            known = db.GetByPath(fullPath);
        }
        if (known is not null)
        {
            await ShowSimilarAsync(known);
            return;
        }
        var fingerprinter = new VisualFingerprinter();
        var name = Path.GetFileName(fullPath);
        if (!fingerprinter.CanCompute(fullPath))
        {
            Status = L.F("« {0} » n'est pas une image que PhotoDeepView sait lire.", name);
            return;
        }
        float[]? signature;
        try
        {
            // Le fichier n'est que lu : rien n'est écrit dans la base pour une photo extérieure.
            signature = (await Task.Run(() => fingerprinter.ComputeAsync(fullPath))).Signature;
        }
        catch (Exception ex)
        {
            Status = L.F("Impossible d'analyser « {0} » : {1}", name, ex.Message);
            return;
        }
        if (signature is null) return;
        if (SimilarModeIndex == (int)SimilarityMode.Subject) SimilarModeIndex = (int)SimilarityMode.Overall;
        await StartSimilarAsync(new SimilarSource(name, null, signature, null));
    }

    private async Task StartSimilarAsync(SimilarSource source)
    {
        _typingCts?.Cancel();
        _lastSearch = null;
        OnPropertyChanged(nameof(PrecisionLabel));
        _similarSource = source;
        SimilarTitle = L.F("Photos semblables à « {0} »", source.Name);
        OnPropertyChanged(nameof(IsSimilarMode));
        await RunSimilarAsync();
    }

    /// <summary>Recalcule la liste pour la photo de référence et le mode choisis.</summary>
    private async Task RunSimilarAsync()
    {
        if (_similarSource is not { } source || _similarBusy) return;
        _similarBusy = true;
        try
        {
            var mode = (SimilarityMode)Math.Clamp(SimilarModeIndex, 0, SimilarityModes.Count - 1);
            var model = Settings.Embedding.Enabled ? Settings.EffectiveEmbedding.Model : null;
            SearchWarning = mode == SimilarityMode.Subject && source.SubjectVector is null
                ? source.PhotoId is null
                    ? L.T("Le mode « Sujet » compare les descriptions : il ne marche qu'avec une photo de la base.")
                    : L.T("Le mode « Sujet » compare les descriptions : préparez d'abord la recherche en langage naturel (menu Fichier).")
                : string.Empty;
            var path = DatabasePath;
            var scope = CurrentLocationScope;
            var (items, missing) = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var hits = SimilarPhotoFinder.Find(db, source.Signature, source.SubjectVector, model, mode, source.PhotoId,
                    scope is null ? SimilarPhotoFinder.DefaultLimit : int.MaxValue);
                var items = hits.Select(h => (Photo: db.GetById(h.PhotoId), h.Score))
                    .Where(x => x.Photo is not null && scope?.Accepts(x.Photo.Path) != false)
                    .Take(SimilarPhotoFinder.DefaultLimit)
                    .Select(x => (Photo: x.Photo!, x.Score))
                    .ToList();
                return (items, db.CountWithoutVisualSignature());
            });
            if (!ReferenceEquals(source, _similarSource)) return; // l'utilisateur est passé à autre chose
            ResetResults();
            foreach (var (photo, score) in items)
            {
                Results.Add(new PhotoItemViewModel(photo) { Score = $"{Math.Round(score * 100):0} %" });
            }
            ResultCount = items.Count;
            MissingSignatures = mode == SimilarityMode.Subject ? 0 : missing;
            OnPropertyChanged(nameof(HasMissingSignatures));
            SearchSummary = items.Count == 0
                ? L.T("Aucune photo à comparer.")
                : L.F("Les {0} photos les plus semblables, de la plus proche à la moins proche.", items.Count);
            if (ThumbnailsWanted) LoadThumbnails();
        }
        catch (Exception ex)
        {
            Status = L.F("Erreur : {0}", ex.Message);
        }
        finally
        {
            _similarBusy = false;
        }
    }

    /// <summary>Quitte la recherche par image (sans toucher à la liste : l'appelant l'affiche).</summary>
    private void LeaveSimilarMode()
    {
        if (_similarSource is null) return;
        _similarSource = null;
        SimilarTitle = string.Empty;
        MissingSignatures = 0;
        OnPropertyChanged(nameof(IsSimilarMode));
        OnPropertyChanged(nameof(HasMissingSignatures));
    }

    /// <summary>Bouton ✕ du bandeau « Photos semblables » : retour à toute la base.</summary>
    [RelayCommand]
    private void CloseSimilar() => ClearSearch();

    /// <summary>Calcule les signatures manquantes, puis relance la comparaison.</summary>
    [RelayCommand]
    private async Task ComputeMissingSignaturesAsync()
    {
        await ComputeFingerprintsAsync();
        await RunSimilarAsync();
    }
}
