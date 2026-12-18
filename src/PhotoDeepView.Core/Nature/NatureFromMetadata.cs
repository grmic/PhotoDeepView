using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Nature;

/// <summary>
/// Nature d'une image d'après ses métadonnées et son fichier, sans IA (passe rapide) : appareil photo dans l'EXIF,
/// type de source IPTC, signature C2PA, logiciel créateur, format, nom de fichier, taille d'écran.
/// </summary>
public static partial class NatureFromMetadata
{
    private static readonly string[] RawExtensions =
        [".cr2", ".cr3", ".crw", ".nef", ".nrw", ".arw", ".srf", ".sr2", ".raf", ".orf", ".rw2", ".pef", ".dng", ".srw", ".x3f", ".3fr", ".iiq", ".rwl", ".erf", ".mos", ".kdc"];

    private static readonly string[] VectorExtensions = [".svg", ".ai", ".eps", ".cdr"];

    /// <summary>Générateurs d'images IA (logiciel ou texte joint au fichier).</summary>
    private static readonly string[] Generators =
        ["midjourney", "dall-e", "dall·e", "dalle", "stable diffusion", "stablediffusion", "novelai", "comfyui", "automatic1111", "invokeai",
         "adobe firefly", "firefly", "imagen", "leonardo.ai", "ideogram", "flux.1", "chatgpt", "gpt-4o", "nano banana", "gemini"];

    /// <summary>Logiciels d'illustration et de graphisme.</summary>
    private static readonly string[] IllustrationSoftware =
        ["procreate", "illustrator", "inkscape", "coreldraw", "affinity designer", "clip studio", "medibang", "ibis paint", "ibispaint",
         "sketchbook", "paint tool sai", "painttool sai", "canva", "figma", "vectornator", "linearity", "krita", "aseprite", "pixelmator pro designer"];

    /// <summary>Logiciels de peinture numérique.</summary>
    private static readonly string[] PaintingSoftware = ["artrage", "rebelle", "corel painter", "adobe fresco", "fresco"];

    private static readonly string[] ScannerWords =
        ["scansnap", "vuescan", "silverfast", "epson scan", "scangear", "canoscan", "naps2", "perfection", "plustek", "scanner"];

    private static readonly string[] ScreenshotNames =
        ["screenshot", "screen shot", "capture d'écran", "capture d’écran", "capture d'ecran", "bildschirmfoto", "schermafbeelding", "captura de pantalla"];

    /// <summary>Tailles d'écran courantes (ordinateurs et téléphones), dans les deux sens.</summary>
    private static readonly HashSet<(int, int)> ScreenSizes = BuildScreenSizes();

    private static HashSet<(int, int)> BuildScreenSizes()
    {
        (int, int)[] sizes =
        [
            (1280, 720), (1280, 800), (1366, 768), (1440, 900), (1536, 864), (1600, 900), (1680, 1050), (1920, 1080), (1920, 1200),
            (2048, 1152), (2560, 1080), (2560, 1440), (2560, 1600), (2880, 1800), (3024, 1964), (3440, 1440), (3456, 2234), (3840, 2160),
            (2732, 2048), (2388, 1668), (2360, 1640), (2266, 1488), (2224, 1668), (2160, 1620), (2048, 1536),
            (750, 1334), (828, 1792), (1080, 1920), (1080, 2340), (1080, 2400), (1125, 2436), (1170, 2532), (1179, 2556), (1242, 2208),
            (1242, 2688), (1284, 2778), (1290, 2796), (1206, 2622), (1320, 2868), (1440, 3088), (1440, 3200),
        ];
        var set = new HashSet<(int, int)>();
        foreach (var (w, h) in sizes)
        {
            set.Add((w, h));
            set.Add((h, w));
        }
        return set;
    }

