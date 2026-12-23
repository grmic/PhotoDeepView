using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.App.Views;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Settings;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.Tests;

/// <summary>
/// 2.13 : clic droit › Analyse par l'IA, dans la vraie fenêtre, avec un faux serveur d'IA local. L'utilisateur ne trouvait
/// pas comment décrire une photo, ni mettre à jour un contenu détaillé avec un autre modèle.
/// </summary>
public sealed class AnalysisMenuTests : IDisposable
{
    private readonly HttpListener _server = new();
    private readonly Uri _endpoint;
    private readonly List<string> _requests = [];

    public AnalysisMenuTests()
    {
        using (var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            _endpoint = new Uri($"http://127.0.0.1:{((IPEndPoint)probe.LocalEndpoint).Port}");
        }
        _server.Prefixes.Add(_endpoint.ToString());
        _server.Start();
        _ = Task.Run(ServeAsync);
    }

    public void Dispose() => _server.Close();

    /// <summary>Faux Ollama : deux modèles, une description ou un inventaire selon la demande.</summary>
    private async Task ServeAsync()
    {
        while (_server.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _server.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
            _ = Task.Run(() => AnswerAsync(context));
        }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        try
        {
            using var reader = new StreamReader(context.Request.InputStream);
            var body = await reader.ReadToEndAsync();
            string answer;
            if (context.Request.Url!.AbsolutePath == "/api/tags")
            {
                await Task.Delay(400); // liste lente : la fenêtre peut être validée avant de la recevoir
                answer = """{"models":[{"name":"petit"},{"name":"grand"}]}""";
            }
            else
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(body)!;
                var model = (string)json["model"]!;
                var elements = json["format"] is not null;
                lock (_requests) _requests.Add(model + (elements ? ":contenu" : ":description"));
                var content = elements ? """{"corps":["visage"]}""" : $"Décrite par {model}.";
                answer = new System.Text.Json.Nodes.JsonObject
                {
                    ["message"] = new System.Text.Json.Nodes.JsonObject { ["role"] = "assistant", ["content"] = content }, ["done"] = true,
                }.ToJsonString();
            }
            context.Response.ContentType = "application/json";
            await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(answer));
            context.Response.Close();
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or IOException)
        {
            // La fenêtre fermée a coupé sa demande : comme un vrai serveur, on continue à répondre aux autres.
        }
    }

    private string NewDatabase(int count)
    {
        var path = Ui.NewDatabase(count, realFiles: true);
        var store = new SettingsStore(Path.Combine(Ui.DataFolder, "settings.json"));
        store.Save(store.Load() with { Vision = new VisionSettings { Endpoint = _endpoint, Model = "petit" } });
        return path;
    }

    private static List<MenuItem> AiItems(ListBox list) =>
        list.ContextMenu!.Items.OfType<MenuItem>().Single(m => m.Name == "AiMenu").Items.OfType<MenuItem>().ToList();

    private static AnalysisWindow Choose(MainWindow window, ListBox list, int item)
    {
        AiItems(list)[item].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(Ui.PumpUntil(() => window.OwnedWindows.OfType<AnalysisWindow>().Any()), "fenêtre d'analyse");
        return window.OwnedWindows.OfType<AnalysisWindow>().Single();
    }

    private static void Start(AnalysisWindow window, MainViewModel vm)
    {
        Assert.True(window.Start.IsEnabled, window.TodoText);
        window.Start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Ui.Pump(100);
        Assert.True(Ui.PumpUntil(() => !vm.IsRunning, 30_000), vm.TaskDetail);
    }

    [Fact]
    public void The_menu_describes_a_selection_and_updates_the_detailed_content_with_another_model()
    {
        var path = NewDatabase(3);
        Ui.Run(() =>
        {
            var (window, vm, list, _) = Ui.Open();
            try
            {
                Assert.Equal(6, AiItems(list).Count);
                list.SelectAll();

                // Description + contenu détaillé, avec le modèle des Paramètres.
                var both = Choose(window, list, 2);
                Assert.Equal("petit", ((Core.Background.AnalysisModelChoice)both.Models.SelectedItem!).Servers.Single().Model);
                Start(both, vm);
                using var db = new PhotoDatabase(path);
                var ids = vm.Results.Select(r => r.PhotoId).ToList();
                Assert.All(ids, id => Assert.Equal(("Décrite par petit.", "petit"), (db.GetById(id)!.Description, db.GetElements(id).Model)));
                Assert.Equal(6, _requests.Count);

                // Une seule photo, déjà analysée : le même modèle peut la refaire, un autre la met à jour.
                list.SelectedItems!.Clear();
                list.SelectedIndex = 0;
                var one = vm.Results[0].PhotoId;
                var update = Choose(window, list, 1);
                Assert.True(update.Everything.IsChecked);
                Assert.True(Ui.PumpUntil(() => update.Models.ItemCount == 2), "modèles du serveur");
                update.Models.SelectedIndex = 1;
                Ui.Pump(50);
                Assert.True(update.OnlyMissing.IsChecked);
                Start(update, vm);
                Assert.Equal("grand:contenu", _requests[^1]);
                Assert.Equal(7, _requests.Count);
                Assert.Equal("grand", db.GetElements(one).Model);
                Assert.Equal("petit", db.GetById(one)!.DescriptionModel); // la description ne bouge pas

                vm.RestorePreviousVersions([one]);
                Assert.Equal("petit", db.GetElements(one).Model);
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToList()) owned.Close();
                window.Close();
                Ui.Pump(200);
            }
        });
    }

    [Fact]
    public void Hand_corrections_are_left_unless_the_box_is_ticked()
    {
        var path = NewDatabase(2);
        Ui.Run(() =>
        {
            var (window, vm, list, _) = Ui.Open();
            try
            {
                using var db = new PhotoDatabase(path);
                var edited = vm.Results[0].PhotoId;
                db.SetElementsByUser(edited, [new ElementGroup("Corps", ["mains"])]);
                list.SelectAll();
                var dialog = Choose(window, list, 1);
                Assert.True(dialog.IncludeEdited.IsVisible);
                Assert.Equal([vm.Results[1].PhotoId], dialog.Request!.Elements);
                Assert.Empty(dialog.Request.Descriptions);
                Start(dialog, vm);
                Assert.True(db.GetElements(edited).UserEdited);

                dialog = Choose(window, list, 1);
                dialog.IncludeEdited.IsChecked = true;
                Ui.Pump(50);
                Assert.Contains(edited, dialog.Request!.Elements);
                dialog.Close(null);
                Ui.Pump(50);
                Assert.Single(_requests); // annulé : rien n'est demandé au modèle
            }
            finally
            {
                foreach (var owned in window.OwnedWindows.ToList()) owned.Close();
                window.Close();
                Ui.Pump(200);
            }
        });
    }
}
