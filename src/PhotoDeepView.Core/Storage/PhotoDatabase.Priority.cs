using System.Globalization;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Storage;

/// <summary>2.6 : priorités de la description par l'IA.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Photos indexées pas encore décrites par l'IA, par ordre de chemin.</summary>
    public IReadOnlyList<PendingPhoto> GetPendingDescription()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, path, taken_at FROM photos WHERE status <> $described ORDER BY path;";
        cmd.Parameters.AddWithValue("$described", (int)PhotoStatus.Described);
        using var r = cmd.ExecuteReader();
        var list = new List<PendingPhoto>();
        while (r.Read())
        {
            DateTimeOffset? taken = !r.IsDBNull(2) && DateTimeOffset.TryParse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;
            list.Add(new PendingPhoto(r.GetInt64(0), r.GetString(1), taken));
        }
        return list;
    }

    /// <summary>Photos de la base qui répondent à ce critère de priorité.</summary>
    public IReadOnlySet<long> IdsMatching(PriorityRule rule)
    {
        var parameters = new List<(string Name, object Value)>();
        var conditions = new List<string>();
        if (rule.Technical.ToSql(parameters) is { } tech) conditions.Add(tech);
        if (rule.Folders.Count > 0)
        {
            conditions.Add("(" + string.Join(" OR ", rule.Folders.Select((f, i) =>
            {
                parameters.Add(($"$pr_f{i}", f));
                return $"pdv_under(path, $pr_f{i})";
            })) + ")");
        }
        if (rule.MinRating is { } rating)
        {
            conditions.Add("id IN (SELECT photo_id FROM photo_tech WHERE rating >= $pr_rating)");
            parameters.Add(("$pr_rating", rating));
        }
        if (!string.IsNullOrWhiteSpace(rule.Label))
        {
            conditions.Add("id IN (SELECT photo_id FROM photo_tech WHERE pdv_fold(label) = pdv_fold($pr_label))");
            parameters.Add(("$pr_label", rule.Label.Trim()));
        }
        if (rule.LightroomCatalog is "*")
        {
            conditions.Add("id IN (SELECT photo_id FROM lightroom_refs)");
        }
        else if (!string.IsNullOrWhiteSpace(rule.LightroomCatalog))
        {
            conditions.Add("id IN (SELECT photo_id FROM lightroom_refs WHERE catalog_path = $pr_cat COLLATE NOCASE)");
            parameters.Add(("$pr_cat", rule.LightroomCatalog));
        }
        if (!string.IsNullOrWhiteSpace(rule.Series))
        {
            conditions.Add("id IN (SELECT sp.photo_id FROM series_photos sp JOIN series s ON s.id = sp.series_id WHERE pdv_fold(s.name) = pdv_fold($pr_series))");
            parameters.Add(("$pr_series", rule.Series.Trim()));
        }
        switch (rule.People)
        {
            case PriorityPeople.Faces:
                conditions.Add("id IN (SELECT photo_id FROM faces WHERE ignored = 0)");
                break;
            case PriorityPeople.Named:
                conditions.Add("id IN (SELECT photo_id FROM faces WHERE person_id IS NOT NULL)");
                break;
        }
        if (!string.IsNullOrWhiteSpace(rule.Keyword))
        {
            conditions.Add("""
                id IN (WITH RECURSIVE kw(id) AS (
                           SELECT id FROM keywords WHERE pdv_fold(name) = pdv_fold($pr_kw)
                           UNION SELECT k.id FROM keywords k JOIN kw ON k.parent_id = kw.id)
                       SELECT pk.photo_id FROM photo_keywords pk WHERE pk.keyword_id IN kw)
                """);
            parameters.Add(("$pr_kw", rule.Keyword.Trim()));
        }
        if (rule.AddedWithinDays is { } days)
        {
            // Pas de date d'ajout dans la base : les plus grands identifiants sont les derniers ajoutés,
            // et updated_utc date la première écriture d'une photo jamais décrite.
            conditions.Add("updated_utc >= $pr_added");
            parameters.Add(("$pr_added", Iso(DateTimeOffset.UtcNow.AddDays(-Math.Max(0, days)))));
        }
        if (rule.PhotoIds.Count > 0)
        {
            conditions.Add("id IN (SELECT value FROM json_each($pr_ids))");
            parameters.Add(("$pr_ids", "[" + string.Join(",", rule.PhotoIds) + "]"));
        }

        var where = conditions.Count == 0 ? string.Empty : " WHERE " + string.Join(" AND ", conditions);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, path FROM photos" + where + ";";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        var ids = new HashSet<long>();
        var mounted = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var path = r.GetString(1);
                if (rule.FileTypes != PriorityFileTypes.Any && (rule.FileTypes & PriorityRule.TypeOf(path)) == 0) continue;
                if (rule.ExternalConnected)
                {
                    if (Files.VolumeInfo.ExternalRootOf(path) is not { } root) continue;
                    if (!(mounted.TryGetValue(root, out var on) ? on : mounted[root] = Directory.Exists(root))) continue;
                }
                ids.Add(r.GetInt64(0));
            }
        }
        if (!string.IsNullOrWhiteSpace(rule.Collection)
            && GetCollections().FirstOrDefault(c => string.Equals(c.Name, rule.Collection.Trim(), StringComparison.OrdinalIgnoreCase)) is { } collection)
        {
            ids.IntersectWith(IdsOfCollection(collection));
        }
        if (!string.IsNullOrWhiteSpace(rule.Query)) ids.IntersectWith(IdsMatching(rule.Query!));
        return ids;
    }

    /// <summary>Photos d'une collection intelligente : sa requête de filtres, ou sa recherche classique.</summary>
    public IReadOnlySet<long> IdsOfCollection(SmartCollection collection)
    {
        if (!Core.Search.Filters.FilterQuery.IsFilter(collection.Query))
        {
            return Search(collection.Query, int.MaxValue, tech: collection.Technical).Select(p => p.Id).ToHashSet();
        }
        if (!Core.Search.Filters.FilterQuery.TryParse(collection.Query, out var query, out _)) return new HashSet<long>();
        var ids = RunFilter(query!).Ids.ToHashSet();
        if (query!.Text.Length > 0 || collection.Technical is not null)
        {
            ids.IntersectWith(Search(query.Text, int.MaxValue, tech: collection.Technical).Select(p => p.Id));
        }
        return ids;
    }

    /// <summary>Catalogues Lightroom où des photos de la base sont référencées.</summary>
    public IReadOnlyList<string> GetLightroomCatalogs() => Strings("SELECT DISTINCT catalog_path FROM lightroom_refs ORDER BY catalog_path;");
}
