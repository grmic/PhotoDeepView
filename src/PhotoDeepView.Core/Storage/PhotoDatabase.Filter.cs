using System.Globalization;
using Microsoft.Data.Sqlite;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search.Filters;

namespace PhotoDeepView.Core.Storage;

/// <summary>Photos trouvées par une requête de filtres, dans l'ordre demandé.</summary>
public sealed record FilterResult(IReadOnlyList<long> Ids, bool Truncated);

/// <summary>Requête de filtres arrêtée parce qu'elle prenait trop de temps.</summary>
public sealed class FilterTimeoutException(string message) : Exception(message);

/// <summary>2.7 : exécution du langage de filtres, sur une connexion en lecture seule.</summary>
public sealed partial class PhotoDatabase
{
    /// <summary>Plafond de résultats d'une requête de filtres.</summary>
    public const int FilterResultCap = 100_000;

    /// <summary>Durée maximale d'une requête de filtres.</summary>
    public static readonly TimeSpan FilterTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Traduit l'arbre d'une requête en condition SQL. Les valeurs ne sont jamais dans le texte : seulement en paramètres.</summary>
    public static (string Where, IReadOnlyList<(string Name, object Value)> Parameters) CompileFilter(FilterQuery query)
    {
        var parameters = new List<(string Name, object Value)>();
        var where = query.Root is null ? "1 = 1" : Compile(query.Root, parameters);
        return (where, parameters);
    }

    private static string Compile(FilterNode node, List<(string Name, object Value)> parameters) => node switch
    {
        FilterAnd and => "(" + string.Join(" AND ", and.Items.Select(i => Compile(i, parameters))) + ")",
        FilterOr or => "(" + string.Join(" OR ", or.Items.Select(i => Compile(i, parameters))) + ")",
        FilterNot not => "NOT coalesce(" + Compile(not.Item, parameters) + ", 0)",
        FilterCondition c => CompileCondition(c, parameters),
        _ => throw new InvalidOperationException(),
    };

    private static string CompileCondition(FilterCondition c, List<(string Name, object Value)> parameters)
    {
        var name = "$fq" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.AddRange(c.Field.Parameters(c.Value, name));
        var negate = c.Op == FilterOp.NotEqual;
        var sql = c.Field.Sql(negate ? FilterOp.Equal : c.Op, c.Value, name);
        return negate ? "NOT coalesce(" + sql + ", 0)" : "(" + sql + ")";
    }

    /// <summary>
    /// Photos qui répondent à la requête. La recherche passe par une connexion à part, ouverte en lecture seule
    /// (« query_only ») : même en cas d'erreur, elle ne peut rien modifier. Elle est arrêtée après <see cref="FilterTimeout"/>.
    /// </summary>
    public FilterResult RunFilter(FilterQuery query, int limit = FilterResultCap, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        var (where, parameters) = CompileFilter(query);
        var order = query.Sort.Count == 0 ? "id DESC"
            : string.Join(", ", query.Sort.Select(s => FilterField.SortSql(s.FieldId) + (s.Descending ? " DESC" : " ASC") + " NULLS LAST")) + ", id DESC";
        return ExecuteFilter(where, parameters, order, limit, timeout ?? FilterTimeout, cancellationToken);
    }

    /// <summary>Exécute une condition déjà construite par <see cref="CompileFilter"/>, en lecture seule et avec un délai maximal.</summary>
    internal FilterResult ExecuteFilter(string where, IReadOnlyList<(string Name, object Value)> parameters, string order, int limit,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, FilterResultCap);
        using var connection = OpenReadOnly();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT id FROM photos WHERE {where} ORDER BY {order} LIMIT {limit + 1};";
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        var ids = new List<long>();
        using var timer = new Timer(_ => Interrupt(connection), null, timeout, Timeout.InfiniteTimeSpan);
        using var registration = cancellationToken.Register(() => Interrupt(connection));
        try
        {
            using var r = cmd.ExecuteReader();
            while (r.Read()) ids.Add(r.GetInt64(0));
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 9) // SQLITE_INTERRUPT
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new FilterTimeoutException(L.F("La requête a été arrêtée après {0} secondes : précisez-la.", Math.Max(1, (int)Math.Round(timeout.TotalSeconds))));
        }
        var truncated = ids.Count > limit;
        if (truncated) ids.RemoveAt(ids.Count - 1);
        return new FilterResult(ids, truncated);
    }

    /// <summary>Photos qui répondent à une requête enregistrée (aucune si elle est refusée).</summary>
    public IReadOnlySet<long> IdsMatching(string filterQuery)
    {
        if (!FilterQuery.TryParse(filterQuery, out var query, out _)) return new HashSet<long>();
        return RunFilter(query!).Ids.ToHashSet();
    }

    /// <summary>Valeurs connues d'un champ, pour l'auto-complétion (personnes, appareils, objectifs, mots-clés…).</summary>
    public IReadOnlyList<string> GetFilterValues(string fieldId) => fieldId switch
    {
        "person" => GetPersons().Select(p => p.Name).ToList(),
        "camera" => GetCameraChoices(),
        "lens" => GetLensChoices(),
        "model" => GetDescriptionModels().Select(m => m.Model).ToList(),
        "label" => GetLabelChoices(),
        "keyword" => Strings("SELECT DISTINCT name FROM keywords ORDER BY name COLLATE NOCASE LIMIT 2000;"),
        "series" => GetSeries().Select(s => s.Name).ToList(),
        "catalog" => GetLightroomCatalogs().Select(c => Path.GetFileNameWithoutExtension(FileNameOf(c))).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
        _ => [],
    };

    private static void Interrupt(SqliteConnection connection)
    {
        try
        {
            if (connection.Handle is { } handle) SQLitePCL.raw.sqlite3_interrupt(handle);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Connexion en lecture seule sur le même fichier, avec les seules fonctions dont les filtres ont besoin.</summary>
    private SqliteConnection OpenReadOnly()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _connection.DataSource,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA query_only = ON; PRAGMA trusted_schema = OFF;";
            pragma.ExecuteNonQuery();
        }
        connection.CreateFunction("pdv_fold", (string? text) => Fold(text), isDeterministic: true);
        connection.CreateFunction("pdv_like", (string? text) => "%" + Fold(text).Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%", isDeterministic: true);
        connection.CreateFunction("pdv_under", (string? path, string? root) => Locations.LocationFilter.IsUnder(path, root ?? string.Empty), isDeterministic: true);
        connection.CreateFunction("pdv_filename", (string? path) => FileNameOf(path), isDeterministic: true);
        connection.CreateFunction("pdv_stem", (string? path) => Path.GetFileNameWithoutExtension(FileNameOf(path)), isDeterministic: true);
        connection.CreateFunction("pdv_type", (string? path) => PriorityRule.TypeOf(path ?? string.Empty) switch
        {
            PriorityFileTypes.Raw => "raw",
            PriorityFileTypes.Jpeg => "jpeg",
            PriorityFileTypes.Heic => "heic",
            _ => "other",
        }, isDeterministic: true);
        return connection;
    }

    /// <summary>Nom du fichier, que le chemin vienne de Windows ou de macOS.</summary>
    private static string FileNameOf(string? path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;
        var cut = path.LastIndexOfAny(['/', '\\']);
        return cut < 0 ? path : path[(cut + 1)..];
    }
}
