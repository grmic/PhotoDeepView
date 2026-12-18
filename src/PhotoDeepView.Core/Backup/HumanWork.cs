using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhotoDeepView.Core.Backup;

/// <summary>
/// Travail humain (2.6) : tout ce que l'utilisateur a fait lui-même et qu'une réindexation ne peut pas recréer
/// (noms des personnes, fiches et inventaires corrigés, réponses du chat gardées, séries, mots-clés, tirages et ventes,
/// textes de publication, traductions corrigées, collections, exclusions). Fichier JSON lisible, où chaque photo est
/// reconnue par l'empreinte de son contenu (SHA-256) plutôt que par son chemin, pour être réappliqué après une
/// reconstruction complète de la base ou sur un autre ordinateur. Les descriptions de l'IA n'y sont pas : elles se refont.
/// </summary>
public sealed record HumanWorkFile
{
    public const string FormatName = "PhotoDeepView-travail-humain";
    public const int CurrentVersion = 1;

    public string Format { get; init; } = FormatName;
    public int Version { get; init; } = CurrentVersion;
    public DateTimeOffset? ExportedUtc { get; init; }
    public string? AppVersion { get; init; }

    /// <summary>Nom de la base d'origine (sans le dossier).</summary>
    public string? Database { get; init; }

    public List<HumanWorkPhoto> Photos { get; init; } = [];
    public List<string> Persons { get; init; } = [];
    public List<HumanWorkSeries> Series { get; init; } = [];
    public List<HumanWorkKeyword> KeywordTree { get; init; } = [];
    public List<HumanWorkAlias> KeywordAliases { get; init; } = [];
    public List<HumanWorkCollection> Collections { get; init; } = [];
    public List<string> Exclusions { get; init; } = [];

    /// <summary>2.7 : requêtes du langage de filtres enregistrées (forme neutre).</summary>
    public List<HumanWorkQuery> SavedQueries { get; init; } = [];

    [JsonIgnore]
    public bool IsEmpty => Photos.Count == 0 && Persons.Count == 0 && Series.Count == 0 && KeywordTree.Count == 0
                           && KeywordAliases.Count == 0 && Collections.Count == 0 && Exclusions.Count == 0 && SavedQueries.Count == 0;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // accents lisibles dans le fichier
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Lit un fichier de travail humain ; refuse un autre format ou une version plus récente.</summary>
    public static HumanWorkFile Parse(string json)
    {
        HumanWorkFile? file;
        try
        {
            file = JsonSerializer.Deserialize<HumanWorkFile>(json, Json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(Localization.L.T("Ce fichier n'est pas une sauvegarde du travail humain de PhotoDeepView."), ex);
        }
        if (file is null || file.Format != FormatName)
        {
            throw new InvalidDataException(Localization.L.T("Ce fichier n'est pas une sauvegarde du travail humain de PhotoDeepView."));
        }
        if (file.Version > CurrentVersion)
        {
            throw new InvalidDataException(Localization.L.T("Cette sauvegarde vient d'une version plus récente de PhotoDeepView : mettez l'application à jour."));
        }
        return file;
    }

    public static HumanWorkFile Load(string path) => Parse(File.ReadAllText(path));
}

/// <summary>Une photo et le travail fait sur elle. <see cref="Ref"/> la désigne dans les séries du même fichier.</summary>
public sealed record HumanWorkPhoto
{
    public int Ref { get; init; }
    public required string Sha256 { get; init; }
    public required string Path { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset? TakenAt { get; init; }

    /// <summary>Champs de la fiche modifiés à la main (null si la fiche n'a pas été modifiée).</summary>
    public HumanWorkRecord? Edited { get; init; }

    /// <summary>Inventaire des éléments visibles corrigé à la main (format de la base).</summary>
    public string? Elements { get; init; }

    /// <summary>Nature de l'image choisie à la main (identifiant neutre : photo, illustration…), 2.10.</summary>
    public string? Nature { get; init; }

    public List<HumanWorkAnnotation>? Annotations { get; init; }
    public List<HumanWorkFace>? Faces { get; init; }

    /// <summary>Mots-clés ajoutés à la main, chacun avec sa hiérarchie (« Lieux », « Suisse »).</summary>
    public List<string[]>? Keywords { get; init; }

    public List<Sales.PrintRecord>? Prints { get; init; }
    public List<HumanWorkText>? PublishTexts { get; init; }
    public List<HumanWorkText>? Translations { get; init; }

    [JsonIgnore]
    public string FileName => System.IO.Path.GetFileName(Path.Replace('\\', '/'));
}

public sealed record HumanWorkRecord(string? Description, DateTimeOffset? TakenAt, string? CameraModel, double? Latitude, double? Longitude,
    Models.ColorMode ColorMode);

public sealed record HumanWorkAnnotation(string Title, string Prompt, string Content, string? Model, DateTimeOffset CreatedUtc);

/// <summary>Un visage nommé ou écarté par l'utilisateur, avec sa place dans l'image (0 à 1).</summary>
public sealed record HumanWorkFace(float X, float Y, float W, float H, string? Person, bool Ignored);

/// <summary>Texte de publication (Kind = légende…) ou traduction corrigée (Kind null).</summary>
public sealed record HumanWorkText(string? Kind, string Language, string Text, string? Model);

public sealed record HumanWorkSeries(string Name, string Note, DateTimeOffset CreatedUtc, List<int> Photos);

/// <summary>Mot-clé rangé ou créé par l'utilisateur, avec son chemin dans le thésaurus.</summary>
public sealed record HumanWorkKeyword(string[] Path);

/// <summary>Ancien nom d'un mot-clé renommé ou fusionné (Target), ou mot-clé écarté (Target null).</summary>
public sealed record HumanWorkAlias(string Alias, string[]? Target);

public sealed record HumanWorkCollection(string Name, string Query, bool NaturalLanguage, int Precision, string? Locations, string? Technical);

/// <summary>Ce qu'une réapplication a trouvé (aperçu) ou fait.</summary>
/// <summary>Requête de filtres enregistrée, en forme neutre (« ? person:Marie AND rating&gt;=4 »).</summary>
public sealed record HumanWorkQuery(string Name, string Query);

public sealed record HumanWorkReport
{
    public int Photos { get; init; }
    public int BySha256 { get; init; }
    public int ByPath { get; init; }
    public int ByName { get; init; }
    public IReadOnlyList<string> Unmatched { get; init; } = [];

    /// <summary>Fiches déjà modifiées à la main dans la base, avec d'autres valeurs que dans le fichier.</summary>
    public int Conflicts { get; init; }

    public int Applied { get; init; }

    /// <summary>Noms de visages gardés en attente : ils seront posés quand les visages auront été détectés.</summary>
    public int PendingFaces { get; init; }

    public int Series { get; init; }
    public int Collections { get; init; }
    public int Persons { get; init; }

    public int Matched => BySha256 + ByPath + ByName;
}
