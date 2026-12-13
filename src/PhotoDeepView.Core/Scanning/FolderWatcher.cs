using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.Core.Scanning;

/// <summary>
/// Surveillance des dossiers de photos (à activer dans les Paramètres) : les photos ajoutées ou modifiées sont
/// rassemblées, puis signalées par lots une fois le dossier calme (une copie depuis une carte mémoire déclenche
/// des centaines d'événements). Une photo supprimée ou renommée hors du logiciel n'est jamais retirée de la base.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly Timer _timer;
    private readonly TimeSpan _quietPeriod;

    /// <param name="quietPeriod">Délai sans nouvel événement avant de signaler le lot (fichiers en cours de copie).</param>
    public FolderWatcher(IEnumerable<PhotoFolderSetting> folders, TimeSpan? quietPeriod = null)
    {
        _quietPeriod = quietPeriod ?? TimeSpan.FromSeconds(10);
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder.Path)) continue;
            var watcher = new FileSystemWatcher(folder.Path)
            {
                IncludeSubdirectories = folder.IncludeSubfolders,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => Add(e.FullPath);
            watcher.Changed += (_, e) => Add(e.FullPath);
            watcher.Renamed += (_, e) => Add(e.FullPath);
            watcher.Error += (_, e) => Error?.Invoke(e.GetException());
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
            Folders.Add(folder.Path);
        }
    }

    /// <summary>Dossiers réellement surveillés (les dossiers introuvables sont ignorés).</summary>
    public List<string> Folders { get; } = [];

    /// <summary>Lot de photos nouvelles ou modifiées, signalé sur un fil de travail.</summary>
    public event Action<IReadOnlyList<string>>? PhotosChanged;

    /// <summary>Trop d'événements d'un coup (le système en a perdu) : une indexation complète est conseillée.</summary>
    public event Action<Exception>? Error;

    private void Add(string path)
    {
        if (!SupportedFormats.IsSupported(path)) return;
        var name = Path.GetFileName(path);
        if (name.StartsWith('.')) return; // fichiers cachés et fichiers temporaires de macOS (._IMG.jpg)
        lock (_lock)
        {
            _pending.Add(path);
            _timer.Change(_quietPeriod, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Signale tout de suite le lot en attente (utile aux tests et à la fermeture).</summary>
    public void Flush()
    {
        List<string> batch;
        lock (_lock)
        {
            batch = _pending.Where(File.Exists).ToList();
            _pending.Clear();
        }
        if (batch.Count > 0) PhotosChanged?.Invoke(batch);
    }

    public void Dispose()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _timer.Dispose();
    }
}
