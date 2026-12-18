using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Storage;

public sealed partial class PhotoDatabase
{
    /// <summary>
    /// Chemins des photos indexées mais pas encore décrites par l'IA (passe rapide, 2.4), par ordre de chemin.
    /// Les fiches modifiées à la main avec une description comptent comme décrites.
    /// </summary>
    public IReadOnlyList<string> GetPathsWithoutDescription()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT path FROM photos WHERE status <> $described ORDER BY path;";
        cmd.Parameters.AddWithValue("$described", (int)PhotoStatus.Described);
        var paths = new List<string>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) paths.Add(r.GetString(0));
        return paths;
    }

    /// <summary>
    /// Ordre de la passe IA : les photos des dossiers de la liste, dans l'ordre de la liste (le premier dossier est
    /// prioritaire), puis les autres. L'ordre des chemins est gardé à l'intérieur de chaque groupe.
    /// </summary>
    public static IReadOnlyList<string> OrderByFolders(IEnumerable<string> paths, IReadOnlyList<string> folders)
    {
        static string Prefix(string folder) =>
            folder.EndsWith(Path.DirectorySeparatorChar) || folder.EndsWith(Path.AltDirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        var prefixes = folders.Select(Prefix).ToList();
        int Rank(string path)
        {
            for (var i = 0; i < prefixes.Count; i++)
            {
                if (path.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase)) return i;
            }
            return prefixes.Count;
        }
        return paths.Select((p, i) => (p, i)).OrderBy(x => Rank(x.p)).ThenBy(x => x.i).Select(x => x.p).ToList();
    }
}
