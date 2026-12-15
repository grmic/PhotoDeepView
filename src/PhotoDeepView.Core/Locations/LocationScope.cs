namespace PhotoDeepView.Core.Locations;

/// <summary>
/// Filtre « Emplacements » appliqué à une recherche : le filtre choisi et la liste de tous les emplacements connus
/// (pour reconnaître les photos qui ne sont dans aucun).
/// </summary>
public sealed record LocationScope(LocationFilter Filter, IReadOnlyList<string> AllRoots)
{
    public bool Accepts(string path) => Filter.Accepts(path, AllRoots);

    /// <summary>Condition SQL sur la colonne <c>path</c> (null si le filtre n'élimine rien) ; ajoute ses paramètres.</summary>
    internal string? ToSql(List<(string Name, object Value)> parameters)
    {
        if (Filter.IsEverything(AllRoots)) return null;
        var parts = new List<string>();
        for (var i = 0; i < Filter.Roots.Count; i++)
        {
            parameters.Add(($"$locr{i}", Filter.Roots[i]));
            parts.Add($"pdv_under(path, $locr{i})");
        }
        if (Filter.IncludeOthers)
        {
            var known = new List<string>();
            for (var i = 0; i < AllRoots.Count; i++)
            {
                parameters.Add(($"$loca{i}", AllRoots[i]));
                known.Add($"pdv_under(path, $loca{i})");
            }
            parts.Add(known.Count == 0 ? "1" : "NOT (" + string.Join(" OR ", known) + ")");
        }
        return parts.Count == 0 ? "0" : "(" + string.Join(" OR ", parts) + ")";
    }
}
