using Avalonia;
using System;

namespace PhotoDeepView.App;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        // Avant toute lecture d'image : règles de sécurité d'ImageMagick (formats de photo seulement, tailles plafonnées).
        PhotoDeepView.Core.Imaging.MagickSecurity.Apply();
        // Avant tout : aucune télémétrie d'ONNX Runtime (reconnaissance des visages), même au premier chargement.
        PhotoDeepView.Core.Faces.OnnxTelemetry.Disable();
        // Journal des erreurs (Aide › Journal des erreurs) : détail de chaque erreur, y compris celles qui fermeraient l'application.
        Errors.Install();
        if (args.Length > 0 && args[0] == "--self-test") return SelfTest.Run(args.Length > 1 ? args[1] : null);
        UiLanguage.Apply();
        var code = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        // 2.12 : rend la mémoire du modèle intégré avant de quitter (sinon macOS peut signaler un plantage).
        PhotoDeepView.Core.Embedded.EmbeddedEngine.Shared.Dispose();
        return code;
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}
