using System.Globalization;
using System.Text;

namespace PhotoDeepView.Core.Diagnostics;

/// <summary>
/// Journal des erreurs (2.1) : l'interface montre une cause courte, le fichier garde le détail (type d'erreur, message
/// complet, erreurs internes, pile d'appels) pour comprendre un problème après coup. Un fichier par jour dans
/// le dossier <c>logs</c> des données, gardé <see cref="KeepDays"/> jours. Écrire dans le journal n'échoue jamais.
/// </summary>
public sealed class ErrorLog
{
    /// <summary>Nombre de jours de journal gardés.</summary>
    public const int KeepDays = 14;

    /// <summary>Taille maximale d'un fichier du jour : au-delà, les erreurs suivantes ne sont plus écrites ce jour-là.</summary>
    public const long MaxFileBytes = 10L << 20;

    private readonly object _lock = new();
    private readonly Func<DateTimeOffset> _now;
    private bool _pruned;

    public ErrorLog(string folder, Func<DateTimeOffset>? now = null)
    {
        Folder = folder;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    /// <summary>Journal de l'application (null : rien n'est écrit, par exemple pendant les tests).</summary>
    public static ErrorLog? Shared { get; set; }

    public string Folder { get; }

    /// <summary>Fichier du jour : <c>photodeepview-AAAA-MM-JJ.log</c>.</summary>
    public string CurrentFile => FileFor(_now());

    private string FileFor(DateTimeOffset when) =>
        Path.Combine(Folder, "photodeepview-" + when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");

    /// <summary>
    /// Écrit une erreur dans le journal partagé (s'il y en a un) et renvoie la cause courte à afficher.
    /// <paramref name="context"/> : ce qui était en cours (« Indexation », « Recherche »…) ; <paramref name="subject"/> : fichier ou serveur concerné.
    /// </summary>
    public static string Report(string context, Exception exception, string? subject = null)
    {
        var cause = ErrorText.Short(exception);
        Shared?.Write("ERREUR", context, subject, cause, exception);
        return cause;
    }

    /// <summary>Note sans exception (reconnexion, nouvelle tentative…), dans le journal partagé.</summary>
    public static void Note(string level, string context, string? subject, string message) =>
        Shared?.Write(level, context, subject, message, null);

    public void Write(string level, string context, string? subject, string message, Exception? exception)
    {
        try
        {
            var now = _now();
            var text = new StringBuilder();
            text.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
                .Append(" [").Append(level).Append("] ").Append(context);
            if (!string.IsNullOrWhiteSpace(subject)) text.Append(" — ").Append(subject);
            text.AppendLine();
            text.Append("  ").AppendLine(message);
            if (exception is not null)
            {
                foreach (var line in exception.ToString().Split('\n'))
                {
                    text.Append("  ").AppendLine(line.TrimEnd('\r'));
                }
            }
            lock (_lock)
            {
                Directory.CreateDirectory(Folder);
                if (!_pruned)
                {
                    _pruned = true;
                    Prune(now);
                }
                var file = FileFor(now);
                if (File.Exists(file) && new FileInfo(file).Length > MaxFileBytes) return;
                File.AppendAllText(file, text.ToString(), Encoding.UTF8);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // Disque plein ou dossier protégé : le journal ne doit jamais faire échouer ce qui était en cours.
        }
    }

    /// <summary>Supprime les fichiers du journal de plus de <see cref="KeepDays"/> jours.</summary>
    private void Prune(DateTimeOffset now)
    {
        var limit = now.AddDays(-KeepDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var file in Directory.EnumerateFiles(Folder, "photodeepview-*.log"))
        {
            var date = Path.GetFileNameWithoutExtension(file)["photodeepview-".Length..];
            if (date.Length == 10 && string.CompareOrdinal(date, limit) < 0)
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Fichier ouvert ailleurs : il sera supprimé une autre fois.
                }
            }
        }
    }
}
