using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Storage;

/// <summary>Ce que devient le chemin des photos dans une archive anonymisée.</summary>
public enum SharePathMode
{
    /// <summary>Chemins gardés tels quels.</summary>
    Keep,

    /// <summary>Dossiers racine remplacés par « Dossier 1 », « Dossier 2 »… ; sous-dossiers et noms de fichiers gardés.</summary>
    HideRoots,

    /// <summary>Plus aucun nom de dossier ni de fichier d'origine : « Photos/photo-000123.jpg ».</summary>
    HideAll,
}

/// <summary>Ce qu'une archive anonymisée retire ou remplace (2.9).</summary>
public sealed record AnonymizeOptions
{
    /// <summary>Noms des personnes remplacés par « Personne 1 »… partout (fiches, descriptions, mots-clés, séries…).</summary>
    public bool Persons { get; init; } = true;

    /// <summary>Empreintes (vecteurs) et images des visages retirées ; les cadres et les noms (ou pseudonymes) restent.</summary>
    public bool FaceData { get; init; } = true;

    /// <summary>Coordonnées GPS et noms de lieux des métadonnées (ville, pays…).</summary>
    public bool Location { get; init; } = true;

    public SharePathMode Paths { get; init; } = SharePathMode.HideRoots;

    /// <summary>Numéros de série, propriétaire de l'appareil, auteur, copyright et coordonnées dans les métadonnées.</summary>
    public bool CameraIdentity { get; init; } = true;

    /// <summary>Acheteurs, lieux et notes des tirages et ventes.</summary>
    public bool Clients { get; init; } = true;

    public static AnonymizeOptions None { get; } = new()
    {
        Persons = false, FaceData = false, Location = false, Paths = SharePathMode.Keep, CameraIdentity = false, Clients = false,
    };

    public bool Any => Persons || FaceData || Location || Paths != SharePathMode.Keep || CameraIdentity || Clients;
}

