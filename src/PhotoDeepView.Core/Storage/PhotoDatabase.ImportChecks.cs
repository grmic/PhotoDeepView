using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Storage;

/// <summary>Contrôles d'une base venue d'ailleurs (archive .pdvarchive), avant de l'accepter.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>
    /// Les seuls déclencheurs qu'une base PhotoDeepView contient (mise à jour des index plein texte), tels que
    /// l'application les crée : lus dans une base neuve en mémoire, donc toujours à jour du schéma.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> CanonicalTriggers => Canonical.Value;

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Canonical = new(() =>
    {
        using var fresh = new PhotoDatabase(":memory:");
        using var cmd = fresh._connection.CreateCommand();
        cmd.CommandText = "SELECT name, sql FROM sqlite_master WHERE type = 'trigger';";
        using var r = cmd.ExecuteReader();
        var triggers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (r.Read()) triggers[r.GetString(0)] = r.GetString(1);
        return triggers;
    });

    /// <summary>
    /// Refuse une base qui contient des vues ou des déclencheurs que PhotoDeepView ne crée pas : de petites règles
    /// cachées qui s'exécuteraient à chaque modification. Lecture seule, avant toute mise à jour du fichier.
    /// </summary>
    public static void RejectForeignSchemaObjects(string path)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT type, name FROM sqlite_master WHERE type IN ('view', 'trigger');";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.GetString(0) == "trigger" && CanonicalTriggers.ContainsKey(r.GetString(1))) continue;
            throw new InvalidDataException(L.F("Cette archive contient une règle inconnue (« {0} ») : elle n'est pas importée.", r.GetString(1)));
        }
    }

    /// <summary>Réécrit les déclencheurs connus tels que PhotoDeepView les crée, quoi que contienne la base importée.</summary>
    public void RestoreCanonicalTriggers()
    {
        using var tx = _connection.BeginTransaction();
        foreach (var (name, sql) in CanonicalTriggers)
        {
            Execute($"DROP TRIGGER IF EXISTS {name};", tx);
            Execute(sql + ";", tx);
        }
        tx.Commit();
    }

    /// <summary>Nombre de photos dont l'empreinte n'a pas la forme d'une empreinte SHA-256.</summary>
    public int CountInvalidFingerprints() => Convert.ToInt32(
        Scalar("SELECT count(*) FROM photos WHERE length(sha256) <> 64 OR sha256 GLOB '*[^0-9a-f]*';"), CultureInfo.InvariantCulture);

    /// <summary>Chemins enregistrés (photos, exclusions, catalogues Lightroom) qui désignent un ordinateur du réseau.</summary>
    public IReadOnlyList<string> GetNetworkPaths()
    {
        var list = new List<string>();
        foreach (var (table, column) in new[] { ("photos", "path"), ("exclusions", "path"), ("lightroom_refs", "catalog_path") })
        {
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = $"SELECT DISTINCT {column} FROM {table} WHERE {column} LIKE '\\\\%' OR {column} LIKE '//%';";
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
        }
        return list;
    }

    /// <summary>
    /// Vrai pour un chemin réseau Windows (\\serveur\partage\…, ou //serveur/…). Windows contacte ce serveur dès qu'on
    /// vérifie que le fichier existe, et lui présente l'identité de la session : à n'accepter d'une archive qu'avec accord.
    /// </summary>
    public static bool IsNetworkPath(string path) =>
        path.Length >= 2 && path[0] is '\\' or '/' && path[1] is '\\' or '/';

    /// <summary>Nom du serveur d'un chemin réseau (« \\nas\photos\a.jpg » → « nas »).</summary>
    public static string ServerOf(string networkPath) =>
        networkPath.TrimStart('\\', '/').Split('\\', '/')[0];
}
