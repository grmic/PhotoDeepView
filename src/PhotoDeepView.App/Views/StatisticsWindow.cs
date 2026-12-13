using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.Resources;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>Statistiques de la base ouverte (lecture seule) : chiffres clés et répartitions en barres.</summary>
public sealed class StatisticsWindow : Window
{
    private readonly StackPanel _body = new() { Spacing = 14, Margin = new Thickness(20) };

    public StatisticsWindow(string databasePath)
    {
        Title = Strings.StatisticsTitle;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 640;
        Height = 760;
        MinWidth = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _body.Children.Add(new TextBlock { Text = L.T("Calcul des statistiques…"), Opacity = 0.7 });
        var close = new Button { Content = Strings.Close, HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true, Margin = new Thickness(20, 0, 20, 16) };
        close.Click += (_, _) => Close();
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { Content = _body });
        Content = root;
        Opened += async (_, _) =>
        {
            try
            {
                var stats = await Task.Run(() =>
                {
                    using var db = new PhotoDatabase(databasePath);
                    return db.GetStatistics();
                });
                Fill(databasePath, stats);
            }
            catch (Exception ex)
            {
                _body.Children.Clear();
                _body.Children.Add(new TextBlock { Text = L.F("Erreur : {0}", ex.Message), TextWrapping = TextWrapping.Wrap });
            }
        };
    }

    private void Fill(string databasePath, LibraryStatistics s)
    {
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = Path.GetFileName(databasePath), FontSize = 18, FontWeight = FontWeight.SemiBold });
        _body.Children.Add(new TextBlock { Text = databasePath, FontSize = 11, Opacity = 0.6, TextWrapping = TextWrapping.Wrap });

        var culture = CultureInfo.CurrentCulture;
        string N(long n) => n.ToString("N0", culture);
        string Part(long n) => s.Photos == 0 ? N(n) : L.F("{0} ({1:0} %)", N(n), 100.0 * n / s.Photos);

        var period = s.Oldest is { } a && s.Newest is { } b
            ? L.F("{0} à {1}", a.ToString("d", culture), b.ToString("d", culture))
            : L.T("inconnue");
        Section(L.T("En bref"), [
            (L.T("Photos"), N(s.Photos)),
            (L.T("Taille totale des fichiers"), Size(s.TotalBytes)),
            (L.T("Période de prise de vue"), period),
            (L.T("Décrites par l'IA"), Part(s.Described)),
            (L.T("Échecs de description"), N(s.DescriptionFailed)),
            (L.T("Fiches modifiées à la main"), N(s.EditedByUser)),
            (L.T("Contenu analysé en détail"), Part(s.ElementsAnalysed)),
            (L.T("Avec position GPS"), Part(s.WithGps)),
            (L.T("Dans un catalogue Lightroom"), L.F("{0}, {1} catalogue(s)", Part(s.InLightroom), N(s.Catalogs))),
            (L.T("Réponses du chat enregistrées"), N(s.ChatAnswers)),
            (L.T("Visages trouvés"), L.F("{0}, dont {1} nommé(s)", N(s.Faces), N(s.NamedFaces))),
            (L.T("Personnes nommées"), N(s.People)),
            (L.T("Fichiers exclus de l'indexation"), N(s.Excluded)),
        ]);
        Bars(L.T("Par année de prise de vue"), s.ByYear);
        Bars(L.T("Par appareil"), s.ByCamera);
        Bars(L.T("Par dossier"), s.ByFolder);
        Bars(L.T("Par format"), s.ByFormat);
        Bars(L.T("Par rendu"), s.ByRendering);
        Bars(L.T("Par modèle d'IA (descriptions)"), s.ByModel);
    }

    private static string Size(long bytes) => bytes switch
    {
        >= 1L << 40 => L.F("{0:0.0} To", bytes / (double)(1L << 40)),
        >= 1L << 30 => L.F("{0:0.0} Go", bytes / (double)(1L << 30)),
        _ => L.F("{0:0.0} Mo", bytes / (double)(1L << 20)),
    };

    private void Section(string title, IReadOnlyList<(string Label, string Value)> rows)
    {
        _body.Children.Add(Heading(title));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 16, RowSpacing = 4 };
        for (var i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[i].Label, Opacity = 0.75 };
            var value = new TextBlock { Text = rows[i].Value, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(label, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
        }
        _body.Children.Add(grid);
    }

    private void Bars(string title, IReadOnlyList<StatisticsRow> rows)
    {
        if (rows.Count == 0) return;
        _body.Children.Add(Heading(title));
        var max = Math.Max(1, rows.Max(r => r.Count));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*,Auto"), ColumnSpacing = 10, RowSpacing = 3 };
        for (var i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[i].Label, TextTrimming = TextTrimming.PrefixCharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(label, rows[i].Label);
            var bar = new ProgressBar { Minimum = 0, Maximum = max, Value = rows[i].Count, MinWidth = 0, Height = 10, VerticalAlignment = VerticalAlignment.Center };
            var count = new TextBlock { Text = rows[i].Count.ToString("N0", CultureInfo.CurrentCulture), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetRow(label, i);
            Grid.SetRow(bar, i);
            Grid.SetColumn(bar, 1);
            Grid.SetRow(count, i);
            Grid.SetColumn(count, 2);
            grid.Children.Add(label);
            grid.Children.Add(bar);
            grid.Children.Add(count);
        }
        _body.Children.Add(grid);
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
}
