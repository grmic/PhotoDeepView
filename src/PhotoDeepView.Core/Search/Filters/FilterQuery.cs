using System.Globalization;
using System.Text;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Search.Filters;

/// <summary>Opérateurs du langage de filtres : symboles identiques dans toutes les langues.</summary>
public enum FilterOp
{
    /// <summary>« : » : correspond (contient pour un texte, égal pour un nombre ou une valeur choisie).</summary>
    Matches,
    Equal,
    NotEqual,
    Less,
    Greater,
    LessOrEqual,
    GreaterOrEqual,

    /// <summary>« ~ » : contient.</summary>
    Contains,
}

/// <summary>Nœud de l'arbre d'une requête analysée.</summary>
public abstract record FilterNode;

public sealed record FilterAnd(IReadOnlyList<FilterNode> Items) : FilterNode;

public sealed record FilterOr(IReadOnlyList<FilterNode> Items) : FilterNode;

public sealed record FilterNot(FilterNode Item) : FilterNode;

/// <summary>Une condition « champ opérateur valeur », dont la valeur a déjà été vérifiée pour ce champ.</summary>
public sealed record FilterCondition(FilterField Field, FilterOp Op, FilterValue Value) : FilterNode;

/// <summary>Tri demandé (« tri:date- »).</summary>
public sealed record FilterSort(string FieldId, bool Descending);

/// <summary>Requête refusée : message clair et position (en caractères, depuis le début de la saisie).</summary>
public sealed class FilterSyntaxException(string message, int position) : Exception(message)
{
    public int Position { get; } = position;
}

/// <summary>
/// Requête du langage de filtres (« ? objectif:85mm et iso&gt;=3200 | enfants sur la plage »).
/// Le texte tapé n'est jamais transformé en SQL : il est analysé en arbre selon une grammaire stricte, chaque champ
/// est vérifié dans une liste fermée, chaque valeur contrôlée selon son type ; seul cet arbre est ensuite traduit
/// en SQL, avec des valeurs toujours passées en paramètres.
/// </summary>
public sealed class FilterQuery
{
    public const char Prefix = '?';
    public const int MaxLength = 1000;
    public const int MaxDepth = 8;
    public const int MaxConditions = 40;
    public const int MaxValueLength = 200;

    private FilterQuery(FilterNode? root, IReadOnlyList<FilterSort> sort, string text)
    {
        Root = root;
        Sort = sort;
        Text = text;
    }

    /// <summary>Conditions (null : toutes les photos, par exemple « ? tri:date- | plage »).</summary>
    public FilterNode? Root { get; }

    public IReadOnlyList<FilterSort> Sort { get; }

    /// <summary>Texte libre après « | », cherché comme d'habitude (classique ou langage naturel).</summary>
    public string Text { get; }

    /// <summary>
    /// 2.9 : copie de la requête dont les valeurs de texte et le texte libre passent par <paramref name="map"/>
    /// (anonymisation : noms des personnes, dossiers). Les guillemets sont remis au besoin par <see cref="ToNeutral"/>.
    /// </summary>
    public FilterQuery MapText(Func<string, string> map)
    {
        FilterNode Map(FilterNode node) => node switch
        {
            FilterAnd and => new FilterAnd(and.Items.Select(Map).ToList()),
            FilterOr or => new FilterOr(or.Items.Select(Map).ToList()),
            FilterNot not => new FilterNot(Map(not.Item)),
            FilterCondition { Field.Kind: FilterKind.Text, Value.EnumId: null } c when map(c.Value.Neutral) is var v && v != c.Value.Neutral
                => c with { Value = new FilterValue(v, v) },
            _ => node,
        };
        return new FilterQuery(Root is null ? null : Map(Root), Sort, map(Text));
    }

    /// <summary>Vrai si la saisie est une requête du langage de filtres (elle commence par « ? »).</summary>
    public static bool IsFilter(string? input) => input is not null && input.TrimStart().StartsWith(Prefix);

