using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Web;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Sites web… : indexer les images d'un site (le sien, en général), mettre à jour ou retirer un site,
/// voir ses images et les photos de la bibliothèque qui y sont publiées.
/// </summary>
public sealed class WebSitesWindow : Window
{
    private readonly MainViewModel _main;
    private readonly TextBox _address = new() { PlaceholderText = "https://www.mon-site.ch", MinWidth = 320 };
    private readonly NumericUpDown _pages = new() { Minimum = 1, Maximum = WebCrawlOptions.MaxPagesLimit, Value = 200, Increment = 50, FormatString = "0", Width = 140 };
    private readonly StackPanel _sites = new() { Spacing = 8 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.85 };
    private readonly Button _index = new() { Content = L.T("Indexer le site"), Classes = { "accent" } };
    private readonly TextBlock _signatures = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Button _computeSignatures = new() { Content = L.T("Calculer maintenant") };
    private readonly StackPanel _signaturesRow = new() { Spacing = 6, IsVisible = false };
    private long? _confirmRemove;

    public WebSitesWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Sites web");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 640;
        MinWidth = 560;
        MinHeight = 440;

        _index.Click += (_, _) => Start(_address.Text ?? string.Empty, (int)(_pages.Value ?? 200));
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) Start(_address.Text ?? string.Empty, (int)(_pages.Value ?? 200));
        };
        var published = new Button { Content = L.T("Afficher mes photos publiées sur le web") };
        published.Click += (_, _) => _main.ShowPublishedOriginals();

        var verify = new CheckBox
        {
            Content = L.T("Faire vérifier les liens probables par l'IA locale (compare l'image du web et l'original côte à côte)"),
            IsChecked = _main.VerifyWebOriginalsWithAi,
        };
        verify.IsCheckedChanged += (_, _) => _main.SetVerifyWebOriginalsWithAi(verify.IsChecked == true);
        _computeSignatures.Click += async (_, _) =>
        {
            _computeSignatures.IsEnabled = false;
            await _main.ComputeFingerprintsAsync();
            Reload();
        };
        _signaturesRow.Children.Add(_signatures);
        _signaturesRow.Children.Add(_computeSignatures);

        var help = new TextBlock
        {
            Text = L.T("PhotoDeepView lit les pages du site comme un visiteur (sans JavaScript) : il suit le plan du site (sitemap) et les liens vers les autres pages du même site, jusqu'au nombre de pages choisi, et respecte robots.txt. Les images trouvées (JPEG, PNG, WebP, 400 pixels au moins) sont copiées dans un cache à côté de la base, puis décrites par l'IA comme vos photos. PhotoDeepView cherche ensuite l'original de chaque image dans votre bibliothèque, en comparant les images sur l'ordinateur, même si le nom du fichier a changé : la fiche indique où chaque photo est publiée, ou un lien probable avec l'original et son pourcentage. Si l'option est cochée, l'IA locale vérifie les liens probables. Les sites suppriment souvent les métadonnées : la date, l'appareil et le lieu viennent alors de l'original. N'indexez que vos propres sites, ou des sites dont vous avez l'accord."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var form = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), ColumnSpacing = 8, RowSpacing = 8 };
        form.Children.Add(new TextBlock { Text = L.T("Adresse du site :"), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(_address, 1);
        form.Children.Add(_address);
        var pagesLabel = new TextBlock { Text = L.T("Pages au plus :"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(pagesLabel, 1);
        form.Children.Add(pagesLabel);
        var pagesRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _pages, _index } };
        Grid.SetRow(pagesRow, 1);
        Grid.SetColumn(pagesRow, 1);
        form.Children.Add(pagesRow);

        var content = new StackPanel
        {
            Spacing = 14,
            Children =
            {
                form,
                verify,
                _signaturesRow,
                _info,
                new TextBlock { Text = L.T("Sites indexés"), FontWeight = FontWeight.SemiBold, FontSize = 15 },
                _sites,
                published,
                help,
            },
        };
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = content } };
        Opened += (_, _) => Reload();
        _main.PropertyChanged += OnMainChanged;
        Closed += (_, _) => _main.PropertyChanged -= OnMainChanged;
    }

    /// <summary>La liste et le bouton suivent la tâche de fond (fin de l'indexation d'un site).</summary>
    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsRunning)) Reload();
    }

    private void Start(string address, int pages)
    {
        var error = _main.StartWebSiteIndexing(address, pages);
        _info.Text = error ?? L.T("Indexation lancée : suivez l'avancement dans la fenêtre principale (Pause et Arrêter y sont aussi).");
        Reload();
    }

    private void Reload()
    {
        _index.IsEnabled = !_main.IsRunning;
        _sites.Children.Clear();
        try
        {
            var missing = _main.CountPhotosWithoutSignature();
            _signaturesRow.IsVisible = missing > 0;
            _signatures.Text = L.F("{0} photo(s) de la bibliothèque n'ont pas encore de signature visuelle : leur publication sur le web ne peut pas être reconnue.", missing);
            _computeSignatures.IsEnabled = !_main.IsRunning;
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _signaturesRow.IsVisible = false;
        }
        IReadOnlyList<WebSite> sites;
        try
        {
            sites = _main.GetWebSites();
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            _info.Text = ex.Message;
            return;
        }
        if (sites.Count == 0)
        {
            _sites.Children.Add(new TextBlock { Text = L.T("Aucun site pour l'instant."), Opacity = 0.7 });
            return;
        }
        var culture = CultureInfo.GetCultureInfo(L.Language);
        foreach (var site in sites)
        {
            var when = site.LastCrawlUtc is { } d ? d.ToLocalTime().ToString("g", culture) : L.T("jamais");
            var details = L.F("{0} image(s) · {1} page(s) lue(s) · limite {2} pages · mis à jour : {3}", site.ImageCount, site.PagesCrawled, site.PageLimit, when);
            var update = new Button { Content = L.T("Mettre à jour"), IsEnabled = !_main.IsRunning };
            update.Click += (_, _) => Start(site.Url, site.PageLimit);
            var show = new Button { Content = L.T("Afficher les images") };
            show.Click += (_, _) => _main.ShowWebSiteImages(site, withoutOriginalOnly: false);
            var rematch = new Button { Content = L.T("Rechercher les originaux"), IsEnabled = !_main.IsRunning };
            ToolTip.SetTip(rematch, L.T("Compare à nouveau les images du site avec toute la bibliothèque (après avoir indexé d'autres photos, par exemple)"));
            rematch.Click += (_, _) =>
            {
                _info.Text = _main.RematchWebSite(site) ?? L.T("Recherche lancée : suivez l'avancement dans la fenêtre principale.");
                Reload();
            };
            var orphans = new Button { Content = L.T("Sans original") };
            ToolTip.SetTip(orphans, L.T("Images du site dont l'original n'a pas été retrouvé dans la bibliothèque"));
            orphans.Click += (_, _) => _main.ShowWebSiteImages(site, withoutOriginalOnly: true);
            var confirming = _confirmRemove == site.Id;
            var remove = new Button { Content = confirming ? L.T("Confirmer le retrait") : L.T("Retirer"), IsEnabled = !_main.IsRunning };
            if (confirming) remove.Classes.Add("accent");
            ToolTip.SetTip(remove, L.T("Retire le site, ses images et leur cache de la base. Vos photos ne sont pas touchées."));
            remove.Click += (_, _) =>
            {
                if (_confirmRemove != site.Id)
                {
                    _confirmRemove = site.Id;
                    _info.Text = L.F("Cliquez sur « Confirmer le retrait » pour retirer {0} et ses {1} image(s) de la base.", site.Url, site.ImageCount);
                }
                else
                {
                    _confirmRemove = null;
                    _info.Text = _main.RemoveWebSite(site);
                }
                Reload();
            };
            _sites.Children.Add(new Border
            {
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.Parse("#40808080")),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        new SelectableTextBlock { Text = "🌐 " + site.Url, FontWeight = FontWeight.SemiBold },
                        new TextBlock { Text = details, FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap },
                        new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Children = { update, show, orphans, rematch, remove } },
                    },
                },
            });
        }
    }
}
