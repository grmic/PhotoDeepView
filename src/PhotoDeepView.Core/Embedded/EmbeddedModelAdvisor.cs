using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Embedded;

/// <summary>Un modèle sur cet ordinateur : à l'aise, possible mais juste, ou trop gros.</summary>
public enum ModelFit
{
    Comfortable,
    Tight,
    TooBig,
}

/// <summary>Modèle vision conseillé pour un ordinateur (null si aucun ne tient en mémoire) et explication.</summary>
public sealed record ModelAdvice(EmbeddedModel? Model, string Reason);

/// <summary>
/// Choisit le modèle selon la mémoire et la carte graphique. Le plus gros modèle qui tient à l'aise est conseillé, sauf sans
/// carte graphique rapide : le plus petit, car la durée compte alors plus que la finesse des descriptions.
/// </summary>
public static class EmbeddedModelAdvisor
{
    private const double GiB = 1L << 30;

    /// <summary>
    /// Part de la mémoire de l'ordinateur laissée au modèle quand elle est partagée : le reste va au système, à PhotoDeepView
    /// et aux autres applications.
    /// </summary>
    internal const double SharedMemoryShare = 0.45;

    internal const double DedicatedMemoryShare = 0.9;

    /// <summary>Mémoire que l'ordinateur peut consacrer au modèle sans gêner le reste.</summary>
    public static long Budget(MachineInfo machine) => machine.HasDedicatedGpu
        ? (long)(machine.Gpu!.TotalMemory * DedicatedMemoryShare)
        : (long)(machine.TotalMemory * SharedMemoryShare);

    public static ModelFit Fit(EmbeddedModel model, MachineInfo machine)
    {
        if (model.MemoryNeeded <= Budget(machine)) return ModelFit.Comfortable;
        // Au-delà : une partie du modèle reste en mémoire vive (carte graphique trop petite), ou il faut fermer d'autres applications.
        return model.MemoryNeeded <= machine.TotalMemory * 0.7 ? ModelFit.Tight : ModelFit.TooBig;
    }

    public static ModelAdvice Recommend(MachineInfo machine, IReadOnlyList<EmbeddedModel>? catalog = null)
    {
        var vision = (catalog ?? EmbeddedModelCatalog.All).Where(m => m.Kind == EmbeddedModelKind.Vision).OrderBy(m => m.MemoryNeeded).ToList();
        var memory = Math.Round(machine.TotalMemory / GiB);
        var fitting = vision.Where(m => Fit(m, machine) == ModelFit.Comfortable).ToList();
        if (fitting.Count == 0)
        {
            // Petite carte graphique mais assez de mémoire vive : le plus petit modèle, en partie sur le processeur.
            var small = vision.FirstOrDefault(m => Fit(m, machine) == ModelFit.Tight);
            return small is null
                ? new ModelAdvice(null, L.F("Cet ordinateur a {0} Go de mémoire : c'est trop peu pour un modèle intégré. Utilisez plutôt LM Studio ou Ollama sur un autre ordinateur du réseau.", memory))
                : new ModelAdvice(small, L.F("Mémoire un peu juste ({0} Go) : fermez les autres applications pendant l'indexation.", memory));
        }
        if (machine.AppleSilicon)
        {
            return new ModelAdvice(fitting[^1], L.F("Mac Apple Silicon avec {0} Go de mémoire : le plus gros modèle qui y tient à l'aise.", memory));
        }
        if (machine.HasDedicatedGpu)
        {
            return new ModelAdvice(fitting[^1], L.F("Carte graphique {0} avec {1} Go de mémoire : le plus gros modèle qui y tient à l'aise.",
                machine.Gpu!.Name, Math.Round(machine.Gpu.TotalMemory / GiB)));
        }
        return new ModelAdvice(fitting[0], L.F("Pas de carte graphique rapide ({0} Go de mémoire) : le modèle le plus léger, car une grande photothèque prendrait beaucoup de temps avec un plus gros.", memory));
    }
}