    /// <summary>Balises lues par le classement : seules celles-ci sont relues dans la base pour les photos déjà indexées.</summary>
    public static readonly IReadOnlyList<string> Tags =
    [
        "Make", "Model", "Exposure Time", "F-Number", "ISO Speed Ratings", "Focal Length",
        "Software", "xmp:CreatorTool", "Creator Tool", "Textual Data", "Comment", "User Comment", "exif:UserComment",
        "Originating Program", "Host Computer", "Image Width", "Image Height", "Exif Image Width", "Exif Image Height",
        "Iptc4xmpExt:DigitalSourceType", "Digital Source Type",
    ];

    /// <summary>Le meilleur indice des métadonnées, ou null si elles ne disent rien.</summary>
    public static NatureClue? Classify(string path, IReadOnlyList<MetadataEntry> entries, C2paProbe.Result? c2pa = null)
    {
        var clues = Clues(path, entries, c2pa).ToList();
        return clues.Count == 0 ? null : clues.OrderByDescending(c => c.Confidence).First();
    }

    internal static IEnumerable<NatureClue> Clues(string path, IReadOnlyList<MetadataEntry> entries, C2paProbe.Result? c2pa)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var fileName = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();

        if (c2pa is { AiGenerated: true }) yield return Clue(ImageNature.AiGenerated, 0.97, "c2pa");

        if (Value(entries, "Iptc4xmpExt:DigitalSourceType", "Digital Source Type") is { } source)
        {
            var code = source.TrimEnd('/');
            code = code[(code.LastIndexOf('/') + 1)..];
            var nature = code switch
            {
                "trainedAlgorithmicMedia" or "compositeWithTrainedAlgorithmicMedia" or "algorithmicMedia" or "compositeSynthetic" => ImageNature.AiGenerated,
                "digitalCapture" or "computationalCapture" or "negativeFilm" or "positiveFilm" or "print" or "compositeCapture" => ImageNature.Photo,
                "digitalArt" or "digitalCreation" or "virtualRecording" => ImageNature.Illustration,
                "screenCapture" => ImageNature.Screenshot,
                _ => ImageNature.Unknown,
            };
            if (nature != ImageNature.Unknown) yield return Clue(nature, 0.95, "source:" + code);
        }

        if (RawExtensions.Contains(extension)) yield return Clue(ImageNature.Photo, 0.95, "raw:" + extension.TrimStart('.').ToUpperInvariant());
        if (VectorExtensions.Contains(extension)) yield return Clue(ImageNature.Illustration, 0.85, "vector:" + extension.TrimStart('.').ToUpperInvariant());

        var make = Value(entries, "Make");
        var model = Value(entries, "Model");
        var exposure = Value(entries, "Exposure Time", "F-Number", "ISO Speed Ratings", "Focal Length");
        var tools = Haystack(entries);

        if (Find(tools, Generators) is { } generator) yield return Clue(ImageNature.AiGenerated, 0.9, "generator:" + generator);
        else if (tools.Contains("steps:", StringComparison.Ordinal) && tools.Contains("sampler:", StringComparison.Ordinal))
        {
            yield return Clue(ImageNature.AiGenerated, 0.9, "generator:Stable Diffusion"); // paramètres de génération joints au PNG
        }

        var device = $"{make} {model}".Trim();
        var scanner = Find((device + " " + tools).ToLowerInvariant(), ScannerWords);
        if (scanner is not null) yield return Clue(ImageNature.Document, 0.6, "scanner:" + scanner);
        else if (device.Length > 0 && exposure is not null) yield return Clue(ImageNature.Photo, 0.85, "camera:" + Shorten(device));

        if (Find(tools, PaintingSoftware) is { } painting) yield return Clue(ImageNature.Drawing, 0.7, "software:" + painting);
        if (Find(tools, IllustrationSoftware) is { } software) yield return Clue(ImageNature.Illustration, 0.7, "software:" + software);

