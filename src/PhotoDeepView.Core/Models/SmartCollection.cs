namespace PhotoDeepView.Core.Models;

/// <summary>
/// Collection intelligente : une recherche enregistrée sous un nom. Ses photos ne sont pas figées : elle est refaite
/// à chaque ouverture, donc elle inclut les photos indexées ou modifiées depuis.
/// </summary>
/// <param name="NaturalLanguage">Recherche en langage naturel (sinon : recherche classique, en temps réel).</param>
/// <param name="Precision">Cran du curseur de précision (0 à 4) pour une recherche en langage naturel.</param>
public sealed record SmartCollection(long Id, string Name, string Query, bool NaturalLanguage, int Precision, DateTimeOffset CreatedUtc)
{
    /// <summary>Filtre « Emplacements » enregistré avec la recherche ; null : tous les emplacements.</summary>
    public Locations.LocationFilter? Locations { get; init; }

    /// <summary>Critères techniques de la recherche avancée (2.6) ; null : aucun.</summary>
    public Search.TechnicalFilter? Technical { get; init; }
}
