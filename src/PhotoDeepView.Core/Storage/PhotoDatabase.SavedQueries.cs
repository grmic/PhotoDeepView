using System.Globalization;
using PhotoDeepView.Core.Search.Filters;

namespace PhotoDeepView.Core.Storage;

/// <summary>Requête du langage de filtres enregistrée : nom choisi et forme neutre.</summary>
public sealed record SavedQuery(long Id, string Name, string Query, DateTimeOffset CreatedUtc)
{
    /// <summary>La requête dans la langue de l'interface.</summary>
    public string Display => FilterQuery.Localize(Query);

    /// <summary>Faux si la requête ne passe plus la vérification (elle n'est alors pas exécutée).</summary>
    public bool IsValid => FilterQuery.TryParse(Query, out _, out _);
}

/// <summary>2.7 : requêtes enregistrées (« Mes requêtes »).</summary>
public sealed partial class PhotoDatabase
{
    public const int SavedQueryNameMaxLength = 100;

    public IReadOnlyList<SavedQuery> GetSavedQueries()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT id, name, query, created_utc FROM saved_queries ORDER BY name COLLATE NOCASE;";
        using var r = cmd.ExecuteReader();
        var list = new List<SavedQuery>();
        while (r.Read())
        {
            list.Add(new SavedQuery(r.GetInt64(0), r.GetString(1), r.GetString(2), DateTimeOffset.Parse(r.GetString(3), CultureInfo.InvariantCulture)));
        }
        return list;
    }

    /// <summary>
    /// Enregistre une requête sous ce nom (un nom déjà pris est remplacé). La requête est vérifiée comme si elle
    /// était tapée, puis gardée en forme neutre. Lève <see cref="FilterSyntaxException"/> si elle est refusée.
    /// </summary>
    public long SaveQuery(string name, string query)
    {
        name = name.Trim();
        if (name.Length == 0 || name.Length > SavedQueryNameMaxLength || name.Any(char.IsControl))
        {
            throw new ArgumentException(Localization.L.F("Nom de requête vide ou trop long ({0} caractères au plus).", SavedQueryNameMaxLength), nameof(name));
        }
        var neutral = FilterQuery.Parse(query).ToNeutral();
        // Même nom, accents et majuscules ignorés (NOCASE de SQLite ne replie que l'ASCII) : la requête est remplacée.
        if (Scalar2("SELECT id FROM saved_queries WHERE pdv_fold(name) = pdv_fold($name);", ("$name", name)) is long existing)
        {
            Execute("UPDATE saved_queries SET query = $query WHERE id = $id;", null, ("$query", neutral), ("$id", existing));
            return existing;
        }
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "INSERT INTO saved_queries(name, query, created_utc) VALUES ($name, $query, $now) RETURNING id;";
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$query", neutral);
        cmd.Parameters.AddWithValue("$now", Iso(DateTimeOffset.UtcNow));
        return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Comme <see cref="SaveQuery"/>, mais renvoie faux au lieu de lever une exception (import, sauvegarde).</summary>
    public bool TrySaveQuery(string name, string query)
    {
        try
        {
            SaveQuery(name, query);
            return true;
        }
        catch (Exception ex) when (ex is FilterSyntaxException or ArgumentException)
        {
            return false;
        }
    }

    public void DeleteSavedQuery(long id) => Execute("DELETE FROM saved_queries WHERE id = $id;", null, ("$id", id));
}
