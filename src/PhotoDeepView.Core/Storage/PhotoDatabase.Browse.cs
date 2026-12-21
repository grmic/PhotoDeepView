using System.Globalization;
using PhotoDeepView.Core.Scanning;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.Core.Storage;

/// <summary>2.11 : ordre de la liste principale (recherche classique et base entière).</summary>
public enum ResultsOrder
{
    /// <summary>Date de prise de vue, les plus récentes d'abord (date du fichier si la photo n'en a pas).</summary>
    TakenDesc = 0,

    /// <summary>Par dossier puis par nom de fichier (chemin complet, ordre alphabétique).</summary>
    Folder = 1,

    /// <summary>Les plus récemment indexées d'abord (l'ordre d'avant la 2.11).</summary>
    IndexedDesc = 2,
}

public sealed partial class PhotoDatabase
{
    /// <summary>
    /// 2.11 : identifiants de toutes les photos qui répondent à la recherche classique, dans l'ordre demandé, sans limite.
    /// Avant, la liste s'arrêtait aux 2000 photos les plus récemment indexées : sur une grande base, les vraies photos
    /// n'y entraient jamais. Les fiches sont lues ensuite par paquets, seulement pour les lignes affichées.
    /// </summary>
    public IReadOnlyList<long> SearchIds(string query, ResultsOrder order = ResultsOrder.TakenDesc,
        Locations.LocationScope? scope = null, TechnicalFilter? tech = null)
    {
        var (where, parameters) = SearchCondition(query, scope: scope, tech: tech);
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = $"SELECT id FROM photos {where} ORDER BY {OrderClause(order)};";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    /// <summary>Clause de tri (texte fixe, jamais construit à partir d'une saisie).</summary>
    internal static string OrderClause(ResultsOrder order) => order switch
    {
        ResultsOrder.Folder => "path COLLATE NOCASE, id",
        ResultsOrder.IndexedDesc => "id DESC",
        _ => "coalesce(taken_at, modified_utc) DESC, id DESC",
    };

    /// <summary>
    /// 2.11 : photos déjà indexées que les règles d'exclusion écarteraient aujourd'hui (dossier ignoré, dossier de
    /// logiciel, image trop petite). Rien n'est modifié : la fenêtre propose ensuite de les mettre à la corbeille.
    /// </summary>
    public IReadOnlyList<long> FindExcludedByRules(ScanRules rules, ScanRuleChecker checker, CancellationToken cancellationToken = default)
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT p.id, p.path, t.width, t.height
            FROM photos p LEFT JOIN photo_tech t ON t.photo_id = p.id;
            """;
        using var r = cmd.ExecuteReader();
        var ids = new List<long>();
        while (r.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = r.GetString(1);
            int? width = r.IsDBNull(2) ? null : r.GetInt32(2);
            int? height = r.IsDBNull(3) ? null : r.GetInt32(3);
            if (rules.IsTooSmall(path, width, height) || checker.Excludes(path)) ids.Add(r.GetInt64(0));
        }
        return ids;
    }

    /// <summary>Nombre de photos de la base (pour le résumé sous la recherche).</summary>
    public int CountPhotos() => Convert.ToInt32(Scalar("SELECT count(*) FROM photos;"), CultureInfo.InvariantCulture);
}
