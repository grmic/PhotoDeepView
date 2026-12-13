using System.Globalization;

namespace PhotoDeepView.Core.Localization;

/// <summary>
/// Textes affichés à l'utilisateur hors des fichiers .resx (messages d'état, exports…). Le texte français sert de clé ;
/// sa traduction est dans <see cref="English"/>. Un test vérifie que chaque texte du code a sa traduction.
/// </summary>
public static class L
{
    /// <summary>Langues de l'interface proposées dans Paramètres.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } = [("fr", "Français"), ("en", "English")];

    private static string _language = "fr";
    private static readonly AsyncLocal<string?> Scoped = new();

    /// <summary>Langue de l'interface : « fr » ou « en ». Fixée au démarrage.</summary>
    public static string Language => Scoped.Value ?? _language;

    public static bool IsEnglish => Language == "en";

    /// <summary>Choisit la langue : code demandé, ou celle du système si vide (anglais pour toute langue autre que le français).</summary>
    public static string Resolve(string? requested, CultureInfo? system = null)
    {
        var code = string.IsNullOrWhiteSpace(requested) ? (system ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName : requested.Trim();
        return code.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";
    }

    public static void SetLanguage(string code) => _language = Resolve(code);

    /// <summary>Change la langue pour le seul fil d'exécution en cours, jusqu'à Dispose (tests, export dans une autre langue).</summary>
    public static IDisposable Use(string code)
    {
        var previous = Scoped.Value;
        Scoped.Value = Resolve(code);
        return new Restore(() => Scoped.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>Traduction d'un texte fixe.</summary>
    public static string T(string french) =>
        IsEnglish && English.Texts.TryGetValue(french, out var english) ? english : french;

    /// <summary>Traduction d'un texte à trous ({0}, {1}…), puis remplissage.</summary>
    public static string F(string frenchFormat, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(frenchFormat), args);
}
