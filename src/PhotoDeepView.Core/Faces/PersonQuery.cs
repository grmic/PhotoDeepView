using System.Text.RegularExpressions;
using PhotoDeepView.Core.Search;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.Core.Faces;

/// <summary>
/// Repère les personnes nommées dans une recherche en langage naturel (« Marie à la plage ») :
/// les photos sont alors limitées à celles où ces personnes apparaissent, et le reste de la phrase est cherché normalement.
/// </summary>
public static class PersonQuery
{
    public sealed record Match(IReadOnlyList<Person> Persons, string Remaining)
    {
        /// <summary>Vrai si la phrase ne contient rien d'autre que des noms (« photos de Marie et Paul »).</summary>
        public bool OnlyNames => FrenchStopWords.Significant(FrenchStopWords.StripRequest(Remaining)).Count == 0;
    }

    public static Match Find(string query, IReadOnlyList<Person> persons)
    {
        var folded = PhotoDatabase.Fold(query);
        var remaining = query;
        var found = new List<Person>();
        // Noms les plus longs d'abord : « Marie Claire » avant « Marie ».
        foreach (var person in persons.OrderByDescending(p => p.Name.Length))
        {
            var name = PhotoDatabase.Fold(person.Name).Trim();
            if (name.Length < 2) continue;
            var pattern = new Regex(@"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])");
            var m = pattern.Match(folded);
            if (!m.Success) continue;
            found.Add(person);
            // Fold garde la longueur pour les textes ordinaires (sauf caractères décomposés) : on retire le nom de la phrase d'origine si possible.
            remaining = folded.Length == query.Length
                ? remaining.Remove(m.Index, m.Length).Insert(m.Index, new string(' ', m.Length))
                : pattern.Replace(PhotoDatabase.Fold(remaining), " ");
            folded = folded.Remove(m.Index, m.Length).Insert(m.Index, new string(' ', m.Length));
        }
        return new Match(found, Regex.Replace(remaining, @"\s+", " ").Trim());
    }
}
