using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Background;

/// <summary>Ce que l'IA fait d'une photo (clic droit › Analyse par l'IA).</summary>
public enum AnalysisPart
{
    Description,

    /// <summary>Contenu détaillé : l'inventaire des éléments visibles.</summary>
    Elements,
}

/// <summary>Où en est une photo : ce qui existe déjà, quel modèle l'a fait, et ce qui a été corrigé à la main.</summary>
public sealed record AnalysisState(long PhotoId, bool HasDescription, string? DescriptionModel, bool DescriptionEdited,
    bool HasElements, string? ElementsModel, bool ElementsEdited)
{
    public bool Has(AnalysisPart part) => part == AnalysisPart.Description ? HasDescription : HasElements;
    public string? ModelOf(AnalysisPart part) => part == AnalysisPart.Description ? DescriptionModel : ElementsModel;
    public bool IsEdited(AnalysisPart part) => part == AnalysisPart.Description ? DescriptionEdited : ElementsEdited;
}

/// <summary>Modèle proposé dans la fenêtre d'analyse, avec le ou les serveurs qui le font tourner.</summary>
public sealed record AnalysisModelChoice(string Label, IReadOnlyList<VisionSettings> Servers)
{
    public IReadOnlySet<string> Models { get; } = Servers.Select(s => s.Model).ToHashSet(StringComparer.Ordinal);

    public override string ToString() => Label;

    /// <summary>
    /// Modèles au choix, le modèle principal des Paramètres en premier. Un modèle présent sur plusieurs serveurs réglés les
    /// utilise tous ; des serveurs aux modèles différents ne travaillent ensemble que si on choisit « Tous les serveurs ».
    /// </summary>
    /// <param name="settings">Réglages de l'application.</param>
    /// <param name="installed">Modèles vision intégrés installés sur cet ordinateur.</param>
    /// <param name="listed">Modèles annoncés par le serveur principal (vide s'il ne répond pas).</param>
    public static IReadOnlyList<AnalysisModelChoice> Build(AppSettings settings, IEnumerable<string> installed, IEnumerable<string> listed)
    {
        var configured = settings.BackgroundVisionServers.Where(s => !string.IsNullOrWhiteSpace(s.Model)).ToList();
        var choices = configured.GroupBy(s => s.Model, StringComparer.Ordinal).Select(g => For(g.ToList())).ToList();
        if (choices.Count > 1)
        {
            choices.Add(new AnalysisModelChoice(L.F("Tous les serveurs en parallèle ({0} modèles différents)", choices.Count), configured));
        }

        var known = configured.Select(s => s.Model).ToHashSet(StringComparer.Ordinal);
        if (settings.Vision.Provider != VisionProvider.Embedded)
        {
            choices.AddRange(listed.Where(m => !EmbeddingServerProbe.LooksLikeEmbeddingModel(m) && known.Add(m))
                .Select(m => For([settings.Vision with { Model = m }])));
        }
        choices.AddRange(installed.Where(known.Add)
            .Select(m => For([settings.Vision with { Provider = VisionProvider.Embedded, Model = m }])));
        return choices;
    }

    private static AnalysisModelChoice For(IReadOnlyList<VisionSettings> servers) =>
        new($"{servers[0].Model} · {string.Join(", ", servers.Select(s => s.ServerName))}", servers);
}

/// <summary>Choix des photos à traiter, et résumé de ce qui existe déjà.</summary>
public static class AnalysisPlan
{
    /// <summary>
    /// Photos à traiter. Avec <paramref name="onlyMissingOrOther"/>, celles que l'un des <paramref name="models"/> a déjà
    /// faites sont laissées. Celles corrigées à la main le sont toujours, sauf si <paramref name="includeEdited"/> est vrai.
    /// </summary>
    public static IReadOnlyList<long> Select(IEnumerable<AnalysisState> states, AnalysisPart part, IReadOnlySet<string> models,
        bool onlyMissingOrOther, bool includeEdited) =>
        states.Where(s => includeEdited || !s.IsEdited(part))
            .Where(s => !onlyMissingOrOther || !s.Has(part) || s.ModelOf(part) is not { } model || !models.Contains(model))
            .Select(s => s.PhotoId).ToList();

    /// <summary>« 8 avec qwen3-vl-8b, 3 avec llava, 1 jamais ».</summary>
    public static string Describe(IReadOnlyList<AnalysisState> states, AnalysisPart part)
    {
        var parts = states.Where(s => s.Has(part))
            .GroupBy(s => string.IsNullOrWhiteSpace(s.ModelOf(part)) ? null : s.ModelOf(part))
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key is null ? L.F("{0} sans modèle connu", g.Count()) : L.F("{0} avec {1}", g.Count(), g.Key)).ToList();
        var never = states.Count(s => !s.Has(part));
        if (never > 0) parts.Add(L.F("{0} jamais", never));
        return string.Join(", ", parts);
    }
}
