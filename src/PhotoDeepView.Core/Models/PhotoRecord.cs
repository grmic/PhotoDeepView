using PhotoDeepView.Core.Localization;
namespace PhotoDeepView.Core.Models;

/// <summary>Une photo indexée, telle qu'elle est stockée dans la base.</summary>
public sealed record PhotoRecord
{
    public long Id { get; init; }
    public required string Path { get; init; }
    public required string Sha256 { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset ModifiedUtc { get; init; }
    public DateTimeOffset? TakenAt { get; init; }
    public string? CameraModel { get; init; }
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    public string? Description { get; init; }
    public string? DescriptionLanguage { get; init; }
    public string? DescriptionModel { get; init; }

    /// <summary>Consigne envoyée au modèle pour rédiger la description.</summary>
    public string? DescriptionPrompt { get; init; }

    /// <summary>Date à laquelle le modèle a rédigé la description.</summary>
    public DateTimeOffset? DescribedUtc { get; init; }

    /// <summary>2.11.1 : date de la première indexation (null pour une fiche qui n'est pas lue dans la base).</summary>
    public DateTimeOffset? IndexedUtc { get; init; }
    public PhotoStatus Status { get; init; } = PhotoStatus.Discovered;

    /// <summary>Couleur, noir et blanc ou monochrome viré.</summary>
    public ColorMode ColorMode { get; init; } = ColorMode.Unknown;

    /// <summary>L'utilisateur a modifié la fiche : une réindexation ne doit pas écraser ses changements.</summary>
    public bool UserEdited { get; init; }

    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Étapes du traitement d'une photo. La file reprend là où elle s'est arrêtée.</summary>
public enum PhotoStatus
{
    Discovered = 0,
    MetadataExtracted = 1,
    Described = 2,
    Failed = 9,
}

/// <summary>Rendu colorimétrique d'une photo.</summary>
public enum ColorMode
{
    /// <summary>Pas encore analysée.</summary>
    Unknown = 0,
    Color = 1,
    BlackAndWhite = 2,

    /// <summary>Monochrome teinté : sépia, cyanotype, virage sélénium…</summary>
    Toned = 3,
}

public static class ColorModeExtensions
{
    public static string ToFrench(this ColorMode mode) => mode switch
    {
        ColorMode.Color => L.T("Couleur"),
        ColorMode.BlackAndWhite => L.T("Noir et blanc"),
        ColorMode.Toned => L.T("Monochrome viré (sépia…)"),
        _ => L.T("Non analysée"),
    };
}
