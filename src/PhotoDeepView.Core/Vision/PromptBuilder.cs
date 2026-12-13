using System.Globalization;

namespace PhotoDeepView.Core.Vision;

/// <summary>Construit la consigne envoyée au modèle, dans la langue choisie.</summary>
public static class PromptBuilder
{
    /// <summary>
    /// Consigne de description réellement envoyée : celle de l'utilisateur (Paramètres › Prompts) si elle existe,
    /// sinon la consigne par défaut. Une consigne personnalisée est complétée, si elle ne le demande pas déjà,
    /// par le cadrage et la ligne de mots-clés dont la recherche a besoin.
    /// </summary>
    public static string Build(string languageCode, string? customPrompt = null)
    {
        if (string.IsNullOrWhiteSpace(customPrompt))
        {
            return Default(languageCode);
        }
        var prompt = customPrompt.Trim();
        var french = IsFrench(languageCode);
        if (!Mentions(prompt, "cadrage", "framing"))
        {
            prompt += french
                ? "\n\nPrécise le cadrage (gros plan, plan rapproché, plan moyen, plan large ou plan d'ensemble)."
                : "\n\nState the framing (close-up, medium close-up, medium shot, wide shot or establishing shot).";
        }
        if (!Mentions(prompt, "mots-clés", "mots clés", "mots-cles", "keywords"))
        {
            prompt += french
                ? "\nTermine par une ligne « Mots-clés : » suivie de 5 à 10 mots-clés séparés par des virgules."
                : $"\nEnd with a line \"Keywords:\" (translated into {LanguageName(languageCode)}) followed by 5 to 10 comma-separated keywords.";
        }
        return prompt;
    }

    private static bool IsFrench(string languageCode) => languageCode.StartsWith("fr", StringComparison.OrdinalIgnoreCase);

    private static bool Mentions(string text, params string[] words) =>
        words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static string LanguageName(string languageCode)
    {
        try
        {
            return CultureInfo.GetCultureInfo(languageCode).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            return languageCode;
        }
    }

    /// <summary>Consigne de description par défaut, dans la langue choisie.</summary>
    public static string Default(string languageCode)
    {
        if (IsFrench(languageCode))
        {
            return "Décris cette photographie en français, en 3 à 5 phrases : sujet principal, personnes, "
                 + "lieu, moment de la journée, ambiance et détails remarquables. "
                 + "Précise le cadrage (gros plan, plan rapproché, plan moyen, plan large ou plan d'ensemble) et le point de vue. "
                 + "Termine par une ligne « Mots-clés : » suivie de 5 à 10 mots-clés séparés par des virgules. "
                 + "N'invente rien que tu ne vois pas.";
        }

        var languageName = LanguageName(languageCode);

        return $"Describe this photograph in {languageName}, in 3 to 5 sentences: main subject, people, "
             + "place, time of day, mood and notable details. "
             + "State the framing (close-up, medium close-up, medium shot, wide shot or establishing shot) and the point of view. "
             + $"End with a line \"Keywords:\" (translated into {languageName}) followed by 5 to 10 comma-separated keywords. "
             + "Do not invent anything you cannot see.";
    }
}
