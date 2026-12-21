using PhotoDeepView.Core.Search;

namespace PhotoDeepView.Core.Scanning;

/// <summary>
/// 2.11 : fichiers que l'indexation ignore, réglables dans Paramètres › Indexation. Par défaut : dossiers de développement
/// et de système (node_modules, .git, Program Files…), dossiers de logiciels (qui contiennent un .exe ou une .dll :
/// icônes, boutons, fonds d'interface) et images de moins de 300 pixels de côté. Sur une base de 70 000 fichiers, ces
/// images envahissaient la liste et cachaient les vraies photos.
/// </summary>
public sealed record ScanRules
{
    /// <summary>Noms de dossiers ignorés par défaut (avec tout leur contenu), sans tenir compte de la casse.</summary>
    public static IReadOnlyList<string> DefaultExcludedFolderNames { get; } =
    [
        "node_modules", "bower_components", ".git", ".svn", ".hg", "__pycache__", "site-packages", ".venv", "venv",
        "Program Files", "Program Files (x86)", "ProgramData", "Windows", "AppData", "$RECYCLE.BIN",
        "System Volume Information", ".Trash", ".Trashes", ".cache", "Caches",
    ];

    /// <summary>Taille minimale par défaut (côté le plus long, en pixels).</summary>
    public const int DefaultMinImageSide = 300;

    /// <summary>Extensions qui font d'un dossier un dossier de logiciel.</summary>
    private static readonly HashSet<string> SoftwareExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".so", ".dylib", ".jar", ".msi", ".sys",
    };

    /// <summary>Dossiers ignorés, avec tout ce qu'ils contiennent (nom seul, sans tenir compte de la casse).</summary>
    public IReadOnlyList<string> ExcludedFolderNames { get; init; } = DefaultExcludedFolderNames;

    /// <summary>Ignorer les dossiers qui contiennent un programme (.exe, .dll…) et les paquets .app / .framework.</summary>
    public bool SkipSoftwareFolders { get; init; } = true;

    /// <summary>Côté le plus long minimal, en pixels (0 : aucune limite). Les RAW ne sont jamais écartés pour leur taille.</summary>
    public int MinImageSide { get; init; } = DefaultMinImageSide;

    /// <summary>Aucune règle : tout est indexé (comme avant la 2.11).</summary>
    public static ScanRules None { get; } = new() { ExcludedFolderNames = [], SkipSoftwareFolders = false, MinImageSide = 0 };

    /// <summary>Le dossier de ce nom est ignoré, quel que soit son contenu.</summary>
    public bool IsExcludedFolderName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (ExcludedFolderNames.Any(n => string.Equals(n.Trim(), name, StringComparison.OrdinalIgnoreCase))) return true;
        return SkipSoftwareFolders && (name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                                       || name.EndsWith(".framework", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Un de ces fichiers est un programme ou une bibliothèque : le dossier est celui d'un logiciel.</summary>
    public static bool ContainsSoftware(IEnumerable<string> fileNames) =>
        fileNames.Any(f => SoftwareExtensions.Contains(Path.GetExtension(f)));

    /// <summary>Image trop petite pour être une photo (icône, bouton). Dimensions inconnues : gardée.</summary>
    public bool IsTooSmall(string path, int? width, int? height) =>
        MinImageSide > 0 && width is > 0 && height is > 0 && Math.Max(width.Value, height.Value) < MinImageSide
        && !SupportedFormats.IsRaw(path);

    /// <summary>Dimensions lues dans les métadonnées (EXIF, PNG, GIF…).</summary>
    public bool IsTooSmall(string path, IEnumerable<Models.MetadataEntry> entries)
    {
        if (MinImageSide <= 0) return false;
        var tech = TechnicalInfo.FromEntries(entries);
        return IsTooSmall(path, tech.Width, tech.Height);
    }

    /// <summary>Vérificateur de chemins pour ces règles, sous ces dossiers de photos (les dossiers eux-mêmes ne sont jamais écartés).</summary>
    public ScanRuleChecker CheckerFor(IEnumerable<string> roots) => new(this, roots);
}

/// <summary>
/// Dit si un fichier tombe dans un dossier ignoré. Chaque dossier n'est examiné qu'une fois (résultat gardé). Un dossier
/// de photos choisi par l'utilisateur n'est jamais écarté, même s'il contient un programme : seuls ses sous-dossiers le sont.
/// </summary>
public sealed class ScanRuleChecker
{
    private readonly ScanRules _rules;
    private readonly List<string> _roots;
    private readonly Dictionary<string, bool> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    internal ScanRuleChecker(ScanRules rules, IEnumerable<string> roots)
    {
        _rules = rules;
        _roots = roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Normalize(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>Le fichier est dans un dossier ignoré (entre son dossier de photos et lui).</summary>
    public bool Excludes(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        var root = _roots.Where(r => IsUnder(dir, r)).OrderByDescending(r => r.Length).FirstOrDefault();
        while (!string.IsNullOrEmpty(dir) && (root is null || !string.Equals(Path.TrimEndingDirectorySeparator(dir), root, StringComparison.OrdinalIgnoreCase)))
        {
            if (IsExcludedFolder(dir, checkContent: root is not null)) return true;
            dir = Path.GetDirectoryName(dir);
        }
        return false;
    }

    private static bool IsUnder(string? dir, string root)
    {
        if (string.IsNullOrEmpty(dir)) return false;
        dir = Path.TrimEndingDirectorySeparator(dir);
        if (string.Equals(dir, root, StringComparison.OrdinalIgnoreCase)) return true;
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return dir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ce dossier (pas un dossier de photos) est ignoré : par son nom, ou parce qu'il contient un programme.</summary>
    public bool IsExcludedFolder(string dir, bool checkContent = true)
    {
        lock (_lock)
        {
            if (_folders.TryGetValue(dir, out var known)) return known;
        }
        var excluded = _rules.IsExcludedFolderName(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)));
        if (!excluded && checkContent && _rules.SkipSoftwareFolders)
        {
            try
            {
                excluded = ScanRules.ContainsSoftware(Directory.EnumerateFiles(dir, "*", new EnumerationOptions { IgnoreInaccessible = true }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                excluded = false; // dossier illisible : on ne l'écarte pas pour autant
            }
        }
        lock (_lock) _folders[dir] = excluded;
        return excluded;
    }
}
