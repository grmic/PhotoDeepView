using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>
/// Clients des serveurs d'IA utilisés par une tâche de fond : le principal et les serveurs supplémentaires activés
/// (Paramètres › Modèle d'IA). Chaque serveur traite une photo à la fois ; la tâche les fait travailler en parallèle.
/// </summary>
public sealed class VisionWorkerSet : IDisposable
{
    private readonly List<HttpClient> _http = [];

    public VisionWorkerSet(IReadOnlyList<VisionSettings> servers)
    {
        foreach (var settings in servers)
        {
            var http = PhotoDeepView.Core.Platform.HttpClients.Create(settings.Timeout);
            _http.Add(http);
            Servers.Add((settings, VisionClientFactory.CreateBackground(http, settings)));
        }
    }

    public List<(VisionSettings Settings, IVisionClient Client)> Servers { get; } = [];

    /// <summary>« 2 serveurs » pour le bandeau, vide s'il n'y en a qu'un.</summary>
    public string Summary => Servers.Count > 1 ? L.F(" — {0} serveurs en parallèle", Servers.Count) : string.Empty;

    public void Dispose()
    {
        foreach (var h in _http) h.Dispose();
    }
}
