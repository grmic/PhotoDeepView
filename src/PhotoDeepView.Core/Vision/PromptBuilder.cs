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
        if (!Mentions(prompt, "sujet principal", "main subject"))
        {
            prompt += french ? "\n" + SubjectInstructionFr : "\n" + SubjectInstructionEn(LanguageName(languageCode));
        }
        if (!Mentions(prompt, "mots-clés", "mots clés", "mots-cles", "keywords"))
        {
            prompt += french
                ? "\nTermine par une ligne « Mots-clés : » suivie de 5 à 10 mots-clés séparés par des virgules."
                : $"\nEnd with a line \"Keywords:\" (translated into {LanguageName(languageCode)}) followed by 5 to 10 comma-separated keywords.";
        }
        if (!prompt.Contains("NATURE:", StringComparison.Ordinal))
        {
            prompt += "\n" + NatureInstruction(french);
        }
        return prompt;
    }

    /// <summary>
    /// Ligne « NATURE: » demandée à la fin de chaque description (2.10) : photo, illustration, dessin, capture d'écran,
    /// document ou image générée par IA. Elle est retirée de la description enregistrée (<see cref="Nature.NatureAnswer"/>).
    /// </summary>
    public static string NatureInstruction(bool french) => french
        ? "Tout à la fin, ajoute une dernière ligne exactement sous la forme « NATURE: x », où x est un seul de ces mots anglais : "
          + "photo (vraie photographie), illustration (graphisme, dessin numérique, logo), drawing (dessin ou peinture faits à la main), "
          + "screenshot (capture d'écran), document (document scanné ou page de texte), ai (image générée par une IA)."
        : "At the very end, add a last line exactly in the form \"NATURE: x\", where x is one of these English words: "
          + "photo (real photograph), illustration (graphic design, digital drawing, logo), drawing (hand-made drawing or painting), "
          + "screenshot (screen capture), document (scanned document or text page), ai (AI-generated image).";

    private const string SubjectInstructionFr =
        "Ajoute une ligne « Sujet principal : » qui nomme en quelques mots ce sur quoi porte la photo, sans le décor ni l'arrière-plan "
        + "(par exemple « Sujet principal : randonneur en montagne », et non « ciel »).";

    private static string SubjectInstructionEn(string languageName) =>
        $"Add a line \"Main subject:\" (translated into {languageName}) naming in a few words what the photo is about, "
        + "without the setting or background (for example \"Main subject: hiker in the mountains\", not \"sky\").";

    private static bool IsFrench(string languageCode) => languageCode.StartsWith("fr", StringComparison.OrdinalIgnoreCase);

    private static bool Mentions(string text, params string[] words) =>
        words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    internal static string LanguageName(string languageCode)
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
                 + SubjectInstructionFr + " "
                 + "Termine par une ligne « Mots-clés : » suivie de 5 à 10 mots-clés séparés par des virgules. "
                 + "N'invente rien que tu ne vois pas.\n"
                 + NatureInstruction(french: true);
        }

        var languageName = LanguageName(languageCode);

        return $"Describe this photograph in {languageName}, in 3 to 5 sentences: main subject, people, "
             + "place, time of day, mood and notable details. "
             + "State the framing (close-up, medium close-up, medium shot, wide shot or establishing shot) and the point of view. "
             + SubjectInstructionEn(languageName) + " "
             + $"End with a line \"Keywords:\" (translated into {languageName}) followed by 5 to 10 comma-separated keywords. "
             + "Do not invent anything you cannot see.\n"
             + NatureInstruction(french: false);
    }
}
