using System.Globalization;

namespace PhotoDeepView.Core.ColorAnalysis;

/// <summary>Une couleur dominante d'une photo et la part de l'image qu'elle occupe (0 à 1).</summary>
public readonly record struct DominantColor(byte R, byte G, byte B, double Share)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public Lab ToLab() => Lab.FromRgb(R, G, B);
}

/// <summary>Couleur dans l'espace CIELAB (D65) : les distances y suivent à peu près la perception.</summary>
public readonly record struct Lab(double L, double A, double B)
{
    public static Lab FromRgb(byte r, byte g, byte b)
    {
        static double Lin(byte c)
        {
            var v = c / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        double rl = Lin(r), gl = Lin(g), bl = Lin(b);
        var x = (0.4124 * rl + 0.3576 * gl + 0.1805 * bl) / 0.95047;
        var y = 0.2126 * rl + 0.7152 * gl + 0.0722 * bl;
        var z = (0.0193 * rl + 0.1192 * gl + 0.9505 * bl) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        double fx = F(x), fy = F(y), fz = F(z);
        return new Lab(116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    /// <summary>Écart perçu (ΔE 1976) : sous 10 les couleurs se ressemblent, au-delà de 30 elles sont nettement différentes.</summary>
    public double DistanceTo(Lab other) =>
        Math.Sqrt((L - other.L) * (L - other.L) + (A - other.A) * (A - other.A) + (B - other.B) * (B - other.B));

    /// <summary>Saturation perçue (chroma).</summary>
    public double Chroma => Math.Sqrt(A * A + B * B);
}

/// <summary>
/// Couleurs dominantes d'une image (k-moyennes dans l'espace Lab, sur l'image réduite), calculées en local avec
/// l'empreinte visuelle. Sert à la recherche par couleur et à la pastille de couleurs de la fiche.
/// </summary>
public static class DominantColors
{
    public const int MaxColors = 6;
    private const double MinShare = 0.03;
    private const double MergeDistance = 12;

    public static IReadOnlyList<DominantColor> FromRgb(ReadOnlySpan<byte> rgb, int width, int height)
    {
        var n = width * height;
        if (n == 0 || rgb.Length < n * 3) return [];
        // Échantillon régulier d'au plus 4096 pixels.
        var step = Math.Max(1, n / 4096);
        var samples = new List<(Lab Lab, byte R, byte G, byte B)>(n / step + 1);
        for (var i = 0; i < n; i += step)
        {
            byte r = rgb[3 * i], g = rgb[3 * i + 1], b = rgb[3 * i + 2];
            samples.Add((Lab.FromRgb(r, g, b), r, g, b));
        }

        // Centres de départ répartis sur l'échantillon trié par luminosité puis teinte (déterministe).
        const int k = 8;
        var sorted = samples.OrderBy(s => Math.Round(s.Lab.L / 10)).ThenBy(s => Math.Atan2(s.Lab.B, s.Lab.A)).ToList();
        var centers = Enumerable.Range(0, k).Select(i => sorted[Math.Min(sorted.Count - 1, (int)((i + 0.5) * sorted.Count / k))].Lab).ToArray();
        var assign = new int[samples.Count];
        for (var iteration = 0; iteration < 12; iteration++)
        {
            var changed = false;
            for (var i = 0; i < samples.Count; i++)
            {
                var best = 0;
                var bestDistance = double.MaxValue;
                for (var c = 0; c < k; c++)
                {
                    var d = samples[i].Lab.DistanceTo(centers[c]);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = c;
                    }
                }
                if (assign[i] != best || iteration == 0)
                {
                    changed |= assign[i] != best;
                    assign[i] = best;
                }
            }
            for (var c = 0; c < k; c++)
            {
                double l = 0, a = 0, bb = 0;
                var count = 0;
                for (var i = 0; i < samples.Count; i++)
                {
                    if (assign[i] != c) continue;
                    l += samples[i].Lab.L;
                    a += samples[i].Lab.A;
                    bb += samples[i].Lab.B;
                    count++;
                }
                if (count > 0) centers[c] = new Lab(l / count, a / count, bb / count);
            }
            if (!changed && iteration > 0) break;
        }

        // Chaque groupe : couleur moyenne en RVB (fidèle à l'image) et part des pixels.
        var groups = Enumerable.Range(0, k).Select(c =>
        {
            var members = Enumerable.Range(0, samples.Count).Where(i => assign[i] == c).ToList();
            if (members.Count == 0) return (Color: default(DominantColor), Lab: default(Lab), Count: 0);
            var r = (byte)Math.Round(members.Average(i => samples[i].R));
            var g = (byte)Math.Round(members.Average(i => samples[i].G));
            var b = (byte)Math.Round(members.Average(i => samples[i].B));
            return (Color: new DominantColor(r, g, b, (double)members.Count / samples.Count), Lab: centers[c], Count: members.Count);
        }).Where(x => x.Count > 0).OrderByDescending(x => x.Count).ToList();

        // Groupes trop proches fusionnés dans le plus grand.
        var kept = new List<(DominantColor Color, Lab Lab)>();
        foreach (var group in groups)
        {
            var index = kept.FindIndex(x => x.Lab.DistanceTo(group.Lab) < MergeDistance);
            if (index >= 0) kept[index] = (kept[index].Color with { Share = kept[index].Color.Share + group.Color.Share }, kept[index].Lab);
            else kept.Add((group.Color, group.Lab));
        }
        return kept.Where(x => x.Color.Share >= MinShare).OrderByDescending(x => x.Color.Share).Take(MaxColors)
            .Select(x => x.Color with { Share = Math.Round(x.Color.Share, 3) }).ToList();
    }

    /// <summary>Format de stockage : « RRGGBB:0.412;… ».</summary>
    public static string Serialize(IEnumerable<DominantColor> colors) =>
        string.Join(';', colors.Select(c => $"{c.R:X2}{c.G:X2}{c.B:X2}:{c.Share.ToString("0.###", CultureInfo.InvariantCulture)}"));

    public static IReadOnlyList<DominantColor> Parse(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return [];
        var list = new List<DominantColor>();
        foreach (var part in stored.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split(':');
            if (pieces.Length != 2 || pieces[0].Length != 6
                || !int.TryParse(pieces[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
                || !double.TryParse(pieces[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var share)) continue;
            list.Add(new DominantColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, share));
        }
        return list;
    }

    /// <summary>Lit « #RRGGBB » ou « RRGGBB » ; null si le texte n'est pas une couleur.</summary>
    public static DominantColor? ParseHex(string? text)
    {
        var hex = text?.Trim().TrimStart('#');
        if (hex is not { Length: 6 } || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)) return null;
        return new DominantColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 1);
    }
}

/// <summary>Recherche des photos où une couleur domine.</summary>
public static class ColorSearch
{
    /// <summary>Écart au-delà duquel une couleur ne compte plus du tout.</summary>
    public const double MaxDistance = 28;

    /// <summary>
    /// Part de la photo occupée par des couleurs proches de la couleur cherchée (0 à 1) : chaque couleur dominante
    /// compte pour sa part, d'autant moins qu'elle s'éloigne de la couleur cherchée.
    /// </summary>
    public static double Score(IReadOnlyList<DominantColor> colors, Lab target)
    {
        double score = 0;
        foreach (var c in colors)
        {
            var d = c.ToLab().DistanceTo(target);
            if (d >= MaxDistance) continue;
            score += c.Share * (d <= 8 ? 1 : 1 - (d - 8) / (MaxDistance - 8));
        }
        return Math.Min(1, score);
    }

    /// <summary>Photos classées par part de la couleur cherchée, au-dessus de la part minimale.</summary>
    public static IReadOnlyList<(long Id, double Share)> Find(IEnumerable<(long Id, IReadOnlyList<DominantColor> Colors)> photos,
        DominantColor target, double minShare = 0.1, int limit = 500)
    {
        var lab = target.ToLab();
        return photos.Select(p => (p.Id, Share: Score(p.Colors, lab)))
            .Where(p => p.Share >= minShare)
            .OrderByDescending(p => p.Share).ThenBy(p => p.Id)
            .Take(limit).ToList();
    }

    /// <summary>Couleurs proposées dans la fenêtre de recherche (nom français, traduit à l'affichage).</summary>
    public static IReadOnlyList<(string Name, string Hex)> Palette { get; } =
    [
        ("Rouge", "#C8302C"), ("Orange", "#E8822A"), ("Jaune", "#E9C83A"), ("Vert clair", "#8CC152"),
        ("Vert", "#3E7A3A"), ("Turquoise", "#2AA198"), ("Bleu ciel", "#6CB4E4"), ("Bleu", "#2F5DA8"),
        ("Bleu nuit", "#1B2A4A"), ("Violet", "#7B4FA0"), ("Rose", "#E07AA5"), ("Marron", "#7A4E2D"),
        ("Beige", "#D8C3A0"), ("Blanc", "#F4F4F2"), ("Gris", "#8A8A8A"), ("Noir", "#141414"),
    ];
}
