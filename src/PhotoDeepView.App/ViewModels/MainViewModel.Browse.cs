using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Un ordre de la liste, avec son libellé (menu « Trier par »).</summary>
public sealed record OrderOption(ResultsOrder Order, string Label)
{
    public override string ToString() => Label;
}

/// <summary>2.11 : ordre de la liste principale.</summary>
public partial class MainViewModel
{
    /// <summary>Ordres proposés au-dessus de la liste.</summary>
    public IReadOnlyList<OrderOption> OrderOptions { get; } =
    [
        new(ResultsOrder.TakenDesc, L.T("Date de prise de vue")),
        new(ResultsOrder.Folder, L.T("Dossier")),
        new(ResultsOrder.IndexedDesc, L.T("Date d'indexation")),
    ];

    /// <summary>Ordre en vigueur (enregistré dans les réglages).</summary>
    public ResultsOrder ResultsOrder => Settings.ResultsOrder;

    /// <summary>2.11.1 : la vue liste montre, sous le nom, l'information qui sert au tri choisi.</summary>
    public bool ShowTakenInfo => Settings.ResultsOrder == ResultsOrder.TakenDesc;
    public bool ShowFolderInfo => Settings.ResultsOrder == ResultsOrder.Folder;
    public bool ShowIndexedInfo => Settings.ResultsOrder == ResultsOrder.IndexedDesc;

    /// <summary>Ordre choisi dans le menu : la liste est refaite dans le nouvel ordre (même recherche, mêmes filtres).</summary>
    public OrderOption SelectedOrder
    {
        get => OrderOptions.FirstOrDefault(o => o.Order == Settings.ResultsOrder) ?? OrderOptions[0];
        set
        {
            if (value is null || value.Order == Settings.ResultsOrder) return;
            SaveSettings(Settings with { ResultsOrder = value.Order });
            OnPropertyChanged();
            OnPropertyChanged(nameof(ResultsOrder));
            OnPropertyChanged(nameof(ShowTakenInfo));
            OnPropertyChanged(nameof(ShowFolderInfo));
            OnPropertyChanged(nameof(ShowIndexedInfo));
            // La recherche en langage naturel garde son classement par pertinence.
            if (_lastSearch is null && !IsSimilarMode && _shownIds is null) RefreshKeepingSelection();
        }
    }
}

/// <summary>2.11 : photos déjà indexées que les règles d'exclusion écartent maintenant.</summary>
public partial class MainViewModel
{
    /// <summary>Cherche, en arrière-plan, les photos de la base que les règles d'exclusion actuelles écartent.</summary>
    public async Task<IReadOnlyList<long>> FindExcludedByRulesAsync()
    {
        var (path, rules, roots) = (DatabasePath, Settings.ScanRules, PhotoFolderPaths);
        Status = L.T("Recherche des photos exclues par les règles d'indexation…");
        try
        {
            return await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                return db.FindExcludedByRules(rules, rules.CheckerFor(roots));
            });
        }
        finally
        {
            Status = string.Empty;
        }
    }

    /// <summary>Met ces photos à la corbeille (restaurables), sans les exclure : les règles suffisent à ne plus les indexer.</summary>
    public int TrashExcludedByRules(IReadOnlyList<long> ids)
    {
        int moved;
        using (var db = new PhotoDatabase(DatabasePath)) moved = db.MoveToTrash(ids, L.T("Exclue par les règles d'indexation"));
        RefreshKeepingSelection();
        Status = L.F("{0} photo(s) mise(s) à la corbeille. Les fichiers n'ont pas été touchés ; la corbeille permet de les restaurer.", moved);
        return moved;
    }
}
