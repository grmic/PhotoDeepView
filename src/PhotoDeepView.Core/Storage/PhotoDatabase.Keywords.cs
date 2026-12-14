using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Keywords;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Storage;

/// <summary>Un mot-clé du thésaurus et le nombre de photos qui le portent directement.</summary>
public sealed record KeywordNode(long Id, string Name, long? ParentId, int PhotoCount);

/// <summary>
/// Thésaurus de mots-clés (v1.6), dans la base seulement : les fichiers et les catalogues Lightroom ne sont jamais modifiés.
/// Les mots-clés viennent de la ligne « Mots-clés » des descriptions, des métadonnées et des catalogues Lightroom ;
/// renommer, fusionner, déplacer ou écarter un mot-clé est retenu (table keyword_aliases) pour les synchronisations suivantes.
/// </summary>
public sealed partial class PhotoDatabase
{
    private sealed class KeywordState
    {
        public Dictionary<long, (string Name, long? Parent)> Nodes { get; } = [];
        public Dictionary<string, long?> Aliases { get; } = [];
        public Dictionary<(long Parent, string Folded), long> Children { get; } = [];
    }

    private KeywordState LoadKeywordState(SqliteTransaction? tx)
    {
        var state = new KeywordState();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, name, parent_id FROM keywords;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                long? parent = r.IsDBNull(2) ? null : r.GetInt64(2);
                state.Nodes[r.GetInt64(0)] = (r.GetString(1), parent);
                state.Children[(parent ?? 0, KeywordParser.Fold(r.GetString(1)))] = r.GetInt64(0);
            }
        }
        using (var cmd = _connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT alias, keyword_id FROM keyword_aliases;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) state.Aliases[r.GetString(0)] = r.IsDBNull(1) ? null : r.GetInt64(1);
        }
        return state;
    }

    /// <summary>Mot-clé d'un chemin venu d'une description ou des métadonnées, créé si besoin ; null s'il a été écarté.</summary>
    private long? ResolveKeyword(KeywordState state, string[] path, SqliteTransaction tx)
    {
        var key = KeywordParser.Key(path);
        if (state.Aliases.TryGetValue(key, out var aliased)) return aliased;
        if (path.Length > 1 && state.Aliases.TryGetValue(KeywordParser.Fold(path[^1]), out var leaf) && leaf is null) return null;
        if (path.Length == 1)
        {
            // Un mot seul rejoint le mot-clé de même nom où qu'il soit rangé (à la racine de préférence).
            var existing = state.Nodes.Where(n => KeywordParser.Fold(n.Value.Name) == key)
                .OrderBy(n => n.Value.Parent is null ? 0 : 1).ThenBy(n => n.Key).Select(n => (long?)n.Key).FirstOrDefault();
            if (existing is not null) return existing;
        }
        long? parent = null;
        foreach (var name in path)
        {
            var folded = KeywordParser.Fold(name);
            if (!state.Children.TryGetValue((parent ?? 0, folded), out var id))
            {
                // Un mot-clé du même nom laissé seul à la racine (venu d'une description) rejoint sa place dans la hiérarchie.
                if (parent is not null && state.Children.TryGetValue((0, folded), out var loose) && IsLooseKeyword(loose, state, tx))
                {
                    Execute("UPDATE keywords SET parent_id = $p WHERE id = $id;", tx, ("$p", parent), ("$id", loose));
                    state.Children.Remove((0, folded));
                    state.Nodes[loose] = (state.Nodes[loose].Name, parent);
                    state.Children[(parent.Value, folded)] = loose;
                    parent = loose;
                    continue;
                }
                id = InsertKeyword(name, parent, pinned: false, tx);
                state.Nodes[id] = (name, parent);
                state.Children[(parent ?? 0, folded)] = id;
            }
            parent = id;
        }
        return parent;
    }

    /// <summary>Mot-clé que l'utilisateur n'a jamais rangé ni modifié, sans sous-mots-clés.</summary>
    private bool IsLooseKeyword(long id, KeywordState state, SqliteTransaction tx) =>
        !state.Nodes.Any(n => n.Value.Parent == id)
        && Convert.ToInt64(Scalar2Tx("SELECT pinned FROM keywords WHERE id = $id;", tx, ("$id", id)), CultureInfo.InvariantCulture) == 0;

    private long InsertKeyword(string name, long? parent, bool pinned, SqliteTransaction? tx)
    {
        Execute("INSERT INTO keywords (name, parent_id, pinned, created_utc) VALUES ($n, $p, $pin, $t);", tx,
            ("$n", name.Trim()), ("$p", (object?)parent ?? DBNull.Value), ("$pin", pinned ? 1 : 0),
            ("$t", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
        return Convert.ToInt64(Scalar2Tx("SELECT last_insert_rowid();", tx), CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Met à jour les mots-clés tirés des descriptions et des métadonnées (toutes les photos, ou seulement celles-ci).
    /// Les mots-clés de Lightroom et ceux ajoutés à la main ne sont pas touchés. Renvoie le nombre de liens écrits.
    /// </summary>
    public int SyncKeywords(IReadOnlyCollection<long>? photoIds = null)
    {
        var descriptions = new Dictionary<long, string?>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, description FROM photos;";
            using var r = cmd.ExecuteReader();
            var only = photoIds?.ToHashSet();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                if (only is null || only.Contains(id)) descriptions[id] = r.IsDBNull(1) ? null : r.GetString(1);
            }
        }
        var metadata = new Dictionary<long, List<Models.MetadataEntry>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT photo_id, directory, tag, value FROM metadata WHERE tag IN ('Keywords', 'dc:subject', 'lr:hierarchicalSubject');";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                if (!descriptions.ContainsKey(id)) continue;
                if (!metadata.TryGetValue(id, out var list)) metadata[id] = list = [];
                list.Add(new Models.MetadataEntry(r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
            }
        }

        var links = 0;
        using var tx = _connection.BeginTransaction();
        var state = LoadKeywordState(tx);
        // Les chemins hiérarchiques des métadonnées d'abord : un mot seul d'une description rejoint ensuite sa place.
        foreach (var id in descriptions.Keys)
        {
            Execute("DELETE FROM photo_keywords WHERE photo_id = $id AND source IN (0, 1);", tx, ("$id", id));
            links += Link(id, metadata.TryGetValue(id, out var entries) ? KeywordParser.FromMetadata(entries) : [], KeywordSource.Metadata);
        }
        foreach (var (id, description) in descriptions)
        {
            links += Link(id, KeywordParser.FromDescription(description), KeywordSource.Description);
        }
        PruneKeywords(tx);
        tx.Commit();
        return links;

        int Link(long photoId, IReadOnlyList<string[]> paths, KeywordSource source)
        {
            var n = 0;
            foreach (var path in paths)
            {
                if (ResolveKeyword(state, path, tx) is not { } keyword) continue;
                Execute("INSERT OR IGNORE INTO photo_keywords (photo_id, keyword_id, source) VALUES ($p, $k, $s);", tx,
                    ("$p", photoId), ("$k", keyword), ("$s", (int)source));
                n++;
            }
            return n;
        }
    }

    /// <summary>Remplace les mots-clés venus de Lightroom pour ces photos (chemins hiérarchiques lus dans les catalogues).</summary>
    public int SetLightroomKeywords(IReadOnlyDictionary<long, IReadOnlyList<string[]>> keywordsByPhoto)
    {
        var links = 0;
        using var tx = _connection.BeginTransaction();
        var state = LoadKeywordState(tx);
        foreach (var (photoId, paths) in keywordsByPhoto)
        {
            Execute("DELETE FROM photo_keywords WHERE photo_id = $id AND source = 2;", tx, ("$id", photoId));
            foreach (var path in paths)
            {
                if (ResolveKeyword(state, path, tx) is not { } keyword) continue;
                Execute("INSERT OR IGNORE INTO photo_keywords (photo_id, keyword_id, source) SELECT $p, $k, 2 WHERE EXISTS (SELECT 1 FROM photos WHERE id = $p);", tx,
                    ("$p", photoId), ("$k", keyword));
                links++;
            }
        }
        PruneKeywords(tx);
        tx.Commit();
        return links;
    }

    /// <summary>Supprime les mots-clés devenus inutiles : sans photo, sans sous-mot-clé, et que l'utilisateur n'a jamais touchés.</summary>
    private void PruneKeywords(SqliteTransaction tx)
    {
        while (true)
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                DELETE FROM keywords WHERE pinned = 0
                  AND NOT EXISTS (SELECT 1 FROM photo_keywords pk WHERE pk.keyword_id = keywords.id)
                  AND NOT EXISTS (SELECT 1 FROM keywords c WHERE c.parent_id = keywords.id)
                  AND NOT EXISTS (SELECT 1 FROM keyword_aliases a WHERE a.keyword_id = keywords.id);
                """;
            if (cmd.ExecuteNonQuery() == 0) return;
        }
    }

    /// <summary>Tout le thésaurus, avec le nombre de photos qui portent directement chaque mot-clé.</summary>
    public IReadOnlyList<KeywordNode> GetKeywordTree()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT k.id, k.name, k.parent_id, (SELECT count(DISTINCT pk.photo_id) FROM photo_keywords pk WHERE pk.keyword_id = k.id)
            FROM keywords k ORDER BY k.name COLLATE NOCASE;
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<KeywordNode>();
        while (r.Read()) list.Add(new KeywordNode(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.GetInt32(3)));
        return list;
    }

    /// <summary>Photos qui portent ce mot-clé (et, par défaut, l'un de ses sous-mots-clés), les plus récentes d'abord.</summary>
    public IReadOnlyList<long> PhotoIdsWithKeyword(long keywordId, bool includeDescendants = true)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = includeDescendants
            ? """
              WITH RECURSIVE sub(id) AS (SELECT $k UNION SELECT k.id FROM keywords k JOIN sub ON k.parent_id = sub.id)
              SELECT DISTINCT photo_id FROM photo_keywords WHERE keyword_id IN sub ORDER BY photo_id DESC;
              """
            : "SELECT DISTINCT photo_id FROM photo_keywords WHERE keyword_id = $k ORDER BY photo_id DESC;";
        cmd.Parameters.AddWithValue("$k", keywordId);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Mots-clés d'une photo, sous forme de chemins (« Lieux › Suisse › Lavaux »).</summary>
    public IReadOnlyList<string> GetKeywordPathsOfPhoto(long photoId, string separator = " › ")
    {
        var nodes = GetKeywordTree().ToDictionary(n => n.Id);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT keyword_id FROM photo_keywords WHERE photo_id = $p;";
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        var paths = new List<string>();
        while (r.Read())
        {
            if (!nodes.ContainsKey(r.GetInt64(0))) continue;
            paths.Add(string.Join(separator, PathOf(nodes, r.GetInt64(0))));
        }
        return paths.Order(StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Noms des mots-clés d'une photo (sans la hiérarchie), pour l'export.</summary>
    public IReadOnlyList<string> GetKeywordNamesOfPhoto(long photoId)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT k.name FROM photo_keywords pk JOIN keywords k ON k.id = pk.keyword_id
            WHERE pk.photo_id = $p GROUP BY k.id ORDER BY min(pk.source), min(pk.rowid);
            """;
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        var names = new List<string>();
        while (r.Read()) names.Add(r.GetString(0));
        return names;
    }

    private static List<string> PathOf(IReadOnlyDictionary<long, KeywordNode> nodes, long id)
    {
        var path = new List<string>();
        for (long? current = id; current is { } c && nodes.TryGetValue(c, out var node) && path.Count < 50; current = node.ParentId)
        {
            path.Insert(0, node.Name);
        }
        return path;
    }

    private string KeyOf(long id, SqliteTransaction? tx)
    {
        var state = LoadKeywordState(tx);
        var path = new List<string>();
        for (long? current = id; current is { } c && state.Nodes.TryGetValue(c, out var node) && path.Count < 50; current = node.Parent)
        {
            path.Insert(0, node.Name);
        }
        return KeywordParser.Key(path);
    }

    private void SetAlias(string alias, long? keywordId, SqliteTransaction tx) =>
        Execute("INSERT INTO keyword_aliases (alias, keyword_id) VALUES ($a, $k) ON CONFLICT(alias) DO UPDATE SET keyword_id = excluded.keyword_id;", tx,
            ("$a", alias), ("$k", (object?)keywordId ?? DBNull.Value));

    private bool IsSelfOrDescendant(long candidate, long ancestor, SqliteTransaction? tx)
    {
        var state = LoadKeywordState(tx);
        for (long? current = candidate; current is { } c; current = state.Nodes.TryGetValue(c, out var n) ? n.Parent : null)
        {
            if (c == ancestor) return true;
        }
        return false;
    }

    /// <summary>Nouveau mot-clé (par exemple un groupe « Lieux » pour ranger les autres).</summary>
    public long CreateKeyword(string name, long? parentId = null)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException(L.T("Donnez un nom au mot-clé."));
        var state = LoadKeywordState(null);
        if (state.Children.TryGetValue((parentId ?? 0, KeywordParser.Fold(name)), out var existing)) return existing;
        return InsertKeyword(name, parentId, pinned: true, null);
    }

    /// <summary>
    /// Renomme un mot-clé partout (toutes ses photos le suivent). Si un mot-clé voisin porte déjà ce nom, les deux sont fusionnés.
    /// L'ancien nom est retenu : une description qui l'emploie encore rejoindra le mot-clé renommé. Renvoie le mot-clé obtenu.
    /// </summary>
    public long RenameKeyword(long id, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0) throw new ArgumentException(L.T("Donnez un nom au mot-clé."));
        using var tx = _connection.BeginTransaction();
        var state = LoadKeywordState(tx);
        if (!state.Nodes.TryGetValue(id, out var node)) throw new InvalidOperationException(L.T("Ce mot-clé n'existe plus."));
        var oldKey = KeyOf(id, tx);
        var oldName = KeywordParser.Fold(node.Name);
        long result = id;
        if (state.Children.TryGetValue((node.Parent ?? 0, KeywordParser.Fold(newName)), out var sibling) && sibling != id)
        {
            MergeInto(id, sibling, tx);
            result = sibling;
        }
        else
        {
            Execute("UPDATE keywords SET name = $n, pinned = 1 WHERE id = $id;", tx, ("$n", newName), ("$id", id));
        }
        if (oldName != KeywordParser.Fold(newName))
        {
            SetAlias(oldKey, result, tx);
            SetAlias(oldName, result, tx);
        }
        Execute("UPDATE keywords SET pinned = 1 WHERE id = $id;", tx, ("$id", result));
        tx.Commit();
        return result;
    }

    /// <summary>Range un mot-clé sous un autre (null : à la racine), avec ses sous-mots-clés. Fusionne s'il y a déjà un voisin du même nom.</summary>
    public long MoveKeyword(long id, long? newParentId)
    {
        using var tx = _connection.BeginTransaction();
        if (newParentId is { } p && IsSelfOrDescendant(p, id, tx))
        {
            throw new InvalidOperationException(L.T("Un mot-clé ne peut pas être rangé sous lui-même ni sous l'un de ses sous-mots-clés."));
        }
        var state = LoadKeywordState(tx);
        if (!state.Nodes.TryGetValue(id, out var node)) throw new InvalidOperationException(L.T("Ce mot-clé n'existe plus."));
        var oldKey = KeyOf(id, tx);
        long result = id;
        if (state.Children.TryGetValue((newParentId ?? 0, KeywordParser.Fold(node.Name)), out var sibling) && sibling != id)
        {
            MergeInto(id, sibling, tx);
            result = sibling;
        }
        else
        {
            Execute("UPDATE keywords SET parent_id = $p, pinned = 1 WHERE id = $id;", tx, ("$p", (object?)newParentId ?? DBNull.Value), ("$id", id));
        }
        SetAlias(oldKey, result, tx);
        SetAlias(KeywordParser.Fold(node.Name), result, tx);
        if (newParentId is { } parent) Execute("UPDATE keywords SET pinned = 1 WHERE id = $id;", tx, ("$id", parent));
        Execute("UPDATE keywords SET pinned = 1 WHERE id = $id;", tx, ("$id", result));
        tx.Commit();
        return result;
    }

    /// <summary>Fusionne <paramref name="sourceId"/> dans <paramref name="targetId"/> : ses photos, ses sous-mots-clés et ses anciens noms passent au second.</summary>
    public void MergeKeywords(long sourceId, long targetId)
    {
        if (sourceId == targetId) return;
        using var tx = _connection.BeginTransaction();
        if (IsSelfOrDescendant(targetId, sourceId, tx))
        {
            throw new InvalidOperationException(L.T("Un mot-clé ne peut pas être fusionné dans l'un de ses sous-mots-clés."));
        }
        var state = LoadKeywordState(tx);
        if (!state.Nodes.TryGetValue(sourceId, out var node) || !state.Nodes.ContainsKey(targetId))
        {
            throw new InvalidOperationException(L.T("Ce mot-clé n'existe plus."));
        }
        var oldKey = KeyOf(sourceId, tx);
        MergeInto(sourceId, targetId, tx);
        SetAlias(oldKey, targetId, tx);
        SetAlias(KeywordParser.Fold(node.Name), targetId, tx);
        Execute("UPDATE keywords SET pinned = 1 WHERE id = $id;", tx, ("$id", targetId));
        tx.Commit();
    }

    private void MergeInto(long sourceId, long targetId, SqliteTransaction tx)
    {
        Execute("INSERT OR IGNORE INTO photo_keywords (photo_id, keyword_id, source) SELECT photo_id, $t, source FROM photo_keywords WHERE keyword_id = $s;", tx,
            ("$t", targetId), ("$s", sourceId));
        Execute("UPDATE keyword_aliases SET keyword_id = $t WHERE keyword_id = $s;", tx, ("$t", targetId), ("$s", sourceId));
        // Sous-mots-clés : ceux qui existent déjà sous la cible sont fusionnés à leur tour.
        var state = LoadKeywordState(tx);
        foreach (var (childId, child) in state.Nodes.Where(n => n.Value.Parent == sourceId).ToList())
        {
            if (state.Children.TryGetValue((targetId, KeywordParser.Fold(child.Name)), out var twin))
            {
                MergeInto(childId, twin, tx);
            }
            else
            {
                Execute("UPDATE keywords SET parent_id = $t WHERE id = $c;", tx, ("$t", targetId), ("$c", childId));
            }
        }
        Execute("DELETE FROM keywords WHERE id = $s;", tx, ("$s", sourceId));
    }

    /// <summary>
    /// Écarte un mot-clé : il est retiré de toutes les photos et ne reviendra pas aux prochaines synchronisations.
    /// Ses sous-mots-clés remontent d'un niveau. Les descriptions et les fichiers ne sont pas modifiés.
    /// </summary>
    public void DeleteKeyword(long id)
    {
        using var tx = _connection.BeginTransaction();
        var state = LoadKeywordState(tx);
        if (!state.Nodes.TryGetValue(id, out var node)) return;
        var key = KeyOf(id, tx);
        foreach (var (childId, child) in state.Nodes.Where(n => n.Value.Parent == id).ToList())
        {
            if (state.Children.TryGetValue((node.Parent ?? 0, KeywordParser.Fold(child.Name)), out var twin) && twin != id)
            {
                MergeInto(childId, twin, tx);
            }
            else
            {
                Execute("UPDATE keywords SET parent_id = $p, pinned = 1 WHERE id = $c;", tx, ("$p", (object?)node.Parent ?? DBNull.Value), ("$c", childId));
            }
        }
        Execute("DELETE FROM keywords WHERE id = $id;", tx, ("$id", id));
        SetAlias(key, null, tx);
        SetAlias(KeywordParser.Fold(node.Name), null, tx);
        tx.Commit();
    }

    /// <summary>Ajoute un mot-clé à des photos (à la main).</summary>
    public int AddKeywordToPhotos(long keywordId, IEnumerable<long> photoIds)
    {
        var n = 0;
        using var tx = _connection.BeginTransaction();
        foreach (var photoId in photoIds.Distinct())
        {
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO photo_keywords (photo_id, keyword_id, source) SELECT $p, $k, 3 WHERE EXISTS (SELECT 1 FROM photos WHERE id = $p);";
            cmd.Parameters.AddWithValue("$p", photoId);
            cmd.Parameters.AddWithValue("$k", keywordId);
            n += cmd.ExecuteNonQuery();
        }
        Execute("UPDATE keywords SET pinned = 1 WHERE id = $id;", tx, ("$id", keywordId));
        tx.Commit();
        return n;
    }

    /// <summary>Photos rattachées à un catalogue Lightroom : catalogue et identifiant du fichier dans ce catalogue.</summary>
    public IReadOnlyList<(long PhotoId, string Catalog, long FileId)> GetLightroomFileIds()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT photo_id, catalog_path, lr_file_id FROM lightroom_refs ORDER BY catalog_path;";
        using var r = cmd.ExecuteReader();
        var list = new List<(long, string, long)>();
        while (r.Read()) list.Add((r.GetInt64(0), r.GetString(1), r.GetInt64(2)));
        return list;
    }
}
