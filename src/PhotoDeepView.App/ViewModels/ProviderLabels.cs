using Avalonia.Data.Converters;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Noms des types de serveur dans l'interface (2.12 : le modèle intégré a un vrai nom, pas celui du code).</summary>
public static class ProviderLabels
{
    /// <summary>Les vrais serveurs, sans le modèle intégré.</summary>
    public static IReadOnlyList<VisionProvider> Servers { get; } = [VisionProvider.Ollama, VisionProvider.OpenAiCompatible];

    public static string Of(VisionProvider provider) =>
        provider == VisionProvider.Embedded ? L.T("Intégré à PhotoDeepView") : provider.ToString();

    public static IValueConverter Converter { get; } = new FuncValueConverter<VisionProvider, string>(Of);
}
