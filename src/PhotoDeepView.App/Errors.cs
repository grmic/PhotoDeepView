using PhotoDeepView.Core.Diagnostics;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App;

/// <summary>Erreurs montrées à l'utilisateur : une cause courte à l'écran, le détail dans le journal (Aide › Journal des erreurs).</summary>
public static class Errors
{
    /// <summary>« Erreur : cause courte », après avoir écrit le détail dans le journal.</summary>
    public static string Show(Exception exception, string? context = null) =>
        L.F("Erreur : {0}", ErrorLog.Report(string.IsNullOrWhiteSpace(context) ? L.T("Interface") : context, exception));

    /// <summary>Dossier du journal des erreurs, dans le dossier des données.</summary>
    public static string LogFolder => Path.Combine(PhotoDeepView.Core.Settings.SettingsStore.DefaultDataFolder, "logs");

    /// <summary>
    /// Ouvre le journal : à l'installation, le journal et les erreurs non rattrapées (qui fermeraient l'application
    /// sans explication) y sont aussi écrites.
    /// </summary>
    public static void Install()
    {
        ErrorLog.Shared = new ErrorLog(LogFolder);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) ErrorLog.Shared?.Write("FATAL", L.T("Erreur non rattrapée"), null, ErrorText.Short(ex), ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Shared?.Write("ERREUR", L.T("Tâche en arrière-plan"), null, ErrorText.Short(e.Exception), e.Exception);
            e.SetObserved();
        };
    }
}
