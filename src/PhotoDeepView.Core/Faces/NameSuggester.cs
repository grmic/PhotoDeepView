using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Faces;

/// <summary>
/// Auto-complétion des noms de personnes (2.3) : à chaque lettre tapée, les personnes déjà nommées dont le nom, ou
/// un mot du nom, commence par la saisie. Accents et majuscules sont ignorés (« elo » trouve « Éloïse »), comme
/// lorsque la base regroupe deux noms identiques, pour éviter les doublons.
/// </summary>
public static class NameSuggester
{
    /// <summary>
    /// Ordre de la liste : les personnes les plus souvent nommées d'abord (nombre de visages), puis l'ordre alphabétique.
    /// La liste filtrée garde cet ordre.
    /// </summary>
    public static IReadOnlyList<Person> Order(IEnumerable<Person> persons) =>
        persons.OrderByDescending(p => p.FaceCount).ThenBy(p => PhotoDatabase.FoldText(p.Name), StringComparer.Ordinal).ToList();

    /// <summary>Le nom convient à la saisie : il commence par elle, ou l'un de ses mots commence par elle.</summary>
    public static bool Matches(string name, string? typed)
    {
        var query = PhotoDatabase.FoldText(typed?.Trim());
        if (query.Length == 0) return true;
        var folded = PhotoDatabase.FoldText(name);
        if (folded.StartsWith(query, StringComparison.Ordinal)) return true;
        for (var i = 1; i < folded.Length; i++)
        {
            if (!char.IsLetterOrDigit(folded[i - 1]) && folded.AsSpan(i).StartsWith(query, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Suggestions pour une saisie, au plus <paramref name="max"/>, dans l'ordre de <see cref="Order"/>.</summary>
    public static IReadOnlyList<Person> Suggest(IEnumerable<Person> persons, string? typed, int max = 10) =>
        Order(persons).Where(p => Matches(p.Name, typed)).Take(max).ToList();

    /// <summary>
    /// Personne existante à laquelle le nom saisi sera rattaché (même nom aux accents et majuscules près), ou null
    /// pour une nouvelle personne.
    /// </summary>
    public static Person? Existing(IEnumerable<Person> persons, string? typed)
    {
        var query = PhotoDatabase.FoldText(typed?.Trim());
        return query.Length == 0 ? null : Order(persons).FirstOrDefault(p => PhotoDatabase.FoldText(p.Name.Trim()) == query);
    }
}
