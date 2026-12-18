using System.Text.Json;
using System.Text.Json.Serialization;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.Core.Background;

/// <summary>Ordre des photos à l'intérieur d'un critère de priorité.</summary>
public enum PriorityOrder
{
    /// <summary>Ordre habituel : dossiers de la liste, puis chemin.</summary>
    Default = 0,

    /// <summary>Prises de vue les plus récentes d'abord.</summary>
    NewestTaken = 1,

    /// <summary>Prises de vue les plus anciennes d'abord.</summary>
    OldestTaken = 2,

    /// <summary>Dernières photos ajoutées à la base d'abord.</summary>
    RecentlyAdded = 3,
}

/// <summary>Types de fichiers d'un critère de priorité.</summary>
[Flags]
public enum PriorityFileTypes
{
    Any = 0,
    Raw = 1,
    Jpeg = 2,
    Heic = 4,
    Other = 8,
}

/// <summary>Personnes d'un critère de priorité.</summary>
public enum PriorityPeople
{
    Any = 0,
    Faces = 1,
    Named = 2,
}

/// <summary>
/// Un critère de priorité de la description par l'IA (2.6). Une photo y répond si elle remplit toutes les conditions
/// renseignées (les conditions vides sont ignorées). Les critères techniques (appareil, objectif, dates, format…)
/// sont ceux de la recherche avancée.
/// </summary>
public sealed record PriorityRule
{
    /// <summary>Nom affiché (« Photos de 2026 »).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Critères de la recherche avancée : dates, appareil, objectif, focale, ouverture, ISO, format, visages…</summary>
    public TechnicalFilter Technical { get; init; } = TechnicalFilter.None;

    /// <summary>Dossiers (emplacements) : la photo doit être dans l'un d'eux.</summary>
    public List<string> Folders { get; init; } = [];

    /// <summary>Note minimale (étoiles XMP de Lightroom, Bridge…), 1 à 5.</summary>
    public int? MinRating { get; init; }

    /// <summary>Étiquette de couleur (« Rouge », « Red »…), casse ignorée.</summary>
    public string? Label { get; init; }

    /// <summary>Catalogue Lightroom : « * » = présente dans un catalogue quelconque, sinon le chemin du catalogue.</summary>
    public string? LightroomCatalog { get; init; }

    /// <summary>Nom d'une série.</summary>
    public string? Series { get; init; }

    /// <summary>Nom d'une collection intelligente (sa recherche classique est refaite).</summary>
    public string? Collection { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PriorityPeople People { get; init; }

    /// <summary>Mot-clé du thésaurus (sous-mots-clés compris).</summary>
    public string? Keyword { get; init; }

    public PriorityFileTypes FileTypes { get; init; }

    /// <summary>Photos ajoutées à la base ces derniers jours.</summary>
    public int? AddedWithinDays { get; init; }

    /// <summary>Photos d'un disque externe actuellement branché (à décrire tant qu'il est là).</summary>
    public bool ExternalConnected { get; init; }

    /// <summary>2.7 : requête du langage de filtres, en forme neutre (« ? person:Marie AND rating&gt;=4 »).</summary>
    public string? Query { get; init; }

    /// <summary>Photos choisies une à une (« Décrire en priorité » sur une sélection ou sur les résultats affichés).</summary>
    public List<long> PhotoIds { get; init; } = [];

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public PriorityOrder Order { get; init; }

    public static readonly string[] RawExtensions =
        [".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".raf", ".orf", ".rw2", ".pef", ".dng", ".srw", ".x3f", ".3fr", ".iiq", ".rwl", ".erf", ".mos", ".mef", ".kdc"];

    public static PriorityFileTypes TypeOf(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" or ".jpe" => PriorityFileTypes.Jpeg,
            ".heic" or ".heif" or ".hif" => PriorityFileTypes.Heic,
            _ when RawExtensions.Contains(ext) => PriorityFileTypes.Raw,
            _ => PriorityFileTypes.Other,
        };
    }

    /// <summary>Résumé lisible des conditions.</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Query)) parts.Add(Search.Filters.FilterQuery.Localize(Query!));
        if (Technical.Describe() is { Length: > 0 } tech) parts.Add(tech);
        if (Folders.Count > 0) parts.Add(string.Join(", ", Folders.Select(f => Path.GetFileName(f.TrimEnd('/', '\\')) is { Length: > 0 } n ? n : f)));
        if (MinRating is { } r) parts.Add(new string('★', Math.Clamp(r, 1, 5)) + "+");
        if (!string.IsNullOrWhiteSpace(Label)) parts.Add(Label!);
        if (LightroomCatalog is "*") parts.Add(Localization.L.T("dans un catalogue Lightroom"));
        else if (!string.IsNullOrWhiteSpace(LightroomCatalog)) parts.Add(Path.GetFileName(LightroomCatalog));
        if (!string.IsNullOrWhiteSpace(Series)) parts.Add(Localization.L.F("série « {0} »", Series!));
        if (!string.IsNullOrWhiteSpace(Collection)) parts.Add(Localization.L.F("collection « {0} »", Collection!));
        if (People == PriorityPeople.Faces) parts.Add(Localization.L.T("avec visages"));
        if (People == PriorityPeople.Named) parts.Add(Localization.L.T("avec une personne nommée"));
        if (!string.IsNullOrWhiteSpace(Keyword)) parts.Add(Localization.L.F("mot-clé « {0} »", Keyword!));
        if (FileTypes != PriorityFileTypes.Any)
        {
            var types = new List<string>();
            if (FileTypes.HasFlag(PriorityFileTypes.Raw)) types.Add("RAW");
            if (FileTypes.HasFlag(PriorityFileTypes.Jpeg)) types.Add("JPEG");
            if (FileTypes.HasFlag(PriorityFileTypes.Heic)) types.Add("HEIC");
            if (FileTypes.HasFlag(PriorityFileTypes.Other)) types.Add(Localization.L.T("autres"));
            parts.Add(string.Join("/", types));
        }
        if (AddedWithinDays is { } d) parts.Add(Localization.L.F("ajoutées depuis {0} jour(s)", d));
        if (ExternalConnected) parts.Add(Localization.L.T("disques externes branchés"));
        if (PhotoIds.Count > 0) parts.Add(Localization.L.F("{0} photo(s) choisie(s)", PhotoIds.Count));
        return parts.Count == 0 ? Localization.L.T("toutes les photos") : string.Join(" · ", parts);
    }
}

