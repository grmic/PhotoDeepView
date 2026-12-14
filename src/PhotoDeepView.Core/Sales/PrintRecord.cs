using System.Globalization;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Sales;

/// <summary>Nature d'une ligne du suivi : un tirage fait, ou une vente.</summary>
public enum PrintKind
{
    Print = 0,
    Sale = 1,
}

/// <summary>Un tirage ou une vente d'une photo.</summary>
public sealed record PrintRecord
{
    public long Id { get; init; }
    public long PhotoId { get; init; }
    public PrintKind Kind { get; init; }
    public DateOnly? Date { get; init; }

    /// <summary>Format (« 30 × 40 cm »).</summary>
    public string Format { get; init; } = string.Empty;

    /// <summary>Papier ou support (« Hahnemühle Photo Rag », « dibond »).</summary>
    public string Support { get; init; } = string.Empty;

    /// <summary>Numéro dans l'édition limitée (3 dans « 3/10 »), s'il y en a une.</summary>
    public int? EditionNumber { get; init; }

    /// <summary>Taille de l'édition limitée (10 dans « 3/10 »).</summary>
    public int? EditionSize { get; init; }

    public int Quantity { get; init; } = 1;

    /// <summary>Prix total de la ligne (null si non renseigné).</summary>
    public decimal? Price { get; init; }

    public string Currency { get; init; } = string.Empty;

    /// <summary>Acheteur ou destinataire (gardé uniquement dans la base, sur l'ordinateur).</summary>
    public string Client { get; init; } = string.Empty;

    /// <summary>Lieu ou occasion : galerie, exposition, site, salon…</summary>
    public string Place { get; init; } = string.Empty;

    public string Note { get; init; } = string.Empty;

    public string KindLabel => Kind == PrintKind.Sale ? L.T("Vente") : L.T("Tirage");

    public string EditionLabel => EditionNumber is { } n ? (EditionSize is { } size ? $"{n}/{size}" : $"{n}") : string.Empty;

    /// <summary>Résumé sur une ligne (« Vente · 2025-03-14 · 30 × 40 cm · 3/10 · 450 CHF · Galerie X »).
    /// Sans <paramref name="includePrivate"/>, ni prix ni acheteur : c'est la forme exportée par défaut.</summary>
    public string Summary(CultureInfo culture, bool includePrivate = true)
    {
        var parts = new List<string> { KindLabel };
        if (Date is { } d) parts.Add(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        if (Quantity > 1) parts.Add(L.F("{0} ex.", Quantity));
        if (Format.Length > 0) parts.Add(Format);
        if (Support.Length > 0) parts.Add(Support);
        if (EditionLabel.Length > 0) parts.Add(EditionLabel);
        if (includePrivate && Price is { } p) parts.Add(FormatPrice(p, Currency, culture));
        if (Place.Length > 0) parts.Add(Place);
        if (includePrivate && Client.Length > 0) parts.Add(Client);
        return string.Join(" · ", parts);
    }

    /// <summary>Prix et acheteur seuls (« 450 CHF · A. Martin »), pour l'attribut d'export à cocher exprès.</summary>
    public string PrivateSummary(CultureInfo culture)
    {
        var parts = new List<string>();
        if (Price is { } p) parts.Add(FormatPrice(p, Currency, culture));
        if (Client.Length > 0) parts.Add(Client);
        return parts.Count == 0 ? string.Empty : string.Join(" · ", parts.Prepend(KindLabel + (Date is { } d ? " " + d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty)));
    }

    public static string FormatPrice(decimal price, string currency, CultureInfo culture) =>
        (price.ToString(price == Math.Round(price) ? "#,0" : "#,0.00", culture) + " " + currency).Trim();
}

/// <summary>Totaux du suivi des tirages et ventes.</summary>
public sealed record SalesSummary(int Prints, int Sales, int PhotosSold, IReadOnlyDictionary<string, decimal> RevenueByCurrency,
    IReadOnlyList<(int Year, int Sales, IReadOnlyDictionary<string, decimal> Revenue)> ByYear)
{
    public static SalesSummary From(IEnumerable<PrintRecord> records)
    {
        var list = records.ToList();
        var sales = list.Where(r => r.Kind == PrintKind.Sale).ToList();
        static IReadOnlyDictionary<string, decimal> Revenue(IEnumerable<PrintRecord> rows) =>
            rows.Where(r => r.Price is not null).GroupBy(r => r.Currency.Trim().ToUpperInvariant())
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Sum(r => r.Price!.Value));
        return new SalesSummary(
            list.Where(r => r.Kind == PrintKind.Print).Sum(r => r.Quantity),
            sales.Sum(r => r.Quantity),
            sales.Select(r => r.PhotoId).Distinct().Count(),
            Revenue(sales),
            sales.Where(r => r.Date is not null).GroupBy(r => r.Date!.Value.Year).OrderByDescending(g => g.Key)
                .Select(g => (g.Key, g.Sum(r => r.Quantity), Revenue(g))).ToList());
    }
}

/// <summary>Contrôles d'une édition limitée : numéros en double, numéro au-delà de la taille, édition épuisée.</summary>
public static class EditionCheck
{
    /// <summary>Avertissements pour les lignes d'une photo (vides si tout est cohérent).</summary>
    public static IReadOnlyList<string> Warnings(IEnumerable<PrintRecord> records)
    {
        var warnings = new List<string>();
        var numbered = records.Where(r => r.EditionNumber is not null).ToList();
        foreach (var group in numbered.GroupBy(r => (r.Format.Trim().ToUpperInvariant(), r.EditionNumber)))
        {
            var sold = group.Where(r => r.Kind == PrintKind.Sale).ToList();
            if (sold.Count > 1) warnings.Add(L.F("Le numéro {0} est vendu {1} fois.", FormatLabel(group.First()), sold.Count));
        }
        foreach (var r in numbered.Where(r => r.EditionSize is { } size && r.EditionNumber > size))
        {
            warnings.Add(L.F("Le numéro {0} dépasse la taille de l'édition.", FormatLabel(r)));
        }
        foreach (var group in numbered.Where(r => r.EditionSize is not null && r.Kind == PrintKind.Sale)
                     .GroupBy(r => (r.Format.Trim().ToUpperInvariant(), r.EditionSize)))
        {
            var size = group.Key.EditionSize!.Value;
            var sold = group.Select(r => r.EditionNumber).Distinct().Count();
            if (sold >= size) warnings.Add(L.F("Édition épuisée : {0} sur {1} vendus{2}.", sold, size, group.First().Format.Length > 0 ? " (" + group.First().Format + ")" : string.Empty));
        }
        return warnings;
    }

    private static string FormatLabel(PrintRecord r) => r.EditionLabel + (r.Format.Length > 0 ? " (" + r.Format + ")" : string.Empty);
}
