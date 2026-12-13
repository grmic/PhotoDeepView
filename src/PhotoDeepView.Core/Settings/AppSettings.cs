using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Settings;

/// <summary>Réglages de l'application, enregistrés dans settings.json.</summary>
public sealed record AppSettings
{
    /// <summary>Serveur et modèle d'IA, langue des descriptions.</summary>
    public VisionSettings Vision { get; init; } = new();

    /// <summary>Langue de l'interface (code BCP 47). Seul le français existe pour l'instant.</summary>
    public string UiLanguage { get; init; } = "fr";

    /// <summary>Affiche une vignette à côté du nom de fichier dans la liste.</summary>
    public bool ShowThumbnails { get; init; } = true;

    /// <summary>Taille des vignettes dans la liste, en pixels.</summary>
    public int ThumbnailSize { get; init; } = 64;

    /// <summary>Modèle d'embeddings pour la recherche en langage naturel, et son serveur.</summary>
    public EmbeddingSettings Embedding { get; init; } = new();

    /// <summary>Faire reclasser les meilleurs résultats de la recherche en langage naturel par le modèle d'IA (plus lent).</summary>
    public bool RerankWithAi { get; init; }

    /// <summary>Le modèle d'IA analyse d'abord la demande (sujet, critères, exclusions, cadrage). Repli sur les règles s'il échoue.</summary>
    public bool InterpretQueryWithAi { get; init; } = true;

    /// <summary>Le modèle vision regarde les meilleures photos pour valider les résultats (plus lent).</summary>
    public bool RerankVisually { get; init; }

    /// <summary>Pendant l'indexation, analyse détaillée du contenu (inventaire des éléments visibles) après la description.</summary>
    public bool AnalyzeContentDuringIndexing { get; init; }

    /// <summary>Précision de la recherche en langage naturel (curseur sous le champ de recherche).</summary>
    public SearchPrecision SearchPrecision { get; init; } = SearchPrecision.Balanced;

    /// <summary>Réglages d'embeddings effectifs (serveur du modèle vision si demandé).</summary>
    public EmbeddingSettings EffectiveEmbedding => Embedding.Resolve(Vision);

    /// <summary>La recherche interprète la saisie comme une description en langage naturel.</summary>
    public bool NaturalLanguageSearch { get; init; } = true;

    /// <summary>Faire décrire les photos par l'IA pendant l'indexation.</summary>
    public bool DescribeWithAi { get; init; } = true;

    /// <summary>Base d'indexation ouverte. Vide = base par défaut dans le dossier des données.</summary>
    public string DatabasePath { get; init; } = string.Empty;

    /// <summary>Bases ouvertes récemment, la plus récente en premier.</summary>
    public List<string> RecentDatabases { get; init; } = [];

    /// <summary>Renvoie des réglages où <paramref name="path"/> est la base ouverte et en tête des récentes.</summary>
    public AppSettings WithDatabase(string path, int maxRecent = 8) => this with
    {
        DatabasePath = path,
        RecentDatabases = [path, .. RecentDatabases.Where(p => !string.Equals(p, path, StringComparison.Ordinal)).Take(maxRecent - 1)],
    };

    public string PhotoFolder { get; init; } = string.Empty;

    /// <summary>Indexer aussi les images des sous-dossiers du dossier de photos.</summary>
    public bool IncludeSubfolders { get; init; } = true;
    public string LightroomFolder { get; init; } = string.Empty;

    /// <summary>Correspondances de disques entre systèmes, ex. « D:\Photos » → « /Volumes/Photos ».</summary>
    public Dictionary<string, string> LightroomPathMappings { get; init; } = [];

    /// <summary>Langues d'interface disponibles (code, nom affiché).</summary>
    public static IReadOnlyList<(string Code, string Name)> AvailableUiLanguages { get; } = [("fr", "Français")];
}
