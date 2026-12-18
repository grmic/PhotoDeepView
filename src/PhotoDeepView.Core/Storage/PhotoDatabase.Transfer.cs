using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Backup;

namespace PhotoDeepView.Core.Storage;

/// <summary>Sauvegarde et transfert de la base (v1.5).</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Chemins de toutes les photos de la base.</summary>
    public IReadOnlyList<string> GetAllPaths()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT path FROM photos ORDER BY path;";
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>Copie cohérente de la base (journal WAL compris) dans un nouveau fichier, sans la modifier.</summary>
    public void BackupTo(string target)
    {
        if (File.Exists(target)) throw new IOException($"{target} existe déjà.");
        using var backup = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = target,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        backup.Open();
        _connection.BackupDatabase(backup);
    }

    /// <summary>
    /// Remplace les dossiers racine des chemins enregistrés (photos, exclusions, catalogues Lightroom).
    /// Un chemin qui existerait déjà sous sa nouvelle forme est laissé tel quel et compté à part.
    /// </summary>
    public (int Remapped, int Conflicts) RemapPaths(PathRemapper remapper)
    {
        if (remapper.IsEmpty) return (0, 0);
        int remapped = 0, conflicts = 0;
        using var tx = _connection.BeginTransaction();
        foreach (var (table, column) in new[] { ("photos", "path"), ("exclusions", "path"), ("lightroom_refs", "catalog_path") })
        {
            var values = new List<string>();
            using (var read = _connection.CreateCommand())
            {
                read.Transaction = tx;
                read.CommandText = $"SELECT DISTINCT {column} FROM {table};";
                using var r = read.ExecuteReader();
                while (r.Read()) values.Add(r.GetString(0));
            }
            foreach (var old in values)
            {
                if (remapper.Map(old) is not { } mapped || mapped == old) continue;
                using var cmd = _connection.CreateCommand();
                cmd.Transaction = tx;
                // 2.7 : une photo reliée à son nouvel emplacement redevient « Disponible » (la prochaine vérification le confirme).
                cmd.CommandText = table == "photos"
                    ? "UPDATE OR IGNORE photos SET path = $new, file_state = 0, moved_to = NULL WHERE path = $old;"
                    : $"UPDATE OR IGNORE {table} SET {column} = $new WHERE {column} = $old;";
                cmd.Parameters.AddWithValue("$new", mapped);
                cmd.Parameters.AddWithValue("$old", old);
                var changed = cmd.ExecuteNonQuery();
                if (table != "photos") continue;
                if (changed > 0) remapped++;
                else conflicts++;
            }
        }
        tx.Commit();
        return (remapped, conflicts);
    }

    /// <summary>Nombre de photos dont le fichier n'est pas trouvé à son chemin enregistré.</summary>
    public int CountMissingFiles() => GetAllPaths().Count(p => !File.Exists(p));

    /// <summary>Version du schéma d'un fichier de base, lue sans rien modifier (0 si ce n'est pas une base lisible).</summary>
    public static int ReadSchemaVersion(string path)
    {
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version;";
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        catch (SqliteException)
        {
            return 0;
        }
    }

    /// <summary>Ce qu'il faut pour vérifier les fichiers : chemin, taille et empreinte de chaque photo.</summary>
    public IReadOnlyList<Files.FileRow> GetFileRows()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, path, size_bytes, sha256, taken_at, phash FROM photos ORDER BY id;";
        using var r = cmd.ExecuteReader();
        var list = new List<Files.FileRow>();
        while (r.Read())
        {
            list.Add(new Files.FileRow(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3))
            {
                TakenAt = !r.IsDBNull(4) && DateTimeOffset.TryParse(r.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null,
                Phash = r.IsDBNull(5) ? null : unchecked((ulong)r.GetInt64(5)),
            });
        }
        return list;
    }

    /// <summary>
    /// Relie une photo à son fichier déplacé : seul le chemin change, la fiche (description, personnes, séries…) est gardée.
    /// Renvoie false si ce chemin est déjà indexé.
    /// </summary>
    public bool RelinkPhoto(long photoId, string newPath)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "UPDATE OR IGNORE photos SET path = $p, file_state = 0, moved_to = NULL WHERE id = $id;";
        cmd.Parameters.AddWithValue("$p", newPath);
        cmd.Parameters.AddWithValue("$id", photoId);
        return cmd.ExecuteNonQuery() > 0;
    }
}