/// <summary>
/// File de priorités de la description par l'IA (2.6) : les photos du premier critère sont décrites d'abord, puis celles
/// du deuxième, etc. Ensuite, selon <see cref="StopAfterRules"/>, l'IA continue avec les autres photos ou s'arrête.
/// </summary>
public sealed record PriorityQueue
{
    public List<PriorityRule> Rules { get; init; } = [];

    /// <summary>S'arrêter quand les photos des critères sont décrites (sinon : continuer avec les autres).</summary>
    public bool StopAfterRules { get; init; }

    [JsonIgnore]
    public bool IsEmpty => Rules.Count == 0;

    public static readonly PriorityQueue None = new();

    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault };

    public PriorityQueue DeepCopy() => JsonSerializer.Deserialize<PriorityQueue>(JsonSerializer.Serialize(this, Json), Json) ?? new PriorityQueue();
}

/// <summary>Une file de priorités enregistrée sous un nom.</summary>
public sealed record PriorityPreset(string Name, PriorityQueue Queue);

/// <summary>Photo en attente de description, avec ce qu'il faut pour la classer.</summary>
public sealed record PendingPhoto(long Id, string Path, DateTimeOffset? TakenAt);

/// <summary>Ordre obtenu : les photos à décrire, et combien d'entre elles répondent à chaque critère.</summary>
public sealed record PriorityPlan(IReadOnlyList<string> Paths, IReadOnlyList<int> PerRule, int Others);

public static class DescriptionPriority
{
    /// <summary>
    /// Classe les photos en attente : celles du premier critère d'abord, puis du deuxième… ; les autres ensuite dans
    /// l'ordre reçu, sauf si la file demande de s'arrêter. <paramref name="matches"/> donne, pour chaque critère,
    /// les photos de la base qui y répondent.
    /// </summary>
    public static PriorityPlan Order(IReadOnlyList<PendingPhoto> pending, PriorityQueue queue, Func<PriorityRule, IReadOnlySet<long>> matches)
    {
        if (queue.IsEmpty) return new PriorityPlan(pending.Select(p => p.Path).ToList(), [], pending.Count);
        var taken = new HashSet<long>();
        var ordered = new List<string>();
        var perRule = new List<int>();
        foreach (var rule in queue.Rules)
        {
            var set = matches(rule);
            var group = pending.Select((p, i) => (p, i)).Where(x => !taken.Contains(x.p.Id) && set.Contains(x.p.Id)).ToList();
            IEnumerable<(PendingPhoto p, int i)> sorted = rule.Order switch
            {
                PriorityOrder.NewestTaken => group.OrderBy(x => x.p.TakenAt is null ? 1 : 0).ThenByDescending(x => x.p.TakenAt).ThenBy(x => x.i),
                PriorityOrder.OldestTaken => group.OrderBy(x => x.p.TakenAt is null ? 1 : 0).ThenBy(x => x.p.TakenAt).ThenBy(x => x.i),
                PriorityOrder.RecentlyAdded => group.OrderByDescending(x => x.p.Id),
                _ => group.OrderBy(x => rule.PhotoIds.Count > 0 ? IndexOf(rule.PhotoIds, x.p.Id) : x.i),
            };
            foreach (var (p, _) in sorted)
            {
                taken.Add(p.Id);
                ordered.Add(p.Path);
            }
            perRule.Add(group.Count);
        }
        var others = pending.Where(p => !taken.Contains(p.Id)).ToList();
        if (!queue.StopAfterRules) ordered.AddRange(others.Select(p => p.Path));
        return new PriorityPlan(ordered, perRule, queue.StopAfterRules ? others.Count : 0);
    }

    private static int IndexOf(List<long> ids, long id)
    {
        var i = ids.IndexOf(id);
        return i < 0 ? int.MaxValue : i;
    }
}
