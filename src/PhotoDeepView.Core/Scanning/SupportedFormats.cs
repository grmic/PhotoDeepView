namespace PhotoDeepView.Core.Scanning;

/// <summary>Extensions d'images reconnues par le scanner.</summary>
public static class SupportedFormats
{
    /// <summary>Formats que les modèles vision acceptent directement.</summary>
    public static readonly IReadOnlySet<string> Direct = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp",
    };

    /// <summary>Formats qu'il faut convertir (ou dont il faut extraire l'aperçu) avant l'analyse.</summary>
    public static readonly IReadOnlySet<string> NeedsConversion = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".heic", ".heif", ".tif", ".tiff",
        ".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf", ".rw2", ".pef", ".srw",
    };

    public static readonly IReadOnlySet<string> Raw = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".dng", ".cr2", ".cr3", ".nef", ".arw", ".raf", ".orf", ".rw2", ".pef", ".srw",
    };

    public static bool IsRaw(string path) => Raw.Contains(System.IO.Path.GetExtension(path));

    public static bool IsSupported(string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        return Direct.Contains(ext) || NeedsConversion.Contains(ext);
    }
}
