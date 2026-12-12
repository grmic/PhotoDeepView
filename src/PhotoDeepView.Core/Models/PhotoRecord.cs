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
    public PhotoStatus Status { get; init; } = PhotoStatus.Discovered;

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