/// <summary>2.9 : anonymisation d'une <b>copie</b> de la base, avant de la mettre dans une archive à partager.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Racine fictive des chemins anonymisés.</summary>
    public const string AnonymousRoot = "/PhotoDeepView";

    private static readonly string[] IdentityTags =
    [
        "%serial%", "%owner%", "%artist%", "%copyright%", "%creator%", "%by-line%", "%rights%", "%credit%", "%contact%",
        "%e-mail%", "%email%", "%phone%", "%address%", "%writer%", "%author%", "%unique id%", "%uniqueid%", "%camera id%",
    ];

    private static readonly string[] LocationTags =
    [
        "%gps%", "%latitude%", "%longitude%", "%altitude%", "%city%", "%sub-location%", "%sublocation%", "%province%",
        "%country%", "%location%", "%state%",
    ];

    /// <summary>
    /// Ne garde que ces photos (null : toutes). Les personnes sans visage restant sont retirées, la corbeille vidée.
    /// À n'appeler que sur une copie.
    /// </summary>
    public void KeepOnlyPhotos(IReadOnlyCollection<long>? ids)
    {
        using var tx = _connection.BeginTransaction();
        Execute("DELETE FROM trash;", tx);
        if (ids is not null)
        {
            Execute("CREATE TEMP TABLE keep_ids (id INTEGER PRIMARY KEY);", tx);
            foreach (var id in ids) Execute("INSERT OR IGNORE INTO keep_ids VALUES ($id);", tx, ("$id", id));
            Execute("DELETE FROM photos WHERE id NOT IN (SELECT id FROM keep_ids);", tx);
            Execute("DROP TABLE keep_ids;", tx);
            Execute("DELETE FROM persons WHERE id NOT IN (SELECT person_id FROM faces WHERE person_id IS NOT NULL);", tx);
            Execute("DELETE FROM pending_faces WHERE photo_id NOT IN (SELECT id FROM photos);", tx);
        }
        tx.Commit();
    }

    /// <summary>
    /// Anonymise la base (une copie !) selon <paramref name="options"/>. Renvoie ce qui a été fait, pour l'utilisateur.
    /// Les données retirées ne restent pas dans le fichier : l'archive est faite ensuite avec VACUUM INTO.
    /// </summary>
    public IReadOnlyList<string> Anonymize(AnonymizeOptions options, IEnumerable<string> photoFolders)
    {
        var done = new List<string>();
        using var tx = _connection.BeginTransaction();

        // Toujours : rien qui désigne cet ordinateur, son réseau ou ses fichiers hors photos.
        Execute("DELETE FROM trash;", tx);
        Execute("DELETE FROM model_timings;", tx);
        Execute("UPDATE web_sites SET cache_folder = '';", tx);

        var renames = new List<(Regex Pattern, string Replacement)>();
        if (options.Persons)
        {
            var persons = Rows2(tx, "SELECT id, name FROM persons ORDER BY id;");
            var n = 0;
            foreach (var (id, name) in persons)
            {
                var pseudo = L.F("Personne {0}", ++n);
                Execute("UPDATE persons SET name = $n WHERE id = $id;", tx, ("$n", pseudo), ("$id", id));
                renames.AddRange(NamePatterns(name, pseudo));
            }
            // Noms donnés à des visages pas encore détectés : même pseudonyme si la personne existe, sinon un nouveau.
            foreach (var name in Strings2(tx, "SELECT DISTINCT person FROM pending_faces WHERE person IS NOT NULL AND person <> '';"))
            {
                var replaced = Replace(name, renames);
                if (replaced == name)
                {
                    var pseudo = L.F("Personne {0}", ++n);
                    renames.AddRange(NamePatterns(name, pseudo));
                    replaced = pseudo;
                }
                Execute("UPDATE pending_faces SET person = $p WHERE person = $o;", tx, ("$p", replaced), ("$o", name));
            }
            // Les noms complets d'abord, puis les prénoms seuls.
            renames = renames.OrderByDescending(r => r.Pattern.ToString().Length).ToList();
            if (renames.Count > 0)
            {
                foreach (var (table, key, column) in new[]
                         {
                             ("photos", "id", "description"), ("photos", "id", "elements"), ("annotations", "id", "title"),
                             ("annotations", "id", "content"), ("publish_texts", "rowid", "text"), ("description_translations", "rowid", "text"),
                             ("description_history", "id", "description"), ("elements_history", "id", "elements"), ("description_proposals", "photo_id", "description"),
                             ("description_proposals", "photo_id", "old_description"), ("series", "id", "name"), ("series", "id", "note"),
                             ("saved_queries", "id", "name"), ("collections", "id", "name"), ("keywords", "id", "name"), ("keyword_aliases", "rowid", "alias"),
                             ("web_images", "photo_id", "alt_text"), ("metadata", "rowid", "value"),
                         })
                {
                    RewriteColumn(tx, table, key, column, text => Replace(text, renames));
                }
                RewriteQueries(tx, text => Replace(text, renames));
            }
            // Les vecteurs de recherche ont été calculés sur les textes avec les vrais noms : ils seront recalculés.
            Execute("DELETE FROM embeddings;", tx);
            done.Add(L.F("noms de {0} personne(s) remplacés par des pseudonymes", n));
        }

        if (options.FaceData)
        {
            Execute("UPDATE faces SET embedding = zeroblob(0), crop = NULL;", tx);
            Execute("DELETE FROM face_rejections;", tx);
            Execute("DELETE FROM face_groups;", tx);
            done.Add(L.T("empreintes et images des visages retirées"));
        }

        if (options.Location)
        {
            Execute("UPDATE photos SET latitude = NULL, longitude = NULL;", tx);
            DeleteMetadataLike(tx, LocationTags);
            done.Add(L.T("coordonnées GPS et lieux retirés"));
        }

        if (options.CameraIdentity)
        {
            DeleteMetadataLike(tx, IdentityTags);
            done.Add(L.T("numéros de série, propriétaire et auteur retirés"));
        }

        if (options.Clients)
        {
            Execute("UPDATE print_records SET client = '', place = '', note = '';", tx);
            done.Add(L.T("acheteurs et lieux de vente retirés"));
        }

        if (options.Paths != SharePathMode.Keep)
        {
            AnonymizePaths(tx, options.Paths, photoFolders, renames);
            done.Add(options.Paths == SharePathMode.HideAll ? L.T("chemins et noms de fichiers remplacés") : L.T("dossiers racine remplacés"));
        }

        tx.Commit();
        return done;
    }

    private void AnonymizePaths(SqliteTransaction tx, SharePathMode mode, IEnumerable<string> photoFolders, List<(Regex Pattern, string Replacement)> renames)
    {
        var photos = new List<(long Id, string Path)>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, path FROM photos ORDER BY id;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) photos.Add((r.GetInt64(0), r.GetString(1)));
        }
        var roots = PathRemapper.FindRoots(photos.Select(p => p.Path), photoFolders).Select(r => r.Root).ToList();
        var rootNames = roots.Select((root, i) => (Root: root, Name: L.F("Dossier {0}", i + 1))).OrderByDescending(r => r.Root.Length).ToList();
        string NewPath(long id, string path)
        {
            var file = Path.GetFileName(path.Replace('\\', '/'));
            var extension = Path.GetExtension(file).ToLowerInvariant();
            if (mode == SharePathMode.HideAll) return $"{AnonymousRoot}/{L.T("Photos")}/photo-{id.ToString("000000", CultureInfo.InvariantCulture)}{extension}";
            foreach (var (root, name) in rootNames)
            {
                if (!Locations.LocationFilter.IsUnder(path, root)) continue;
                var relative = path[root.Length..].Replace('\\', '/').TrimStart('/');
                return $"{AnonymousRoot}/{name}/{Replace(relative, renames)}";
            }
            return $"{AnonymousRoot}/{L.T("Autres")}/{id.ToString(CultureInfo.InvariantCulture)}-{Replace(file, renames)}";
        }

        // Deux passes : d'abord des chemins provisoires uniques, pour qu'aucune collision ne bloque la mise à jour.
        foreach (var (id, _) in photos) Execute("UPDATE photos SET path = $p WHERE id = $id;", tx, ("$p", $"{AnonymousRoot}/.tmp/{id}"), ("$id", id));
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, path) in photos)
        {
            var target = NewPath(id, path);
            if (!used.Add(target)) used.Add(target = $"{AnonymousRoot}/{L.T("Autres")}/{id.ToString(CultureInfo.InvariantCulture)}{Path.GetExtension(target)}");
            Execute("UPDATE photos SET path = $p, file_state = 0, moved_to = NULL WHERE id = $id;", tx, ("$p", target), ("$id", id));
        }

        // Catalogues Lightroom : « Catalogue 1.lrcat »… ; chemin interne remplacé par celui de la photo.
        var catalogs = Strings2(tx, "SELECT DISTINCT catalog_path FROM lightroom_refs ORDER BY catalog_path;");
        for (var i = 0; i < catalogs.Count; i++)
        {
            Execute("UPDATE lightroom_refs SET catalog_path = $n WHERE catalog_path = $o;", tx,
                ("$n", $"{AnonymousRoot}/{L.F("Catalogue {0}", i + 1)}.lrcat"), ("$o", catalogs[i]));
        }
        Execute("UPDATE lightroom_refs SET lr_path = (SELECT path FROM photos WHERE photos.id = lightroom_refs.photo_id);", tx);
        Execute("DELETE FROM exclusions;", tx);
        Execute("DELETE FROM damaged_files;", tx); // 2.10.8 : chemins des fichiers abîmés
        Execute("UPDATE collections SET locations = NULL;", tx);
        Execute("DELETE FROM metadata WHERE directory = 'File' OR directory LIKE 'File %';", tx);

        // Dossiers d'origine cités ailleurs (requêtes « emplacement: », métadonnées XMP…).
        string HideRoots(string text)
        {
            foreach (var (root, name) in rootNames)
            {
                text = text.Replace(root, mode == SharePathMode.HideAll ? AnonymousRoot : $"{AnonymousRoot}/{name}", StringComparison.OrdinalIgnoreCase);
            }
            return text;
        }
        RewriteColumn(tx, "metadata", "rowid", "value", HideRoots);
        RewriteQueries(tx, HideRoots);
    }

    /// <summary>
    /// Réécrit les requêtes enregistrées et celles des collections : une requête de filtres est réécrite valeur par
    /// valeur (les guillemets sont remis si besoin), une recherche ordinaire comme un texte.
    /// </summary>
    private void RewriteQueries(SqliteTransaction tx, Func<string, string> rewrite)
    {
        string Query(string text) => Core.Search.Filters.FilterQuery.IsFilter(text)
            ? Core.Search.Filters.FilterQuery.TryParse(text, out var q, out _) && q is not null ? q.MapText(rewrite).ToNeutral() : string.Empty
            : rewrite(text);
        RewriteColumn(tx, "saved_queries", "id", "query", Query);
        RewriteColumn(tx, "collections", "id", "query", Query);
    }

    /// <summary>Motifs d'un nom : le nom complet, puis chacun de ses mots de 3 lettres ou plus écrit avec sa majuscule.</summary>
    private static IEnumerable<(Regex, string)> NamePatterns(string name, string pseudo)
    {
        name = name.Trim();
        if (name.Length == 0) yield break;
        yield return (new Regex($@"(?<!\w){Regex.Escape(name)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), pseudo);
        var words = name.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) yield break;
        foreach (var word in words.Where(w => w.Length >= 3 && char.IsUpper(w[0])))
        {
            yield return (new Regex($@"(?<!\w){Regex.Escape(word)}(?!\w)", RegexOptions.CultureInvariant), pseudo);
        }
    }

    private static string Replace(string text, List<(Regex Pattern, string Replacement)> renames)
    {
        foreach (var (pattern, replacement) in renames) text = pattern.Replace(text, replacement.Replace("$", "$$", StringComparison.Ordinal));
        return text;
    }

    private void RewriteColumn(SqliteTransaction tx, string table, string key, string column, Func<string, string> rewrite)
    {
        var rows = new List<(object Key, string Value)>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT {key}, {column} FROM {table} WHERE {column} IS NOT NULL AND {column} <> '';";
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add((r.GetValue(0), r.GetString(1)));
        }
        foreach (var (k, value) in rows)
        {
            var updated = rewrite(value);
            if (updated == value) continue;
            Execute($"UPDATE OR IGNORE {table} SET {column} = $v WHERE {key} = $k;", tx, ("$v", updated), ("$k", k));
        }
    }

    private void DeleteMetadataLike(SqliteTransaction tx, IEnumerable<string> patterns)
    {
        foreach (var pattern in patterns)
        {
            Execute("DELETE FROM metadata WHERE lower(tag) LIKE $p OR lower(directory) LIKE $p;", tx, ("$p", pattern));
        }
    }

    private List<(long, string)> Rows2(SqliteTransaction tx, string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<(long, string)>();
        while (r.Read()) list.Add((r.GetInt64(0), r.GetString(1)));
        return list;
    }

    private List<string> Strings2(SqliteTransaction tx, string sql)
    {
        using var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<string>();
        while (r.Read()) list.Add(r.GetString(0));
        return list;
    }

    /// <summary>
    /// Reconstruit les index plein texte : sans cela, les anciens mots (noms, chemins) des lignes modifiées ou
    /// supprimées resteraient dans les segments de l'index jusqu'à leur fusion.
    /// </summary>
    public void RebuildFullText()
    {
        Execute("INSERT INTO photos_fts(photos_fts) VALUES('rebuild');");
        Execute("INSERT INTO annotations_fts(annotations_fts) VALUES('rebuild');");
    }

    /// <summary>Écrit une copie compacte de la base : les données effacées ne restent pas dans les pages libres.</summary>
    public void CompactCopyTo(string target)
    {
        if (File.Exists(target)) throw new IOException(L.F("« {0} » existe déjà.", Path.GetFileName(target)));
        Execute("VACUUM INTO $t;", null, ("$t", target));
    }
}
