using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.ColorAnalysis;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Chercher par couleur… : choisir une couleur (palette ou code), puis afficher les photos où elle domine.
/// Calcul local, d'après les couleurs dominantes mesurées avec l'empreinte visuelle.
/// </summary>
public sealed class ColorSearchWindow : Window
{
    private readonly MainViewModel _main;
    private readonly TextBox _hex = new() { Width = 120, PlaceholderText = "#2F5DA8" };
    private readonly Border _preview = new() { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), BorderBrush = new SolidColorBrush(Color.Parse("#40000000")), BorderThickness = new Thickness(1) };
    private readonly Slider _minShare = new() { Minimum = 5, Maximum = 60, Value = 15, TickFrequency = 5, IsSnapToTickEnabled = true, Width = 220 };
    private readonly TextBlock _minShareText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly Button _compute = new() { Content = L.T("Calculer maintenant"), IsVisible = false };
    private string _name = string.Empty;

    public ColorSearchWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Chercher par couleur");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 560;
        Height = 520;
        MinWidth = 460;
        MinHeight = 420;

        var palette = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        foreach (var (name, hex) in ColorSearch.Palette)
        {
            var swatch = new Button
            {
                Width = 52, Height = 40, Background = new SolidColorBrush(Color.Parse(hex)),
                BorderBrush = new SolidColorBrush(Color.Parse("#40000000")), BorderThickness = new Thickness(1),
            };
            ToolTip.SetTip(swatch, L.T(name));
            swatch.Click += async (_, _) =>
            {
                _hex.Text = hex;
                _name = L.T(name);
                await SearchAsync();
            };
            palette.Children.Add(swatch);
        }
        _hex.TextChanged += (_, _) =>
        {
            var color = DominantColors.ParseHex(_hex.Text);
            _preview.Background = color is { } c ? new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B)) : null;
            if (color is { } chosen && !ColorSearch.Palette.Any(p => p.Hex.Equals(chosen.Hex, StringComparison.OrdinalIgnoreCase))) _name = chosen.Hex;
        };
        _minShare.PropertyChanged += (_, e) =>
        {
            if (e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) _minShareText.Text = L.F("{0} % de l'image au moins", Math.Round(_minShare.Value));
        };
        _minShareText.Text = L.F("{0} % de l'image au moins", Math.Round(_minShare.Value));
        var search = new Button { Content = L.T("Rechercher"), Classes = { "accent" } };
        search.Click += async (_, _) => await SearchAsync();
        _hex.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) await SearchAsync();
        };

        var help = new TextBlock
        {
            Text = L.T("Cliquez sur une couleur, ou tapez son code (#RRGGBB). Les photos où elle domine s'affichent dans la fenêtre principale, avec la part de l'image qu'elle occupe. Les couleurs proches comptent aussi. Les couleurs dominantes sont mesurées sur l'ordinateur, avec l'empreinte visuelle, sans IA."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 14,
            Children =
            {
                palette,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new TextBlock { Text = L.T("Code de la couleur :"), VerticalAlignment = VerticalAlignment.Center }, _hex, _preview, search },
                },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _minShare, _minShareText } },
                _info,
                _compute,
                help,
            },
        };
        _compute.Click += async (_, _) =>
        {
            _compute.IsVisible = false;
            _info.Text = L.T("Calcul des couleurs : suivez l'avancement dans la fenêtre principale.");
            await _main.ComputeFingerprintsAsync();
            ShowMissing();
        };
        Opened += (_, _) => ShowMissing();
    }

    private void ShowMissing()
    {
        var missing = _main.CountWithoutDominantColors();
        _compute.IsVisible = missing > 0 && !_main.IsRunning;
        _info.Text = missing > 0
            ? L.F("{0} photo(s) n'ont pas encore leurs couleurs dominantes (indexées avant la 1.8) : elles ne sont pas trouvées tant qu'elles ne sont pas calculées.", missing)
            : string.Empty;
    }

    public async Task SearchAsync()
    {
        if (DominantColors.ParseHex(_hex.Text) is not { } color)
        {
            _info.Text = L.T("Choisissez une couleur, ou tapez un code comme #2F5DA8.");
            return;
        }
        var count = await _main.ShowColorResultsAsync(color, _name.Length > 0 ? _name : color.Hex, _minShare.Value / 100);
        _info.Text = count == 0
            ? L.T("Aucune photo où cette couleur domine. Essayez une part minimale plus faible ou une couleur voisine.")
            : L.F("{0} photo(s) affichée(s) dans la fenêtre principale.", count);
    }
}
