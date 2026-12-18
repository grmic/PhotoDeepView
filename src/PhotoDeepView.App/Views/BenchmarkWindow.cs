using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Platform;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Performances des modèles… (2.2) : durée des réponses de chaque modèle sur chaque serveur, mesurée pendant
/// l'indexation et l'analyse détaillée, plus un test de vitesse sur quelques photos qui n'enregistre aucune description.
/// </summary>
public sealed class BenchmarkWindow : Window
{
    private readonly MainViewModel _main;
    private readonly IReadOnlyList<string> _selection;
    private readonly ComboBox _period = new() { Width = 200 };
    private readonly Grid _table = new() { ColumnSpacing = 14, RowSpacing = 4 };
    private readonly TextBlock _empty = new() { Text = L.T("Aucune mesure pour l'instant. Elles s'ajoutent pendant l'indexation, ou avec le test ci-dessous."), Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _servers = new() { Spacing = 4 };
    private readonly NumericUpDown _count = new() { Minimum = 1, Maximum = 50, Value = 5, Increment = 1, FormatString = "0", Width = 130 };
    private readonly CheckBox _useSelection = new();
    private readonly Button _start = new() { Content = L.T("Lancer le test"), Classes = { "accent" } };
    private readonly Button _stop = new() { Content = L.T("Arrêter"), IsVisible = false };
    private readonly Button _clear = new() { Content = L.T("Effacer les mesures") };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private CancellationTokenSource? _run;
    private bool _confirmClear;

    public BenchmarkWindow(MainViewModel main, IReadOnlyList<string> selection)
    {
        _main = main;
        _selection = selection;
        Title = L.T("Performances des modèles");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 980;
        Height = 700;
        MinWidth = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _period.ItemsSource = new[] { L.T("Toutes les mesures"), L.T("30 derniers jours"), L.T("7 derniers jours"), L.T("Dernières 24 heures") };
        _period.SelectedIndex = 0;
        _period.SelectionChanged += (_, _) => _ = ReloadAsync();

        foreach (var server in main.Settings.BackgroundVisionServers)
        {
            _servers.Children.Add(new CheckBox
            {
                Content = L.F("{0} · {1}", server.Endpoint.Authority, server.Model),
                IsChecked = true,
                Tag = server,
            });
        }
        _useSelection.Content = L.F("Utiliser les {0} photo(s) sélectionnées", selection.Count);
        _useSelection.IsVisible = selection.Count > 0;
        _useSelection.IsChecked = selection.Count > 0;
        _count.IsEnabled = selection.Count == 0;
        _useSelection.IsCheckedChanged += (_, _) => _count.IsEnabled = _useSelection.IsChecked != true;

        _start.Click += (_, _) => _ = RunTestAsync();
        _stop.Click += (_, _) => _run?.Cancel();
        _clear.Click += (_, _) => _ = ClearAsync();
        Closing += (_, _) => _run?.Cancel();

        var test = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = L.T("Test de vitesse"), FontSize = 16, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = L.T("Chaque serveur coché décrit les mêmes photos avec le prompt de description, l'un après l'autre. Seule la durée des réponses est enregistrée : les descriptions de la base ne changent pas. Pendant une indexation, les mesures sont faussées."),
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8,
                },
                _servers,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new TextBlock { Text = L.T("Photos tirées au hasard :"), VerticalAlignment = VerticalAlignment.Center }, _count, _useSelection },
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _start, _stop } },
                _status,
            },
        };
        if (_servers.Children.Count == 0)
        {
            _start.IsEnabled = false;
            _status.Text = L.T("Aucun serveur d'IA n'est réglé (Paramètres › Modèle).");
        }

        var close = new Button { Content = L.T("Fermer"), IsCancel = true };
        close.Click += (_, _) => Close();
        var buttons = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(close);
        buttons.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _clear } });

        var top = new DockPanel();
        var periodRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { new TextBlock { Text = L.T("Période :"), VerticalAlignment = VerticalAlignment.Center }, _period },
        };
        DockPanel.SetDock(periodRow, Dock.Right);
        top.Children.Add(periodRow);
        top.Children.Add(new TextBlock { Text = L.T("Mesures par modèle et par serveur"), FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var body = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                top,
                new TextBlock
                {
                    Text = L.T("Durée d'une réponse du modèle pour une photo, préparation de l'image non comprise. Images/min : vitesse d'un serveur qui traite une photo à la fois."),
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8,
                },
                new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
                _empty,
                new Separator(),
                test,
            },
        };
        var root = new DockPanel { Margin = new Thickness(0, 0, 16, 16) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        buttons.Margin = new Thickness(16, 0, 0, 0);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = body });
        Content = root;
        Opened += (_, _) => _ = ReloadAsync();
    }

    private DateTimeOffset? Since => _period.SelectedIndex switch
    {
        1 => DateTimeOffset.UtcNow.AddDays(-30),
        2 => DateTimeOffset.UtcNow.AddDays(-7),
        3 => DateTimeOffset.UtcNow.AddDays(-1),
        _ => null,
    };

    /// <summary>Libellé d'une sorte de tâche mesurée.</summary>
    public static string TaskLabel(string task) => task switch
    {
        PhotoDatabase.TimingDescription => L.T("Description"),
        PhotoDatabase.TimingElements => L.T("Analyse détaillée"),
        PhotoDatabase.TimingBenchmark => L.T("Test de vitesse"),
        _ => task,
    };

    private async Task ReloadAsync()
    {
        try
        {
            var since = Since;
            var path = _main.DatabasePath;
            var stats = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                return db.GetModelStats(since);
            });
            Fill(stats);
        }
        catch (Exception ex)
        {
            _status.Text = Errors.Show(ex);
        }
    }

    private void Fill(IReadOnlyList<ModelStats> stats)
    {
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        _table.ColumnDefinitions.Clear();
        _empty.IsVisible = stats.Count == 0;
        _table.IsVisible = stats.Count > 0;
        if (stats.Count == 0) return;

        var culture = CultureInfo.CurrentCulture;
        string Seconds(double s) => s.ToString(s >= 10 ? "0" : "0.0", culture);
        string[] headers =
        [
            L.T("Serveur"), L.T("Modèle"), L.T("Tâche"), L.T("Réponses"), L.T("Échecs"), L.T("Moyenne (s)"), L.T("Médiane (s)"),
            L.T("Plus rapide (s)"), L.T("Plus lente (s)"), L.T("Images/min"), L.T("Dernière mesure"),
        ];
        foreach (var _ in headers) _table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        // Les plus rapides d'abord, pour comparer d'un coup d'œil.
        var rows = stats.OrderBy(s => s.Task).ThenBy(s => s.Count == 0 ? double.MaxValue : s.Average).ToList();
        var fastest = rows.Where(r => r.Count > 0).GroupBy(r => r.Task).ToDictionary(g => g.Key, g => g.Min(r => r.Average));

        _table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var c = 0; c < headers.Length; c++) Cell(headers[c], 0, c, bold: true, right: c >= 3 && c <= 9);
        for (var i = 0; i < rows.Count; i++)
        {
            var s = rows[i];
            var row = i + 1;
            _table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var best = s.Count > 0 && fastest.TryGetValue(s.Task, out var min) && s.Average <= min && rows.Count(r => r.Task == s.Task) > 1;
            Cell(s.Server, row, 0);
            Cell(s.Model, row, 1, bold: best);
            Cell(TaskLabel(s.Task), row, 2);
            Cell(s.Count.ToString("N0", culture), row, 3, right: true);
            Cell(s.Failures.ToString("N0", culture), row, 4, right: true, warn: s.Failures > 0);
            Cell(s.Count == 0 ? "—" : Seconds(s.Average), row, 5, right: true, bold: best);
            Cell(s.Count == 0 ? "—" : Seconds(s.Median), row, 6, right: true);
            Cell(s.Count == 0 ? "—" : Seconds(s.Fastest), row, 7, right: true);
            Cell(s.Count == 0 ? "—" : Seconds(s.Slowest), row, 8, right: true);
            Cell(s.Count == 0 ? "—" : ThroughputMeter.Format(s.PerMinute, culture), row, 9, right: true, bold: best);
            Cell(s.Last.ToLocalTime().ToString("g", culture), row, 10);
        }
    }

    private void Cell(string text, int row, int column, bool bold = false, bool right = false, bool warn = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            HorizontalAlignment = right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };
        if (warn) block.Foreground = new SolidColorBrush(Color.Parse("#E08A00"));
        Grid.SetRow(block, row);
        Grid.SetColumn(block, column);
        _table.Children.Add(block);
    }

    private async Task RunTestAsync()
    {
        var servers = _servers.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (VisionSettings)c.Tag!).ToList();
        if (servers.Count == 0)
        {
            _status.Text = L.T("Cochez au moins un serveur.");
            return;
        }
        _run = new CancellationTokenSource();
        var token = _run.Token;
        _start.IsEnabled = false;
        _clear.IsEnabled = false;
        _stop.IsVisible = true;
        var path = _main.DatabasePath;
        var count = (int)(_count.Value ?? 5);
        var useSelection = _useSelection.IsChecked == true && _selection.Count > 0;
        var results = new List<BenchmarkResult>();
        using var inhibit = _main.Settings.PreventSleepDuringTasks ? SleepInhibitor.Acquire(L.T("Test de vitesse")) : null;
        try
        {
            var preparer = new MagickImagePreparer(servers[0].EffectiveImageMaxSide);
            var samples = useSelection
                ? _selection.Where(p => preparer.CanPrepare(p) && File.Exists(p)).ToList()
                : await Task.Run(() =>
                {
                    using var db = new PhotoDatabase(path);
                    return ModelBenchmark.PickSamples(db, preparer, count);
                }, token);
            if (samples.Count == 0)
            {
                _status.Text = L.T("Aucune photo utilisable : fichiers introuvables ou formats non pris en charge.");
                return;
            }
            var progress = new Progress<BenchmarkProgress>(p => _status.Text = p.CurrentPath is null
                ? L.F("{0} · {1} : terminé.", p.Server, p.Model)
                : L.F("{0} · {1} : photo {2} sur {3}\n{4}", p.Server, p.Model, p.Done + 1, p.Total, p.CurrentPath));
            foreach (var server in servers)
            {
                var name = server.Endpoint.Authority;
                var result = await Task.Run(async () =>
                {
                    using var http = HttpClients.Create(server.Timeout);
                    using var db = new PhotoDatabase(path);
                    var client = VisionClientFactory.CreateInteractive(http, server);
                    return await ModelBenchmark.RunAsync(name, client, new MagickImagePreparer(server.EffectiveImageMaxSide), server, samples,
                        (seconds, ok) => db.AddModelTiming(name, server.Model, PhotoDatabase.TimingBenchmark, seconds, ok), progress, token);
                }, token);
                results.Add(result);
                await ReloadAsync();
            }
            _status.Text = Summary(results, samples.Count);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            _status.Text = results.Count == 0 ? L.T("Test arrêté.") : L.T("Test arrêté.") + "\n" + Summary(results, 0);
        }
        catch (Exception ex)
        {
            _status.Text = Errors.Show(ex, L.T("Test de vitesse"));
        }
        finally
        {
            _run.Dispose();
            _run = null;
            _start.IsEnabled = true;
            _clear.IsEnabled = true;
            _stop.IsVisible = false;
            await ReloadAsync();
        }
    }

    private static string Summary(IReadOnlyList<BenchmarkResult> results, int photos)
    {
        var culture = CultureInfo.CurrentCulture;
        var lines = new List<string>();
        if (photos > 0) lines.Add(L.F("Test terminé sur {0} photo(s).", photos));
        foreach (var r in results.OrderBy(r => r.Average ?? double.MaxValue))
        {
            lines.Add(r.Average is { } average
                ? L.F("{0} · {1} : {2} s par photo, {3} images/min, {4} échec(s)", r.Server, r.Model, average.ToString("0.0", culture),
                    ThroughputMeter.Format(r.PerMinute, culture), r.Failed)
                : L.F("{0} · {1} : aucune réponse ({2})", r.Server, r.Model, r.LastError ?? "?"));
        }
        return string.Join("\n", lines);
    }

    private async Task ClearAsync()
    {
        if (!_confirmClear)
        {
            _confirmClear = true;
            _clear.Content = L.T("Confirmer l'effacement de toutes les mesures");
            return;
        }
        _confirmClear = false;
        _clear.Content = L.T("Effacer les mesures");
        try
        {
            var path = _main.DatabasePath;
            var removed = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                return db.ClearModelTimings();
            });
            _status.Text = L.F("{0} mesure(s) effacée(s).", removed);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            _status.Text = Errors.Show(ex);
        }
    }
}
