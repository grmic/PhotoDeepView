using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Un choix de la liste « Taille de l'image envoyée au modèle ».</summary>
public sealed record ImageSizeChoice(int Pixels, string Label)
{
    public override string ToString() => Label;
}

/// <summary>Un choix de la liste « Déroulement de l'indexation ».</summary>
public sealed record IndexingModeChoice(IndexingMode Mode, string Label)
{
    public override string ToString() => Label;
}

/// <summary>2.4 : indexation en deux passes (rapide, puis IA) et taille de l'image envoyée au modèle.</summary>
public partial class MainViewModel
{
    /// <summary>Tailles proposées à côté du bouton d'indexation (côté long, en pixels).</summary>
    public static readonly int[] ImageSizes = [768, 1024, 1280, 1536, 2048];

    public IReadOnlyList<IndexingModeChoice> IndexingModes { get; } =
    [
        new(IndexingMode.QuickThenAi, L.T("Passe rapide, puis l'IA")),
        new(IndexingMode.QuickOnly, L.T("Passe rapide seulement (l'IA plus tard)")),
        new(IndexingMode.OnePass, L.T("Une seule passe (photo par photo)")),
    ];

    public IndexingModeChoice SelectedIndexingMode
    {
        get => IndexingModes.FirstOrDefault(m => m.Mode == Settings.IndexingMode) ?? IndexingModes[0];
        set
        {
            if (value is null || value.Mode == Settings.IndexingMode) return;
            SaveSettings(Settings with { IndexingMode = value.Mode });
            OnPropertyChanged();
        }
    }

    /// <summary>Tailles proposées, plus la taille actuelle si elle a été réglée autrement (Paramètres).</summary>
    public IReadOnlyList<ImageSizeChoice> ImageSizeChoices
    {
        get
        {
            var current = Settings.Vision.EffectiveImageMaxSide;
            return ImageSizes.Append(current).Distinct().Order()
                .Select(px => new ImageSizeChoice(px, px == Core.Vision.VisionSettings.DefaultImageMaxSide
                    ? L.F("{0} px (par défaut)", px)
                    : L.F("{0} px", px)))
                .ToList();
        }
    }

    /// <summary>Taille de l'image envoyée au modèle (côté long), la même que dans Paramètres › Modèle d'IA.</summary>
    public ImageSizeChoice? SelectedImageSize
    {
        get => ImageSizeChoices.FirstOrDefault(c => c.Pixels == Settings.Vision.EffectiveImageMaxSide);
        set
        {
            if (value is null || value.Pixels == Settings.Vision.EffectiveImageMaxSide) return;
            SaveSettings(Settings with { Vision = Settings.Vision with { ImageMaxSide = value.Pixels } });
            OnPropertyChanged();
        }
    }

    private string? _imageSizesKey;

    /// <summary>Réglages changés ailleurs (Paramètres) : les deux listes suivent.</summary>
    private void RefreshQuickPassChoices()
    {
        // La liste n'est refaite que si une taille hors liste apparaît ou disparaît (sinon la sélection clignote).
        var key = string.Join(",", ImageSizeChoices.Select(c => c.Pixels));
        if (key != _imageSizesKey)
        {
            _imageSizesKey = key;
            OnPropertyChanged(nameof(ImageSizeChoices));
        }
        OnPropertyChanged(nameof(SelectedImageSize));
        OnPropertyChanged(nameof(SelectedIndexingMode));
    }

    /// <summary>Monter un dossier dans la liste : ses photos passent avant celles des dossiers suivants.</summary>
    [RelayCommand]
    private void MovePhotoFolderUp(PhotoFolderItem? item)
    {
        if (item is null) return;
        var index = PhotoFolders.IndexOf(item);
        if (index > 0) PhotoFolders.Move(index, index - 1);
    }

    /// <summary>
    /// Fichier › Décrire les photos sans description (2.4) : la passe IA sur toutes les photos de la base indexées sans
    /// description, les dossiers de la liste dans leur ordre (le premier d'abord), puis les autres. Les fichiers
    /// introuvables (disque débranché) sont laissés pour plus tard. Arrêter garde les descriptions déjà faites.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDescribeMissing))]
    private Task DescribeMissingAsync() => DescribeMissingCoreAsync(Settings.EffectiveDescriptionPriority);

    private async Task DescribeMissingCoreAsync(Core.Background.PriorityQueue queue)
    {
        var token = BeginTask(L.T("Description par l'IA des photos sans description"), 0);
        var counts = (Errors: 0, Done: 0);
        try
        {
            var path = DatabasePath;
            var (pending, offline, plan) = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var all = db.GetPathsWithoutDescription();
                var present = all.Where(File.Exists).ToList();
                // 2.6 : file de priorités (critères), puis les dossiers de la liste dans leur ordre.
                var plan = DescriptionPriority_Order(db, present, queue);
                return (plan.Paths, all.Count - present.Count, plan);
            }, token);
            var priorityNote = PlanNote(plan);
            if (pending.Count == 0)
            {
                Status = plan.Others > 0
                    ? L.F("Aucune photo à décrire ne répond aux priorités de l'IA ; {0} autre(s) photo(s) attendent (arrêt après les critères).", plan.Others)
                    : offline == 0
                    ? L.T("Toutes les photos sont déjà décrites.")
                    : L.F("Aucune photo à décrire maintenant : {0} photo(s) sans description sont sur un disque introuvable.", offline);
                return;
            }
            TaskTotal = pending.Count;
            counts = await IndexPathsAsync(L.F("Description par l'IA : {0} photo(s)", pending.Count), pending, counts, token, describe: true);
            Status = L.F("Terminé : {0} photo(s) traitée(s), {1} erreur(s).", counts.Done, counts.Errors)
                     + (priorityNote.Length > 0 ? " " + priorityNote : string.Empty)
                     + (offline > 0 ? " " + L.F("{0} photo(s) sur un disque introuvable attendent encore.", offline) : string.Empty);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Status = L.F("Arrêté. Les {0} photo(s) déjà décrite(s) sont enregistrées ; relancez pour continuer.", _indexedSoFar);
        }
        catch (Core.Vision.ServerUnavailableException ex)
        {
            Status = ServerGaveUpMessage(ex, _indexedSoFar);
        }
        catch (Exception ex)
        {
            Status = Errors.Show(ex, TaskTitle);
        }
        finally
        {
            EndTask();
        }
    }

    private bool CanDescribeMissing() => !IsRunning;
}
