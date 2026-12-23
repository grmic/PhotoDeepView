using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace PhotoDeepView.Core.Embedded;

/// <summary>
/// Transforme un schéma JSON en grammaire GBNF : le modèle intégré ne peut alors écrire que du JSON conforme, comme avec
/// LM Studio ou Ollama. Couvre ce que PhotoDeepView demande : objets, listes (avec un maximum), textes, nombres entiers, booléens.
/// </summary>
public static class JsonSchemaGrammar
{
    // Blancs limités : un petit modèle peut sinon écrire des espaces sans fin tout en respectant la grammaire. Le retrait en début
    // de ligne doit rester permis : sans lui, Qwen3-VL 2B referme aussitôt ses listes, vides.
    private const string Common = """
        ws ::= "" | " " | "\n" [ \t]{0,12}
        string ::= "\"" char* "\""
        char ::= [^"\\\x00-\x1F\x7F] | "\\" (["\\/bfnrt] | "u" [0-9a-fA-F] [0-9a-fA-F] [0-9a-fA-F] [0-9a-fA-F])
        integer ::= "-"? ("0" | [1-9] [0-9]?  [0-9]? [0-9]? [0-9]? [0-9]? [0-9]? [0-9]? [0-9]?)
        number ::= integer ("." [0-9] [0-9]? [0-9]? [0-9]?)?
        boolean ::= "true" | "false"
        """;

    /// <summary>La grammaire, ou null si le schéma utilise autre chose : la consigne demande déjà du JSON, la réponse est libre.</summary>
    public static string? TryConvert(JsonObject schema)
    {
        var rules = new List<string>();
        var root = Rule(schema, rules);
        return root is null ? null : $"root ::= ws {root} ws\n{string.Join('\n', rules)}\n{Common.ReplaceLineEndings("\n")}\n";
    }

    private static string? Rule(JsonObject? schema, List<string> rules)
    {
        switch (schema?["type"]?.GetValue<string>())
        {
            case "string" or "integer" or "number" or "boolean":
                return schema["type"]!.GetValue<string>();
            case "array":
            {
                if (Rule(schema["items"] as JsonObject, rules) is not { } item) return null;
                var more = schema["maxItems"] is { } max
                    ? string.Create(CultureInfo.InvariantCulture, $"{{0,{Math.Max(0, max.GetValue<int>() - 1)}}}")
                    : "*";
                return Add(rules, $"\"[\" ws ({item} (ws \",\" ws {item}){more})? ws \"]\"");
            }
            case "object" when schema["properties"] is JsonObject properties && properties.Count > 0:
            {
                // Toutes les propriétés, dans l'ordre du schéma.
                var body = new StringBuilder("\"{\" ws ");
                var first = true;
                foreach (var (name, value) in properties)
                {
                    if (Rule(value as JsonObject, rules) is not { } rule) return null;
                    if (!first) body.Append(" ws \",\" ws ");
                    first = false;
                    body.Append(CultureInfo.InvariantCulture, $"\"\\\"{name}\\\"\" ws \":\" ws {rule}");
                }
                return Add(rules, body.Append(" ws \"}\"").ToString());
            }
            default:
                return null;
        }
    }

    private static string Add(List<string> rules, string body)
    {
        var name = string.Create(CultureInfo.InvariantCulture, $"r{rules.Count}");
        rules.Add($"{name} ::= {body}");
        return name;
    }
}
