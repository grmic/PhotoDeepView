using System.Globalization;

namespace PhotoDeepView.Core.Vision;

/// <summary>Construit la consigne envoyée au modèle, dans la langue choisie.</summary>
public static class PromptBuilder
{
    public static string Build(string languageCode)
    {
        if (languageCode.StartsWith("fr", StringComparison.OrdinalIgnoreCase))
        {
            return "Décris cette photographie en français, en 3 à 5 phrases : sujet principal, personnes, "
                 + "lieu, moment de la journée, ambiance et détails remarquables. "
                 + "Précise le cadrage (gros plan, plan rapproché, plan moyen, plan large ou plan d'ensemble) et le point de vue. "
                 + "Termine par une ligne « Mots-clés : » suivie de 5 à 10 mots-clés séparés par des virgules. "
                 + "N'invente rien que tu ne vois pas.";
        }

        string languageName;
        try
        {
            languageName = CultureInfo.GetCultureInfo(languageCode).EnglishName;
        }
        catch (CultureNotFoundException)
        {
            languageName = languageCode;
        }

        return $"Describe this photograph in {languageName}, in 3 to 5 sentences: main subject, people, "
             + "place, time of day, mood and notable details. "
             + "State the framing (close-up, medium close-up, medium shot, wide shot or establishing shot) and the point of view. "
             + $"End with a line \"Keywords:\" (translated into {languageName}) followed by 5 to 10 comma-separated keywords. "
             + "Do not invent anything you cannot see.";
    }
}