    /// <summary>Analyse une saisie commençant par « ? ». Lève <see cref="FilterSyntaxException"/> si elle est refusée.</summary>
    public static FilterQuery Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Length > MaxLength)
        {
            throw new FilterSyntaxException(L.F("La requête est trop longue ({0} caractères au plus).", MaxLength), MaxLength);
        }
        var start = input.IndexOf(Prefix, StringComparison.Ordinal);
        if (start < 0 || input[..start].Trim().Length > 0)
        {
            throw new FilterSyntaxException(L.T("Une requête de filtres commence par « ? »."), 0);
        }
        var bar = FindTextSeparator(input, start + 1);
        var filterEnd = bar < 0 ? input.Length : bar;
        var text = bar < 0 ? string.Empty : input[(bar + 1)..].Trim();
        var parser = new Parser(input, start + 1, filterEnd);
        var (root, sort) = parser.ParseAll();
        return new FilterQuery(root, sort, text);
    }

    /// <summary>Analyse sans lever d'exception.</summary>
    public static bool TryParse(string input, out FilterQuery? query, out FilterSyntaxException? error)
    {
        try
        {
            query = Parse(input);
            error = null;
            return true;
        }
        catch (FilterSyntaxException ex)
        {
            query = null;
            error = ex;
            return false;
        }
    }

    /// <summary>Position du « | » seul (hors guillemets, hors « || ») qui sépare les filtres du texte libre, ou -1.</summary>
    internal static int FindTextSeparator(string input, int from)
    {
        var quoted = false;
        for (var i = from; i < input.Length; i++)
        {
            var c = input[i];
            if (c == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (quoted || c != '|') continue;
            if (i + 1 < input.Length && input[i + 1] == '|')
            {
                i++;
                continue;
            }
            return i;
        }
        return -1;
    }

    /// <summary>Forme neutre, indépendante de la langue, pour l'enregistrement (« ? person:Marie AND rating&gt;=4 »).</summary>
    public string ToNeutral() => Format(neutral: true);

    /// <summary>Forme affichée dans la langue de l'interface (« ? personne:Marie et note&gt;=4 »).</summary>
    public string ToDisplay() => Format(neutral: false);

    /// <summary>Réécrit une requête enregistrée dans la langue de l'interface ; la laisse telle quelle si elle est refusée.</summary>
    public static string Localize(string stored) =>
        IsFilter(stored) && TryParse(stored, out var q, out _) ? q!.ToDisplay() : stored;

    /// <summary>Forme neutre d'une saisie ; la laisse telle quelle si ce n'est pas une requête valide.</summary>
    public static string Neutralize(string input) =>
        IsFilter(input) && TryParse(input, out var q, out _) ? q!.ToNeutral() : input;

    private string Format(bool neutral)
    {
        var sb = new StringBuilder("? ");
        if (Root is not null) Write(sb, Root, neutral, parent: null);
        foreach (var s in Sort)
        {
            if (sb.Length > 2) sb.Append(' ');
            sb.Append(neutral ? "sort" : FilterVocabulary.LogicWord("sort")).Append(':')
                .Append(neutral ? s.FieldId : FilterVocabulary.FieldWord(s.FieldId)).Append(s.Descending ? '-' : '+');
        }
        if (Text.Length > 0) sb.Append(" | ").Append(Text);
        return sb.ToString().TrimEnd();
    }

    private static void Write(StringBuilder sb, FilterNode node, bool neutral, FilterNode? parent)
    {
        string Logic(string id) => neutral ? id.ToUpperInvariant() : FilterVocabulary.LogicWord(id);
        switch (node)
        {
            case FilterAnd and:
                {
                    var paren = parent is FilterNot;
                    if (paren) sb.Append('(');
                    for (var i = 0; i < and.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(' ').Append(Logic("and")).Append(' ');
                        Write(sb, and.Items[i], neutral, and);
                    }
                    if (paren) sb.Append(')');
                    break;
                }
            case FilterOr or:
                {
                    var paren = parent is FilterAnd or FilterNot;
                    if (paren) sb.Append('(');
                    for (var i = 0; i < or.Items.Count; i++)
                    {
                        if (i > 0) sb.Append(' ').Append(Logic("or")).Append(' ');
                        Write(sb, or.Items[i], neutral, or);
                    }
                    if (paren) sb.Append(')');
                    break;
                }
            case FilterNot not:
                sb.Append(Logic("not")).Append(' ');
                Write(sb, not.Item, neutral, not);
                break;
            case FilterCondition c:
                sb.Append(neutral ? c.Field.Id : FilterVocabulary.FieldWord(c.Field.Id)).Append(OpText(c.Op))
                    .Append(Quote(neutral ? c.Value.Neutral : c.Value.Display()));
                break;
        }
    }

    public static string OpText(FilterOp op) => op switch
    {
        FilterOp.Matches => ":",
        FilterOp.Equal => "=",
        FilterOp.NotEqual => "!=",
        FilterOp.Less => "<",
        FilterOp.Greater => ">",
        FilterOp.LessOrEqual => "<=",
        FilterOp.GreaterOrEqual => ">=",
        FilterOp.Contains => "~",
        _ => ":",
    };

    /// <summary>Met une valeur entre guillemets si elle contient un espace ou un caractère de la grammaire.</summary>
    public static string Quote(string value) =>
        value.Length == 0 || value.Any(c => char.IsWhiteSpace(c) || c is '(' or ')' or '"' or '|' or '&' or '!' or '<' or '>' or '=' or '~')
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;

    /// <summary>Analyseur à descente récursive : n'accepte que ce que prévoit la grammaire.</summary>
    private sealed class Parser(string input, int start, int end)
    {
        private int _pos = start;
        private int _conditions;
        private readonly List<FilterSort> _sort = [];

        public (FilterNode? Root, IReadOnlyList<FilterSort> Sort) ParseAll()
        {
            SkipSpaces();
            FilterNode? root = null;
            if (_pos < end) root = ParseOr(depth: 0, topLevel: true);
            SkipSpaces();
            if (_pos < end)
            {
                throw new FilterSyntaxException(
                    input[_pos] == ')' ? L.T("Parenthèse fermante sans parenthèse ouvrante.") : L.F("Texte inattendu : « {0} ».", Excerpt(_pos)), _pos);
            }
            if (root is null && _sort.Count == 0)
            {
                throw new FilterSyntaxException(L.T("La requête est vide : écrivez au moins une condition, par exemple « ? iso>=3200 »."), _pos);
            }
            return (root, _sort);
        }

        private FilterNode? ParseOr(int depth, bool topLevel)
        {
            var items = new List<FilterNode>();
            var first = ParseAnd(depth, topLevel);
            if (first is not null) items.Add(first);
            while (TryLogic("or"))
            {
                var next = ParseAnd(depth, topLevel: false) ?? throw new FilterSyntaxException(L.T("Une condition est attendue après « ou »."), _pos);
                if (items.Count == 0) throw new FilterSyntaxException(L.T("Le tri ne peut pas être combiné avec « ou »."), _pos);
                items.Add(next);
            }
            return items.Count switch
            {
                0 => null,
                1 => items[0],
                _ => new FilterOr(items),
            };
        }

        private FilterNode? ParseAnd(int depth, bool topLevel)
        {
            var items = new List<FilterNode>();
            while (true)
            {
                SkipSpaces();
                if (_pos >= end || input[_pos] == ')' || PeekLogic("or")) break;
                if (items.Count > 0 || _sort.Count > 0) TryLogic("and");
                SkipSpaces();
                if (_pos >= end || input[_pos] == ')' || PeekLogic("or"))
                {
                    throw new FilterSyntaxException(L.T("Une condition est attendue après « et »."), _pos);
                }
                if (PeekLogic("sort"))
                {
                    if (!topLevel || depth > 0) throw new FilterSyntaxException(L.T("Le tri se place hors des parenthèses et sans « ou » ni « pas »."), _pos);
                    ParseSort();
                    continue;
                }
                items.Add(ParseUnary(depth));
            }
            return items.Count switch
            {
                0 => null,
                1 => items[0],
                _ => new FilterAnd(items),
            };
        }

        private FilterNode ParseUnary(int depth)
        {
            SkipSpaces();
            if (TryLogic("not"))
            {
                SkipSpaces();
                if (_pos >= end) throw new FilterSyntaxException(L.T("Une condition est attendue après « pas »."), _pos);
                if (PeekLogic("sort")) throw new FilterSyntaxException(L.T("Le tri se place hors des parenthèses et sans « ou » ni « pas »."), _pos);
                return new FilterNot(ParseUnary(depth));
            }
            if (input[_pos] == '(')
            {
                var open = _pos;
                if (depth + 1 > MaxDepth) throw new FilterSyntaxException(L.F("Trop de parenthèses imbriquées ({0} niveaux au plus).", MaxDepth), _pos);
                _pos++;
                var inner = ParseOr(depth + 1, topLevel: false) ?? throw new FilterSyntaxException(L.T("Parenthèses vides."), open);
                SkipSpaces();
                if (_pos >= end || input[_pos] != ')') throw new FilterSyntaxException(L.T("Parenthèse ouvrante sans parenthèse fermante."), open);
                _pos++;
                return inner;
            }
            return ParseCondition();
        }

        private FilterCondition ParseCondition()
        {
            var at = _pos;
            var word = ReadWord();
            if (word.Length == 0) throw new FilterSyntaxException(L.F("Texte inattendu : « {0} ».", Excerpt(at)), at);
            var id = FilterVocabulary.FindField(word);
            if (id is null || FilterField.Get(id) is not { } field)
            {
                throw new FilterSyntaxException(L.F("Champ inconnu : « {0} ». Le bouton « ? » à côté de la recherche liste les champs ; pour chercher du texte libre, écrivez-le après « | ».", word), at);
            }
            var opAt = _pos;
            var op = ReadOperator() ?? throw new FilterSyntaxException(
                L.F("Opérateur attendu après « {0} » : {1}", word, ": = != < > <= >= ~"), opAt);
            if (!field.Accepts(op))
            {
                throw new FilterSyntaxException(L.F("L'opérateur « {0} » ne s'applique pas au champ « {1} ».", OpText(op), word), opAt);
            }
            var valueAt = _pos;
            var raw = ReadValue();
            if (raw.Length == 0) throw new FilterSyntaxException(L.F("Valeur attendue après « {0}{1} ».", word, OpText(op)), valueAt);
            if (raw.Length > MaxValueLength) throw new FilterSyntaxException(L.F("Valeur trop longue ({0} caractères au plus).", MaxValueLength), valueAt);
            var value = field.ParseValue(raw, op) ?? throw new FilterSyntaxException(
                L.F("Valeur non valable pour « {0} » : « {1} ». {2}", word, raw, field.Hint()), valueAt);
            if (++_conditions > MaxConditions)
            {
                throw new FilterSyntaxException(L.F("Trop de conditions ({0} au plus).", MaxConditions), at);
            }
            return new FilterCondition(field, op, value);
        }

        private void ParseSort()
        {
            var at = _pos;
            ReadWord();
            var op = ReadOperator();
            if (op is not (FilterOp.Matches or FilterOp.Equal)) throw new FilterSyntaxException(L.T("Écrivez le tri ainsi : « tri:date- » (- décroissant, + croissant)."), at);
            var valueAt = _pos;
            var raw = ReadValue();
            var descending = false;
            if (raw.EndsWith('-'))
            {
                descending = true;
                raw = raw[..^1];
            }
            else if (raw.EndsWith('+'))
            {
                raw = raw[..^1];
            }
            if (FilterVocabulary.FindField(raw) is not { } id || !FilterField.SortKeys.Contains(id))
            {
                throw new FilterSyntaxException(L.F("Tri impossible sur « {0} ». Tris possibles : {1}.", raw,
                    string.Join(", ", FilterField.SortKeys.Select(FilterVocabulary.FieldWord))), valueAt);
            }
            if (_sort.Count >= 3) throw new FilterSyntaxException(L.T("Trois tris au plus."), at);
            _sort.Add(new FilterSort(id, descending));
        }

        private bool PeekLogic(string id)
        {
            SkipSpaces();
            if (_pos >= end) return false;
            var symbol = id switch { "and" => "&&", "or" => "||", _ => null };
            if (symbol is not null && string.CompareOrdinal(input, _pos, symbol, 0, 2) == 0) return true;
            if (id == "not" && input[_pos] == '!' && (_pos + 1 >= end || input[_pos + 1] != '=')) return true;
            var save = _pos;
            var word = ReadWord();
            var after = _pos;
            _pos = save;
            if (word.Length == 0) return false;
            if (FilterVocabulary.FindLogic(word) != id) return false;
            // « tri » suivi de « : » est le tri ; un mot logique suivi d'un opérateur serait un champ.
            SkipSpacesFrom(after, out var next);
            var followedByOperator = next < end && input[next] is ':' or '=' or '<' or '>' or '~' || (next + 1 < end && input[next] == '!' && input[next + 1] == '=');
            return id == "sort" ? followedByOperator : !followedByOperator;
        }

        private bool TryLogic(string id)
        {
            if (!PeekLogic(id)) return false;
            SkipSpaces();
            if (id is "and" or "or" && _pos + 1 < end && input[_pos] == input[_pos + 1] && input[_pos] is '&' or '|')
            {
                _pos += 2;
            }
            else if (id == "not" && input[_pos] == '!')
            {
                _pos++;
            }
            else
            {
                ReadWord();
            }
            return true;
        }

        private void SkipSpaces()
        {
            while (_pos < end && char.IsWhiteSpace(input[_pos])) _pos++;
        }

        private void SkipSpacesFrom(int from, out int next)
        {
            next = from;
            while (next < end && char.IsWhiteSpace(input[next])) next++;
        }

        private static bool IsWordChar(char c) =>
            !char.IsWhiteSpace(c) && c is not ('(' or ')' or '"' or ':' or '=' or '<' or '>' or '~' or '!' or '&' or '|');

        private string ReadWord()
        {
            SkipSpaces();
            var from = _pos;
            while (_pos < end && IsWordChar(input[_pos])) _pos++;
            return input[from.._pos];
        }

        private FilterOp? ReadOperator()
        {
            SkipSpaces();
            if (_pos >= end) return null;
            string Two() => _pos + 1 < end ? input.Substring(_pos, 2) : string.Empty;
            (FilterOp Op, int Length)? found = Two() switch
            {
                "!=" => (FilterOp.NotEqual, 2),
                "<=" => (FilterOp.LessOrEqual, 2),
                ">=" => (FilterOp.GreaterOrEqual, 2),
                _ => input[_pos] switch
                {
                    ':' => (FilterOp.Matches, 1),
                    '=' => (FilterOp.Equal, 1),
                    '<' => (FilterOp.Less, 1),
                    '>' => (FilterOp.Greater, 1),
                    '~' => (FilterOp.Contains, 1),
                    _ => null,
                },
            };
            if (found is null) return null;
            _pos += found.Value.Length;
            return found.Value.Op;
        }

        /// <summary>Valeur : entre guillemets (« "" » pour un guillemet), ou jusqu'au prochain espace ou parenthèse.</summary>
        private string ReadValue()
        {
            SkipSpaces();
            if (_pos < end && input[_pos] == '"')
            {
                var open = _pos++;
                var sb = new StringBuilder();
                while (true)
                {
                    if (_pos >= end) throw new FilterSyntaxException(L.T("Guillemet ouvrant sans guillemet fermant."), open);
                    var c = input[_pos++];
                    if (c == '"')
                    {
                        if (_pos < end && input[_pos] == '"')
                        {
                            sb.Append('"');
                            _pos++;
                            continue;
                        }
                        break;
                    }
                    sb.Append(c);
                }
                return sb.ToString().Trim();
            }
            var from = _pos;
            while (_pos < end && !char.IsWhiteSpace(input[_pos]) && input[_pos] is not ('(' or ')' or '"' or '&' or '|')) _pos++;
            return input[from.._pos];
        }

        private string Excerpt(int at)
        {
            var length = Math.Min(20, end - at);
            return length <= 0 ? string.Empty : input.Substring(at, length).Trim();
        }
    }
}

/// <summary>Valeur vérifiée d'une condition : forme neutre enregistrée, et valeur typée pour la requête SQL.</summary>
public sealed record FilterValue(string Neutral, object Typed, string? EnumId = null)
{
    /// <summary>Valeur affichée dans la langue de l'interface (seules les valeurs choisies dans une liste se traduisent).</summary>
    public string Display() => EnumId is null ? Neutral : FilterVocabulary.ValueWord(EnumId);

    public static string Invariant(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
}
