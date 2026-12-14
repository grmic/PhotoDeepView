using PhotoDeepView.Core.Localization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Un serveur d'IA supplémentaire dans Paramètres › Modèle d'IA, avec son bouton « Tester ».</summary>
public partial class VisionServerItem : ViewModelBase
{
    private static readonly HttpClient Http = PhotoDeepView.Core.Platform.HttpClients.Create(TimeSpan.FromSeconds(10));

    public VisionServerItem(VisionServer server)
    {
        Provider = server.Provider;
        Endpoint = server.Endpoint.ToString();
        Model = server.Model;
        ApiKey = server.ApiKey ?? string.Empty;
        Enabled = server.Enabled;
        if (!string.IsNullOrWhiteSpace(Model)) AvailableModels.Add(Model);
    }

    public IReadOnlyList<VisionProvider> Providers { get; } = Enum.GetValues<VisionProvider>();

    [ObservableProperty] public partial VisionProvider Provider { get; set; }
    [ObservableProperty] public partial string Endpoint { get; set; }
    [ObservableProperty] public partial string? Model { get; set; }
    [ObservableProperty] public partial string ApiKey { get; set; }
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial string Status { get; set; } = string.Empty;

    public ObservableCollection<string> AvailableModels { get; } = [];

    /// <summary>Le serveur tel qu'il sera enregistré, ou null si l'adresse n'est pas valide.</summary>
    public VisionServer? ToServer() =>
        Uri.TryCreate(Endpoint.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https")
            ? new VisionServer
            {
                Provider = Provider, Endpoint = uri, Model = Model?.Trim() ?? string.Empty,
                ApiKey = string.IsNullOrWhiteSpace(ApiKey) ? null : ApiKey.Trim(), Enabled = Enabled,
            }
            : null;

    /// <summary>Se connecte au serveur, liste ses modèles et vérifie que le modèle choisi y est installé.</summary>
    [RelayCommand]
    private async Task TestAsync()
    {
        if (ToServer() is not { } server)
        {
            Status = L.T("Adresse du serveur non valide (ex. http://192.168.1.20:1234).");
            return;
        }
        Status = L.T("Connexion…");
        try
        {
            var models = await VisionServerProbe.ListModelsAsync(Http, server.Apply(new VisionSettings()));
            var current = Model;
            AvailableModels.Clear();
            foreach (var m in models) AvailableModels.Add(m);
            Model = current is not null && models.Contains(current) ? current : models.FirstOrDefault();
            Status = models.Count == 0 ? L.T("Connecté, mais aucun modèle n'est installé sur ce serveur.")
                : current is not null && !models.Contains(current)
                    ? L.F("Connecté, mais « {0} » n'y est pas installé : choisissez un modèle de la liste.", current)
                    : L.F("Connecté. {0} modèle(s). Utilisez un modèle vision équivalent à celui du serveur principal.", models.Count);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            Status = L.F("Échec de la connexion : {0}", ex.Message);
            if (Model is not null && !AvailableModels.Contains(Model)) AvailableModels.Add(Model);
        }
    }
}
