using System.Text.Json;
using System.Text.Json.Serialization;

namespace PhotoDeepView.Core.Settings;

/// <summary>Lit et écrit les réglages en JSON. Un fichier absent donne les réglages par défaut ; un fichier illisible est mis de côté.</summary>
public sealed class SettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string FilePath { get; } = filePath;

    /// <summary>Dossier des données de l'application (base, réglages, vignettes).</summary>
    /// <remarks>
    /// 2.11 : la variable d'environnement PHOTODEEPVIEW_DATA_FOLDER le remplace. Elle sert aux tests de l'interface, qui
    /// ne doivent jamais toucher la vraie base ni les vrais réglages de l'ordinateur qui les lance.
    /// </remarks>
    public static string DefaultDataFolder { get; } =
        Environment.GetEnvironmentVariable("PHOTODEEPVIEW_DATA_FOLDER") is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoDeepView");

    private readonly object _gate = new();

    /// <summary>
    /// Fichier illisible mis de côté au dernier chargement (null sinon). Il n'est jamais écrasé :
    /// l'ancien fichier est renommé en settings.json.illisible-AAAAMMJJ-HHMMSS pour pouvoir être récupéré.
    /// </summary>
    public string? LastBackup { get; private set; }

    public AppSettings Load()
    {
        LastBackup = null;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(FilePath))
                {
                    return new AppSettings();
                }
                var text = File.ReadAllText(FilePath);
                if (string.IsNullOrWhiteSpace(text)) return BackupUnreadable();
                return JsonSerializer.Deserialize<AppSettings>(text, Options) ?? BackupUnreadable();
            }
            catch (JsonException)
            {
                return BackupUnreadable();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 4)
            {
                // Fichier momentanément verrouillé (synchronisation, antivirus) : on réessaie avant d'abandonner.
                Thread.Sleep(100 * (attempt + 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return new AppSettings();
            }
        }
    }

    /// <summary>Met de côté un fichier de réglages illisible au lieu de l'écraser à la prochaine sauvegarde.</summary>
    private AppSettings BackupUnreadable()
    {
        try
        {
            var backup = $"{FilePath}.illisible-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(FilePath, backup, overwrite: true);
            LastBackup = backup;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sans copie possible, on continue avec les réglages par défaut.
        }
        return new AppSettings();
    }

    /// <summary>Écrit dans un fichier temporaire puis le renomme, pour ne jamais laisser un fichier à moitié écrit.</summary>
    public void Save(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, Options);
        // Plusieurs tâches peuvent enregistrer en même temps : un seul écrivain à la fois, sinon
        // deux écritures se disputent le fichier temporaire et l'une des deux est perdue.
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, FilePath, overwrite: true);
        }
    }
}
