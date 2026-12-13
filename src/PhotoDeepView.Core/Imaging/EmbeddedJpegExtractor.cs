namespace PhotoDeepView.Core.Imaging;

/// <summary>
/// Retrouve le plus grand aperçu JPEG intégré dans un fichier RAW (CR2, CR3, NEF, ARW, DNG, RAF, ORF, RW2…).
/// Presque tous les boîtiers enregistrent un JPEG pleine taille ou presque, ce qui évite de développer le RAW.
/// On parcourt les octets à la recherche d'un début de JPEG (FF D8 FF), puis on suit sa structure
/// jusqu'à la fin (FF D9). Seuls les JPEG classiques (SOF0/1/2) sont retenus : les données RAW
/// compressées en « JPEG sans perte » (SOF3) sont ignorées.
/// </summary>
public static class EmbeddedJpegExtractor
{
    public sealed record JpegCandidate(int Offset, int Length, int Width, int Height);

    /// <summary>Le plus grand aperçu trouvé, ou null s'il n'y en a pas (ou s'il est plus petit que <paramref name="minLongSide"/>).</summary>
    public static byte[]? ExtractLargest(ReadOnlySpan<byte> file, int minLongSide = 1000)
    {
        JpegCandidate? best = null;
        foreach (var c in FindAll(file))
        {
            if (Math.Max(c.Width, c.Height) >= minLongSide && (best is null || c.Width * (long)c.Height > best.Width * (long)best.Height))
            {
                best = c;
            }
        }
        return best is null ? null : file.Slice(best.Offset, best.Length).ToArray();
    }

    public static List<JpegCandidate> FindAll(ReadOnlySpan<byte> file)
    {
        var results = new List<JpegCandidate>();
        var pos = 0;
        while (pos < file.Length - 3)
        {
            var idx = file[pos..].IndexOf(Soi);
            if (idx < 0)
            {
                break;
            }
            var start = pos + idx;
            if (TryParse(file, start, out var candidate))
            {
                results.Add(candidate);
                pos = start + candidate.Length;
            }
            else
            {
                pos = start + 2;
            }
        }
        return results;
    }

    private static ReadOnlySpan<byte> Soi => [0xFF, 0xD8, 0xFF];

    private static bool TryParse(ReadOnlySpan<byte> f, int start, out JpegCandidate candidate)
    {
        candidate = null!;
        int width = 0, height = 0;
        var p = start + 2;
        while (p + 4 <= f.Length)
        {
            if (f[p] != 0xFF)
            {
                return false;
            }
            var marker = f[p + 1];
            if (marker == 0xFF) { p++; continue; }               // octets de remplissage
            if (marker is >= 0xD0 and <= 0xD7 or 0x01) { p += 2; continue; } // marqueurs sans longueur
            if (marker == 0xD9) { return false; }                 // EOI avant les données

            var segLen = (f[p + 2] << 8) | f[p + 3];
            if (segLen < 2 || p + 2 + segLen > f.Length)
            {
                return false;
            }

            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                if (segLen < 7) return false;
                height = (f[p + 5] << 8) | f[p + 6];
                width = (f[p + 7] << 8) | f[p + 8];
            }
            else if (marker is 0xC3 or (>= 0xC5 and <= 0xC7) or (>= 0xC9 and <= 0xCB) or (>= 0xCD and <= 0xCF))
            {
                return false; // JPEG sans perte ou arithmétique : données RAW, pas un aperçu
            }

            p += 2 + segLen;

            if (marker == 0xDA) // SOS : les données compressées suivent, jusqu'à FF D9
            {
                if (width == 0 || height == 0) return false;
                while (p + 1 < f.Length)
                {
                    var next = f[p..].IndexOf((byte)0xFF);
                    if (next < 0 || p + next + 1 >= f.Length) return false;
                    p += next;
                    var m = f[p + 1];
                    if (m == 0xD9)
                    {
                        candidate = new JpegCandidate(start, p + 2 - start, width, height);
                        return true;
                    }
                    if (m == 0x00 || m is >= 0xD0 and <= 0xD7 || m == 0xFF) { p += m == 0xFF ? 1 : 2; continue; }
                    break; // un autre segment (JPEG progressif : nouveau SOS, DHT…)
                }
            }
        }
        return false;
    }
}
