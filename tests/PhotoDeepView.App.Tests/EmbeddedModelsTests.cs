using System.Net;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.App.Views;
using PhotoDeepView.Core.Embedded;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.Tests;

/// <summary>
/// 2.12 : modèles d'IA intégrés, dans les vraies fenêtres. Aucun test ne se connecte à Internet : le serveur de
/// téléchargement est simulé, et les modèles « installés » sont des fichiers vides de la bonne taille.
/// </summary>
public class EmbeddedModelsTests
{
    private const long GiB = 1L << 30;

    private static readonly MachineInfo Laptop = new(16 * GiB, 10 * GiB, 8, null, AppleSilicon: true);

    /// <summary>Serveur simulé : compte les demandes, envoie quelques octets puis se tait.</summary>
    private sealed class SlowServer : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SilentStream()) });
        }

        private sealed class SilentStream : MemoryStream
        {
            private bool _sent;

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_sent) await Task.Delay(Timeout.Infinite, cancellationToken);
                _sent = true;
                buffer.Span[..1000].Clear();
                return 1000;
            }
        }
    }

    private static (EmbeddedModelManager Models, SlowServer Server) NewManager()
    {
        var server = new SlowServer();
        return (new EmbeddedModelManager(Directory.CreateTempSubdirectory("pdv-models-").FullName,
            () => new ModelDownloader(new HttpClient(server) { Timeout = Timeout.InfiniteTimeSpan }, freeSpace: _ => 100 * GiB)), server);
    }

    private static void Install(EmbeddedModelManager models, EmbeddedModel model)
    {
        Directory.CreateDirectory(models.FolderOf(model));
        foreach (var file in model.Files)
        {
            using var stream = File.Create(models.PathOf(model, file));
            stream.SetLength(file.Size);
        }
    }

    private static void Click(Button button)
    {
        Assert.True(button.IsVisible && button.IsEnabled, $"bouton « {button.Content} »");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Ui.Pump(50);
    }

    [Fact]
    public void The_window_recommends_a_model_and_downloads_nothing_until_asked()
    {
        Ui.NewDatabase(0);
        var (models, server) = NewManager();
        Ui.Run(() =>
        {
            var used = new List<string>();
            var window = new EmbeddedModelsWindow(new MainViewModel(), m => used.Add(m.Id), () => (null, null), () => Laptop, models);
            window.Show();
            Assert.True(Ui.PumpUntil(() => window.AdviceText.Contains("Qwen3-VL 4B", StringComparison.Ordinal)), window.AdviceText);
            Assert.Equal(["qwen3-vl-2b", "qwen3-vl-4b", "qwen3-vl-8b", "bge-m3"], window.Cards.Select(c => c.Model.Id));
            var advised = window.Cards.Single(c => c.Model.Id == EmbeddedModelCatalog.MediumId);
            Assert.NotEmpty(advised.Badge);
            Assert.All(window.Cards, c => Assert.True(c.Download.IsVisible && !c.UseIt.IsVisible && !c.Delete.IsVisible));
            Assert.Equal(0, server.Requests);

            // Un clic : le téléchargement commence. « Arrêter » garde ce qui est reçu, et rien n'est encore utilisé.
            Click(advised.Download);
            Assert.True(Ui.PumpUntil(() => server.Requests == 1 && advised.Stop.IsVisible));
            Assert.False(advised.Download.IsVisible);
            var part = models.PathOf(advised.Model, advised.Model.Weights) + ".part";
            Assert.True(Ui.PumpUntil(() => File.Exists(part)));
            Click(advised.Stop);
            Assert.True(Ui.PumpUntil(() => advised.Download.IsVisible));
            Assert.True(advised.Delete.IsVisible); // un téléchargement abandonné peut être effacé
            Assert.Empty(used);
            window.Close();
        });
        Directory.Delete(models.Folder, recursive: true);
    }

    [Fact]
    public void An_installed_model_can_be_used_and_deleted_after_confirmation()
    {
        Ui.NewDatabase(0);
        var (models, server) = NewManager();
        var search = EmbeddedModelCatalog.Find(EmbeddedModelCatalog.SearchId)!;
        Install(models, search);
        var foreign = Path.Combine(models.FolderOf(search), "notes.txt");
        File.WriteAllText(foreign, "à moi");
        Ui.Run(() =>
        {
            string? inUse = null;
            var window = new EmbeddedModelsWindow(new MainViewModel(), m => inUse = m.Id, () => (null, inUse), () => Laptop, models);
            window.Show();
            Ui.Pump();
            var card = window.Cards.Single(c => c.Model.Id == search.Id);
            Assert.False(card.Download.IsVisible);
            Click(card.UseIt);
            Assert.Equal(search.Id, inUse);
            Assert.False(card.UseIt.IsVisible);

            Click(card.Delete); // demande confirmation
            Assert.True(models.IsInstalled(search));
            Click(card.Delete);
            Assert.True(Ui.PumpUntil(() => !models.IsInstalled(search) && card.Download.IsVisible));
            window.Close();
        });
        Assert.True(File.Exists(foreign)); // seuls les fichiers du modèle sont effacés
        Assert.Equal(0, server.Requests);
        Directory.Delete(models.Folder, recursive: true);
    }

    [Fact]
    public void Switching_to_the_built_in_model_keeps_the_search_server_and_switching_back_keeps_the_model()
    {
        Ui.NewDatabase(0);
        Ui.Run(() =>
        {
            var settings = new AppSettings
            {
                Vision = new VisionSettings { Provider = VisionProvider.OpenAiCompatible, Endpoint = new Uri("http://127.0.0.1:9"), Model = "qwen/qwen3-vl-8b" },
                Embedding = new() { Model = "bge-m3-gguf", SameServerAsVision = true },
            };
            var vm = new SettingsViewModel(settings, Ui.DataFolder, "test.db", []);
            vm.Provider = VisionProvider.Embedded;
            Ui.Pump(200);
            Assert.False(vm.IsServerProvider);
            // La recherche reste sur le serveur qui a le modèle.
            Assert.False(vm.EmbeddingSameServer);
            Assert.Equal(VisionProvider.OpenAiCompatible, vm.EmbeddingProvider);
            Assert.Equal("http://127.0.0.1:9", vm.EmbeddingEndpoint.TrimEnd('/'));
            Assert.Equal("bge-m3-gguf", vm.EmbeddingModel);

            vm.Provider = VisionProvider.OpenAiCompatible;
            Ui.Pump(200);
            Assert.Equal("qwen/qwen3-vl-8b", vm.Model);
        });
    }

    [Fact]
    public void A_new_installation_is_offered_a_model_once()
    {
        File.Delete(Path.Combine(Ui.DataFolder, "settings.json"));
        Ui.Run(() =>
        {
            for (var launch = 1; launch <= 2; launch++)
            {
                var (window, _, _, _) = Ui.Open();
                Ui.Pump(300);
                Assert.Equal(launch == 1 ? 1 : 0, window.OwnedWindows.OfType<EmbeddedModelsWindow>().Count());
                foreach (var owned in window.OwnedWindows.ToList()) owned.Close();
                window.Close();
                Ui.Pump(200);
            }
        });
    }
}
