using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Search.Filters;

/// <summary>Proposition d'auto-complétion : remplace <see cref="Length"/> caractères à partir de <see cref="Start"/>.</summary>
public sealed record FilterSuggestion(string Text, string Detail, int Start, int Length)
{
    public string Apply(string input) => input[..Start] + Text + input[(Start + Length)..];

    public override string ToString() => Detail.Length == 0 ? Text : Text + "   " + Detail;
}

/// <summary>Auto-complétion du langage de filtres : champs et mots de la langue courante, puis valeurs connues.</summary>
public static class FilterSuggester
{
    public const int MaxSuggestions = 12;

    /// <summary>Propositions pour le mot en cours de saisie (juste avant <paramref name="caret"/>).</summary>
    /// <param name="knownValues">Valeurs connues d'un champ (personnes, appareils, objectifs, mots-clés…), par identifiant neutre.</param>
    public static IReadOnlyList<FilterSuggestion> Suggest(string input, int caret, Func<string, IReadOnlyList<string>>? knownValues = null)
    {
        if (!FilterQuery.IsFilter(input)) return [];
        caret = Math.Clamp(caret, 0, input.Length);
        var prefixEnd = input.IndexOf(FilterQuery.Prefix, StringComparison.Ordinal) + 1;
        if (caret < prefixEnd) return [];
        // Après « | » : texte libre, rien à proposer.
        var bar = FilterQuery.FindTextSeparator(input, prefixEnd);
        if (bar >= 0 && caret > bar) return [];

        var start = caret;
        var quoted = input[prefixEnd..caret].Count(c => c == '"') % 2 == 1;
        while (start > prefixEnd)
        {
            var c = input[start - 1];
            if (c == '"') quoted = !quoted;
            if (!quoted && (char.IsWhiteSpace(c) || c is '(' or ')' || (c == '!' && (start >= input.Length || input[start] != '=')))) break;
            start--;
        }
        var token = input[start..caret];
        var opIndex = token.IndexOfAny([':', '=', '<', '>', '~', '!']);
        var list = new List<FilterSuggestion>();
        if (opIndex <= 0)
        {
            if (token.Length == 0 && caret > prefixEnd && !char.IsWhiteSpace(input[caret - 1]) && input[caret - 1] != '(') return [];
            var folded = FilterVocabulary.Fold(token);
            foreach (var field in FilterField.All)
            {
                var word = FilterVocabulary.FieldWord(field.Id);
                var all = FilterVocabulary.Current.Fields.GetValueOrDefault(field.Id) ?? [word];
                if (!all.Any(w => FilterVocabulary.Fold(w).StartsWith(folded, StringComparison.Ordinal))) continue;
                var text = field.Kind is FilterKind.Number or FilterKind.Date ? word : word + ":";
                list.Add(new FilterSuggestion(text, Describe(field), start, caret - start));
            }
            foreach (var logic in new[] { "and", "or", "not", "sort" })
            {
                var word = FilterVocabulary.LogicWord(logic);
                if (folded.Length == 0 || !FilterVocabulary.Fold(word).StartsWith(folded, StringComparison.Ordinal)) continue;
                list.Add(new FilterSuggestion(logic == "sort" ? word + ":" : word + " ", string.Empty, start, caret - start));
            }
            return list.Take(MaxSuggestions).ToList();
        }

        var fieldWord = token[..opIndex];
        var opEnd = opIndex + 1;
        if (opEnd < token.Length && token[opEnd] == '=') opEnd++;
        var head = token[..opEnd];
        var valuePrefix = token[opEnd..].TrimStart('"');
        var foldedValue = FilterVocabulary.Fold(valuePrefix);
        IEnumerable<string> values;
        if (FilterVocabulary.FindLogic(fieldWord) == "sort")
        {
            values = FilterField.SortKeys.SelectMany(k => new[] { FilterVocabulary.FieldWord(k) + "-", FilterVocabulary.FieldWord(k) + "+" });
        }
        else if (FilterVocabulary.FindField(fieldWord) is { } id && FilterField.Get(id) is { } field)
        {
            values = field.Kind switch
            {
                FilterKind.Choice => field.Choices.Select(FilterVocabulary.ValueWord).Concat(id == "ratio" ? ["3:2", "4:3", "16:9", "1:1", "5:4"] : []),
                FilterKind.YesNo => [FilterVocabulary.ValueWord("yes"), FilterVocabulary.ValueWord("no")],
                FilterKind.Text => (knownValues?.Invoke(id) ?? []).Concat(["*"]),
                _ => knownValues?.Invoke(id) ?? [],
            };
        }
        else
        {
            return [];
        }
        foreach (var value in values.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var f = FilterVocabulary.Fold(value);
            if (foldedValue.Length > 0 && !f.StartsWith(foldedValue, StringComparison.Ordinal) && !f.Contains(foldedValue, StringComparison.Ordinal)) continue;
            list.Add(new FilterSuggestion(head + FilterQuery.Quote(value), string.Empty, start, caret - start));
        }
        // Les valeurs qui commencent par la saisie d'abord.
        return list.OrderBy(s => FilterVocabulary.Fold(s.Text[head.Length..].Trim('"')).StartsWith(foldedValue, StringComparison.Ordinal) ? 0 : 1)
            .Take(MaxSuggestions).ToList();
    }

    /// <summary>Courte explication d'un champ (aide et auto-complétion).</summary>
    public static string Describe(FilterField field) => field.Id switch
    {
        "camera" => L.T("appareil photo (marque et modèle)"),
        "lens" => L.T("objectif (modèle, focale)"),
        "focal" => L.T("focale en mm"),
        "focal35" => L.T("focale équivalente 24×36 en mm"),
        "aperture" => L.T("ouverture (f/1.8)"),
        "iso" => L.T("sensibilité ISO"),
        "shutter" => L.T("vitesse (1/1000, 2s)"),
        "rating" => L.T("note de 0 à 5 étoiles"),
        "label" => L.T("étiquette de couleur"),
        "width" => L.T("largeur en pixels"),
        "height" => L.T("hauteur en pixels"),
        "orientation" => L.T("paysage, portrait, carré, panoramique"),
        "ratio" => L.T("proportions (3:2, 16:9…)"),
        "date" => L.T("date de prise de vue (2026, 2026-05, 2026-05-01)"),
        "year" => L.T("année de prise de vue"),
        "month" => L.T("mois de prise de vue (1 à 12 ou nom)"),
        "person" => L.T("personne nommée"),
        "faces" => L.T("nombre de visages"),
        "keyword" => L.T("mot-clé (sous-mots-clés compris)"),
        "series" => L.T("série"),
        "catalog" => L.T("catalogue Lightroom"),
        "folder" => L.T("dossier (avec ses sous-dossiers)"),
        "name" => L.T("nom du fichier"),
        "type" => L.T("raw, jpeg, heic, autre"),
        "state" => L.T("disponible, hors ligne, déplacée, introuvable"),
        "description" => L.T("description écrite par l'IA ou corrigée"),
        "elements" => L.T("inventaire des éléments visibles"),
        "described" => L.T("décrite par l'IA (oui ou non)"),
        "edited" => L.T("fiche corrigée à la main (oui ou non)"),
        "gps" => L.T("coordonnées GPS (oui ou non)"),
        "model" => L.T("modèle d'IA qui a rédigé la description"),
        "proposal" => L.T("nouvelle description à comparer (oui ou non)"),
        "nature" => L.T("photo, illustration, dessin, capture, document, ia, inconnue"),
        _ => string.Empty,
    };
}
