using System.Globalization;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Settings;

namespace PhotoDeepView.App;

/// <summary>Langue de l'interface, choisie une fois au démarrage (Paramètres › Interface, ou langue du système).</summary>
internal static class UiLanguage
{
    public static void Apply()
    {
        var store = new SettingsStore(Path.Combine(SettingsStore.DefaultDataFolder, "settings.json"));
        var firstRun = !File.Exists(store.FilePath);
        var settings = store.Load();
        var language = L.Resolve(settings.UiLanguage);
        L.SetLanguage(language);
        var culture = CultureInfo.GetCultureInfo(language);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Resources.Strings.Culture = culture;
        // Premier lancement sur un système en anglais : descriptions en anglais aussi (modifiable dans Paramètres).
        if (firstRun && language == "en")
        {
            try
            {
                store.Save(settings with { Vision = settings.Vision with { Language = "en" } });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // réglages par défaut : rien de grave
            }
        }
    }
}
