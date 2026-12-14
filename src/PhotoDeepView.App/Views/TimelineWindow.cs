using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Timeline;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Frise chronologique… : nombre de photos par année ; un clic sur une barre descend aux mois, puis aux jours.
/// « Afficher » montre les photos de la période dans la fenêtre principale. Lecture seule.
/// </summary>
public sealed class TimelineWindow : Window
{
    private const double BarAreaHeight = 260;
    private readonly MainViewModel _main;
    private readonly StackPanel _bars = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly Button _up = new() { Content = "↑ " + L.T("Niveau au-dessus") };
    private readonly Button _showAll = new() { Content = L.T("Afficher la période"), Classes = { "accent" } };
    private readonly Button _undated = new();
    private readonly CultureInfo _culture = CultureInfo.GetCultureInfo(L.Language);
    private IReadOnlyList<(long Id, DateTimeOffset? TakenAt)> _dates = [];
    private TimelineLevel _level = TimelineLevel.Years;
    private int _year, _month;

    public TimelineWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Frise chronologique");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 900;
        Height = 520;
        MinWidth = 560;
        MinHeight = 420;
        _up.Click += (_, _) =>
        {
            _level = _level == TimelineLevel.Days ? TimelineLevel.Months : TimelineLevel.Years;
            Fill();
        };
        _showAll.Click += (_, _) =>
        {
            var period = _level switch
            {
                TimelineLevel.Months => new TimelineBucket(TimelineLevel.Years, _year, 1, 1, 0),
                TimelineLevel.Days => new TimelineBucket(TimelineLevel.Months, _year, _month, 1, 0),
                _ => null,
            };
            if (period is not null) _main.ShowPeriod(_dates, period);
        };
        _undated.Click += (_, _) => _main.ShowUndated(_dates);

        var help = new TextBlock
        {
            Text = L.T("Cliquez sur une barre pour voir le détail de la période (mois, puis jours) ; double-cliquez pour afficher ses photos dans la fenêtre principale. Les dates sont celles de la prise de vue, à l'heure de l'appareil."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var top = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(0, 0, 0, 12),
            Children = { _title, new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { _up, _showAll, _undated } }, _info },
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(help, Dock.Bottom);
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = _bars,
        };
        help.Margin = new Thickness(0, 12, 0, 0);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, help, scroller } };
        Opened += async (_, _) => await ReloadAsync();
    }

    public async Task ReloadAsync()
    {
        _dates = await _main.GetTakenDatesAsync();
        Fill();
    }

    /// <summary>Descend directement à un niveau (pour les captures de la documentation).</summary>
    public void Open(TimelineLevel level, int year = 0, int month = 0)
    {
        (_level, _year, _month) = (level, year, month);
        Fill();
    }

    private void Fill()
    {
        var buckets = TimelineBuilder.Build(_dates.Select(d => d.TakenAt), _level, _year, _month);
        _bars.Children.Clear();
        _up.IsVisible = _showAll.IsVisible = _level != TimelineLevel.Years;
        var undated = _dates.Count(d => d.TakenAt is null);
        _undated.Content = L.F("Sans date : {0}", undated);
        _undated.IsVisible = undated > 0 && _level == TimelineLevel.Years;
        var total = buckets.Sum(b => b.Count);
        _title.Text = _level switch
        {
            TimelineLevel.Years => L.T("Toutes les années"),
            TimelineLevel.Months => _year.ToString(CultureInfo.InvariantCulture),
            _ => new DateTime(_year, _month, 1).ToString("MMMM yyyy", _culture),
        };
        _info.Text = buckets.Count == 0
            ? L.T("Aucune photo datée dans cette base.")
            : L.F("{0} photo(s) datée(s) sur la période.", total);
        if (buckets.Count == 0) return;
        var max = Math.Max(1, buckets.Max(b => b.Count));
        var width = _level == TimelineLevel.Days ? 22 : _level == TimelineLevel.Months ? 52 : 46;
        var accent = this.TryFindResource("SystemAccentColor", ActualThemeVariant, out var res) && res is Color c ? c : Color.Parse("#0060C0");
        foreach (var bucket in buckets)
        {
            var height = bucket.Count == 0 ? 0 : Math.Max(4, BarAreaHeight * bucket.Count / max);
            var bar = new Border
            {
                Width = width, Height = height, CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = new SolidColorBrush(accent, bucket.Count == 0 ? 0 : 0.85),
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            var column = new StackPanel
            {
                Spacing = 2, Width = width + 2, Background = Brushes.Transparent,
                Children =
                {
                    new Border
                    {
                        Height = BarAreaHeight + 16,
                        Child = new StackPanel
                        {
                            VerticalAlignment = VerticalAlignment.Bottom, Spacing = 2,
                            Children =
                            {
                                new TextBlock { Text = bucket.Count > 0 ? bucket.Count.ToString(CultureInfo.InvariantCulture) : string.Empty, FontSize = 10, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center },
                                bar,
                            },
                        },
                    },
                    new TextBlock { Text = bucket.ShortLabel(_culture), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center },
                },
            };
            ToolTip.SetTip(column, L.F("{0} : {1} photo(s)", bucket.LongLabel(_culture), bucket.Count));
            if (bucket.Count > 0)
            {
                column.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
                column.Tapped += (_, _) =>
                {
                    if (_level == TimelineLevel.Years) Open(TimelineLevel.Months, bucket.Year);
                    else if (_level == TimelineLevel.Months) Open(TimelineLevel.Days, bucket.Year, bucket.Month);
                    else _main.ShowPeriod(_dates, bucket);
                };
                column.DoubleTapped += (_, e) =>
                {
                    e.Handled = true;
                    _main.ShowPeriod(_dates, bucket);
                };
            }
            _bars.Children.Add(column);
        }
    }
}