        var hasCamera = device.Length > 0 && exposure is not null;
        if (!hasCamera && (tools.Contains("screenshot", StringComparison.Ordinal) || ScreenshotNames.Any(fileName.Contains)))
        {
            yield return Clue(ImageNature.Screenshot, 0.85, "screenname");
        }
        else if (!hasCamera && extension is ".png" or ".webp" && Size(entries) is { } size && ScreenSizes.Contains(size))
        {
            yield return Clue(ImageNature.Screenshot, 0.55, $"screen:{size.Item1}×{size.Item2}");
        }
    }

    private static NatureClue Clue(ImageNature nature, double confidence, string reason) => new(nature, confidence, NatureSource.Metadata, reason);

    private static string? Value(IReadOnlyList<MetadataEntry> entries, params string[] tags) =>
        entries.FirstOrDefault(e => tags.Contains(e.Tag) && !string.IsNullOrWhiteSpace(e.Value))?.Value?.Trim();

    /// <summary>Textes où un logiciel se nomme : Software, CreatorTool, commentaires, textes joints au PNG.</summary>
    private static string Haystack(IReadOnlyList<MetadataEntry> entries)
    {
        string[] tags = ["Software", "xmp:CreatorTool", "Creator Tool", "Textual Data", "Comment", "User Comment", "exif:UserComment", "Originating Program", "Host Computer"];
        var text = new StringBuilder();
        foreach (var e in entries.Where(e => tags.Contains(e.Tag) && !string.IsNullOrWhiteSpace(e.Value)))
        {
            text.Append(e.Value!.Length > 4000 ? e.Value[..4000] : e.Value).Append(' ');
        }
        return text.ToString().ToLowerInvariant();
    }

    private static string? Find(string text, string[] words)
    {
        foreach (var word in words)
        {
            if (WordAt(text, word)) return Display(word);
        }
        return null;
    }

    /// <summary>Mot entier (pas « fresco » dans « frescobaldi »).</summary>
    private static bool WordAt(string text, string word)
    {
        var start = 0;
        while ((start = text.IndexOf(word, start, StringComparison.Ordinal)) >= 0)
        {
            var before = start == 0 || !char.IsLetterOrDigit(text[start - 1]);
            var end = start + word.Length;
            var after = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (before && after) return true;
            start = end;
        }
        return false;
    }

    private static string Display(string word) => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(word);

    private static string Shorten(string text) => text.Length > 60 ? text[..60] : text;

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    private static (int, int)? Size(IReadOnlyList<MetadataEntry> entries)
    {
        var w = Value(entries, "Image Width", "Exif Image Width");
        var h = Value(entries, "Image Height", "Exif Image Height");
        if (w is null || h is null) return null;
        var mw = Digits().Match(w);
        var mh = Digits().Match(h);
        return mw.Success && mh.Success && int.TryParse(mw.Value, CultureInfo.InvariantCulture, out var iw) && int.TryParse(mh.Value, CultureInfo.InvariantCulture, out var ih)
            ? (iw, ih) : null;
    }
}

/// <summary>
/// Cherche une signature C2PA (Content Credentials) dans le début du fichier, et si elle déclare un contenu
/// généré par IA (type de source IPTC « trainedAlgorithmicMedia »). Lecture seule, au plus 2 Mo.
/// </summary>
public static class C2paProbe
{
    public sealed record Result(bool HasManifest, bool AiGenerated);

    private const int MaxBytes = 2 * 1024 * 1024;

    private static readonly byte[] Manifest = "c2pa"u8.ToArray();
    private static readonly byte[] Trained = "trainedAlgorithmicMedia"u8.ToArray();
    private static readonly byte[] Composite = "compositeWithTrainedAlgorithmicMedia"u8.ToArray();

    public static Result? Scan(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920);
            var buffer = new byte[(int)Math.Min(MaxBytes, stream.Length)];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return Scan(buffer.AsSpan(0, read));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static Result Scan(ReadOnlySpan<byte> bytes)
    {
        var manifest = bytes.IndexOf(Manifest) >= 0;
        return new Result(manifest, manifest && (bytes.IndexOf(Trained) >= 0 || bytes.IndexOf(Composite) >= 0));
    }
}
