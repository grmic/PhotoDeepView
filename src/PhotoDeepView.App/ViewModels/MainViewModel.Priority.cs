using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.6 : priorités de la description par l'IA (file de critères, préréglages, continuer ou s'arrêter).</summary>
public partial class MainViewModel
{
    public PriorityQueue DescriptionPriority => Settings.DescriptionPriority;

    public bool DescriptionPriorityEnabled => Settings.DescriptionPriorityEnabled;

    public IReadOnlyList<PriorityPreset> PriorityPresets => Settings.PriorityPresets;

    /// <summary>Résumé affiché à côté du bouton d'indexation (vide sans priorités).</summary>
    public string PrioritySummary => Settings.EffectiveDescriptionPriority.IsEmpty ? string.Empty
        : L.F("Priorités de l'IA : {0} critère(s){1}", Settings.DescriptionPriority.Rules.Count,
            Settings.DescriptionPriority.StopAfterRules ? " · " + L.T("puis arrêt") : string.Empty);

    public bool HasPrioritySummary => PrioritySummary.Length > 0;

    /// <summary>Bouton à côté de l'indexation : « Priorités… » ou le résumé de la file.</summary>
    public string PriorityButtonLabel => HasPrioritySummary ? PrioritySummary : L.T("Priorités de l'IA…");

    public void SaveDescriptionPriority(PriorityQueue queue, bool enabled)
    {
        SaveSettings(Settings with { DescriptionPriority = queue, DescriptionPriorityEnabled = enabled });
        OnPropertyChanged(nameof(PrioritySummary));
        OnPropertyChanged(nameof(HasPrioritySummary));
        OnPropertyChanged(nameof(PriorityButtonLabel));
    }

    public void SavePriorityPreset(string name, PriorityQueue queue)
    {
        var presets = Settings.PriorityPresets.Where(p => !string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase)).ToList();
        presets.Add(new PriorityPreset(name.Trim(), queue.DeepCopy()));
        SaveSettings(Settings with { PriorityPresets = presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList() });
    }

    public void DeletePriorityPreset(string name) =>
        SaveSettings(Settings with { PriorityPresets = Settings.PriorityPresets.Where(p => p.Name != name).ToList() });

    /// <summary>Combien de photos en attente répondent à chaque critère (aperçu dans la fenêtre des priorités).</summary>
    public async Task<PriorityPlan> PreviewPriorityAsync(PriorityQueue queue)
    {
        var path = DatabasePath;
        return await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return DescriptionPriority_Order(db, db.GetPendingDescription().Select(p => p.Path).ToList(), queue);
        });
    }

    /// <summary>Classe les photos à décrire selon la file de priorités (les dossiers de la liste départagent le reste).</summary>
    private PriorityPlan DescriptionPriority_Order(PhotoDatabase db, IReadOnlyList<string> paths, PriorityQueue queue)
    {
        var ordered = PhotoDatabase.OrderByFolders(paths, PhotoFolders.Select(f => f.Path).ToList());
        if (queue.IsEmpty) return new PriorityPlan(ordered, [], 0);
        var known = db.GetPendingDescription().ToDictionary(p => p.Path, StringComparer.Ordinal);
        var pending = ordered.Select(p => known.TryGetValue(p, out var k) ? k : null).Where(p => p is not null).Select(p => p!).ToList();
        return Core.Background.DescriptionPriority.Order(pending, queue, db.IdsMatching);
    }

    /// <summary>
    /// Titre de la description par l'IA : avec des priorités et « continuer avec les autres », le total compte aussi les
    /// photos hors critères ; le titre dit combien passent en premier pour que le chiffre ne surprenne pas.
    /// </summary>
    private static string DescriptionTitle(int count, PriorityPlan? plan)
    {
        var first = plan?.PerRule.Sum() ?? 0;
        return plan is null || plan.PerRule.Count == 0 || first >= count
            ? L.F("Description par l'IA : {0} photo(s)", count)
            : L.F("Description par l'IA : {0} photo(s) prioritaire(s), puis {1} autre(s)", first, count - first);
    }

    private static string PlanNote(PriorityPlan plan) =>
        plan.PerRule.Count == 0 ? string.Empty
        : L.F("Priorités : {0} photo(s) d'abord ({1}).", plan.PerRule.Sum(), string.Join(", ", plan.PerRule))
          + (plan.Others > 0 ? " " + L.F("{0} autre(s) photo(s) attendent (arrêt après les critères).", plan.Others) : string.Empty);

    /// <summary>
    /// « Décrire en priorité » (2.6) : ces photos d'abord (celles qui n'ont pas encore de description), puis la file
    /// de priorités et les autres, ou arrêt, selon le réglage.
    /// </summary>
    public Task DescribeFirstAsync(IReadOnlyList<long> ids)
    {
        if (IsRunning || ids.Count == 0) return Task.CompletedTask;
        var queue = Settings.EffectiveDescriptionPriority;
        var first = new PriorityRule { Name = L.T("Photos choisies"), PhotoIds = ids.ToList() };
        return DescribeMissingCoreAsync(queue with { Rules = [first, .. queue.Rules] });
    }
}
