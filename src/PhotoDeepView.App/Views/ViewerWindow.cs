using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PhotoDeepView.App.Resources;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Visionneuse plein écran et diaporama, en lecture seule : la photo d'origine est lue (aperçu intégré pour un RAW),
/// réduite à la taille de l'écran, et rien n'est écrit. ← → : précédente / suivante, Espace : lecture / pause,
/// I : informations, F : plein écran, Échap : fermer.
/// </summary>
public sealed class ViewerWindow : Window
{
    /// <summary>Durées proposées pour le diaporama, en secondes.</summary>
    public static readonly int[] Intervals = [2, 3, 5, 8, 10, 15, 30, 60];

    private readonly IReadOnlyList<PhotoRecord> _photos;
    private readonly Action<int>? _intervalChanged;
    private readonly Image _image = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _message = new() { Foreground = Brushes.LightGray, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _counter = new() { Foreground = Brushes.White, FontSize = 13, Opacity = 0.8 };
    private readonly TextBlock _title = new() { Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _details = new() { Foreground = Brushes.White, FontSize = 13, Opacity = 0.85, TextWrapping = TextWrapping.Wrap, MaxLines = 6, TextTrimming = TextTrimming.WordEllipsis };
    private readonly Border _infoPanel;
    private readonly Border _toolbar;
    private readonly Button _playButton;
    private readonly ComboBox _interval;
    private readonly DispatcherTimer _slideTimer = new();
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Dictionary<int, Task<Bitmap?>> _cache = [];
    private MagickImagePreparer? _preparer;
    private int _index;
    private int _shown = -1;
    private bool _showInfo = true;

    public ViewerWindow(IReadOnlyList<PhotoRecord> photos, int start, bool play, int seconds, Action<int>? intervalChanged = null)
    {
        _photos = photos;
        _index = Math.Clamp(start, 0, Math.Max(0, photos.Count - 1));
        _intervalChanged = intervalChanged;
        Title = Strings.ViewerTitle;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Background = Brushes.Black;
        WindowState = WindowState.FullScreen;
        Width = 1200;
        Height = 800;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _playButton = ToolButton("▶", Strings.ViewerPlayTip, () => SetPlaying(!_slideTimer.IsEnabled));
        _interval = new ComboBox
        {
            ItemsSource = Intervals.Select(s => L.F("{0} s", s)).ToList(),
            SelectedIndex = Math.Max(0, Array.IndexOf(Intervals, Nearest(seconds))),
            VerticalAlignment = VerticalAlignment.Center,
            Focusable = false,
        };
        ToolTip.SetTip(_interval, Strings.ViewerIntervalTip);
        _interval.SelectionChanged += (_, _) =>
        {
            var s = Intervals[Math.Max(0, _interval.SelectedIndex)];
            _slideTimer.Interval = TimeSpan.FromSeconds(s);
            _intervalChanged?.Invoke(s);
        };
        _slideTimer.Interval = TimeSpan.FromSeconds(Intervals[Math.Max(0, _interval.SelectedIndex)]);
        _slideTimer.Tick += (_, _) => Move(1, wrap: true);
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_slideTimer.IsEnabled) _toolbar!.IsVisible = false;
        };

        _toolbar = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(170, 20, 20, 20)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 16),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    ToolButton("⏮", Strings.ViewerPreviousTip, () => Move(-1, wrap: false)),
                    _playButton,
                    ToolButton("⏭", Strings.ViewerNextTip, () => Move(1, wrap: false)),
                    _interval,
                    ToolButton("ⓘ", Strings.ViewerInfoTip, ToggleInfo),
                    ToolButton("⛶", Strings.ViewerFullScreenTip, ToggleFullScreen),
                    ToolButton("✕", Strings.ViewerCloseTip, Close),
                    _counter,
                },
            },
        };
        ((StackPanel)_toolbar.Child).Children[^1].VerticalAlignment = VerticalAlignment.Center;

        _infoPanel = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 10),
            Margin = new Thickness(16),
            MaxWidth = 720,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new StackPanel { Spacing = 4, Children = { _title, _details } },
        };

        Content = new Grid { Children = { _image, _message, _infoPanel, _toolbar } };
        PointerMoved += (_, _) => ShowToolbar();
        PointerPressed += (_, e) =>
        {
            // Clic sur l'image : photo suivante (bouton gauche) ou précédente (bouton droit).
            if (e.Source is Image or Grid)
            {
                var right = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
                Move(right ? -1 : 1, wrap: false);
            }
        };
        Opened += (_, _) =>
        {
            Show(_index);
            if (play) SetPlaying(true);
        };
        Closed += (_, _) =>
        {
            _slideTimer.Stop();
            _hideTimer.Stop();
            foreach (var task in _cache.Values)
            {
                if (task.IsCompletedSuccessfully) task.Result?.Dispose();
            }
            _cache.Clear();
        };
    }

    private static int Nearest(int seconds) => Intervals.MinBy(i => Math.Abs(i - seconds));

    private static Button ToolButton(string text, string tip, Action action)
    {
        var button = new Button { Content = text, FontSize = 16, MinWidth = 40, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right or Key.Down or Key.PageDown: Move(1, wrap: false); break;
            case Key.Left or Key.Up or Key.PageUp: Move(-1, wrap: false); break;
            case Key.Home: Go(0); break;
            case Key.End: Go(_photos.Count - 1); break;
            case Key.Space: SetPlaying(!_slideTimer.IsEnabled); break;
            case Key.I: ToggleInfo(); break;
            case Key.F: ToggleFullScreen(); break;
            case Key.Escape: Close(); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    private void ShowToolbar()
    {
        _toolbar.IsVisible = true;
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void ToggleInfo()
    {
        _showInfo = !_showInfo;
        _infoPanel.IsVisible = _showInfo;
    }

    private void ToggleFullScreen() =>
        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;

    private void SetPlaying(bool playing)
    {
        if (_photos.Count < 2) playing = false;
        if (playing)
        {
            _slideTimer.Start();
            _playButton.Content = "⏸";
            ToolTip.SetTip(_playButton, Strings.ViewerPauseTip);
            ShowToolbar();
        }
        else
        {
            _slideTimer.Stop();
            _playButton.Content = "▶";
            ToolTip.SetTip(_playButton, Strings.ViewerPlayTip);
            _toolbar.IsVisible = true;
        }
    }

    private void Move(int delta, bool wrap)
    {
        if (_photos.Count == 0) return;
        var next = _index + delta;
        if (wrap) next = (next % _photos.Count + _photos.Count) % _photos.Count;
        Go(Math.Clamp(next, 0, _photos.Count - 1));
        // Un pas manuel relance le décompte du diaporama.
        if (!wrap && _slideTimer.IsEnabled)
        {
            _slideTimer.Stop();
            _slideTimer.Start();
        }
    }

    private void Go(int index)
    {
        if (index == _index && _shown == index) return;
        _index = index;
        Show(index);
    }

    private async void Show(int index)
    {
        if (_photos.Count == 0)
        {
            _message.Text = Strings.ViewerEmpty;
            return;
        }
        var photo = _photos[index];
        _counter.Text = L.F("{0} / {1}", index + 1, _photos.Count);
        _title.Text = photo.FileName;
        _details.Text = Details(photo);
        _message.Text = string.Empty;

        var bitmap = await Load(index);
        if (index != _index) return; // l'utilisateur est déjà passé à une autre photo
        _image.Source = bitmap;
        _shown = index;
        _message.Text = bitmap is null ? L.F("Aperçu indisponible : {0}", photo.FileName) : string.Empty;

        // Garde la photo affichée et ses voisines, prépare la suivante.
        foreach (var stale in _cache.Keys.Where(k => Math.Abs(k - index) > 1).ToList())
        {
            if (_cache[stale].IsCompletedSuccessfully && !ReferenceEquals(_cache[stale].Result, _image.Source)) _cache[stale].Result?.Dispose();
            _cache.Remove(stale);
        }
        if (index + 1 < _photos.Count) _ = Load(index + 1);
        if (index > 0) _ = Load(index - 1);
    }

    private static string Details(PhotoRecord photo)
    {
        var parts = new List<string>();
        if (photo.TakenAt is { } taken) parts.Add(taken.ToString("g", System.Globalization.CultureInfo.CurrentCulture));
        if (!string.IsNullOrWhiteSpace(photo.CameraModel)) parts.Add(photo.CameraModel);
        var head = string.Join(" · ", parts);
        var description = Core.Export.ExportFields.Description(photo.Description).Replace('\n', ' ');
        return string.IsNullOrEmpty(description) ? head : head.Length == 0 ? description : head + "\n" + description;
    }

    private Task<Bitmap?> Load(int index)
    {
        if (_cache.TryGetValue(index, out var existing)) return existing;
        _preparer ??= new MagickImagePreparer(ScreenLongSide(), 90);
        var photo = _photos[index];
        var path = photo.Path;
        var preparer = _preparer;
        var task = Task.Run<Bitmap?>(async () =>
        {
            try
            {
                if (!File.Exists(path))
                {
                    // Disque débranché : l'aperçu gardé pour la consultation hors ligne, ou la plus grande vignette.
                    var cached = ViewModels.OfflineImages.FindCached(photo);
                    return cached is null ? null : new Bitmap(new MemoryStream(cached));
                }
                var prepared = await preparer.PrepareAsync(path).ConfigureAwait(false);
                using var stream = new MemoryStream(prepared.Bytes);
                return new Bitmap(stream);
            }
            catch (Exception)
            {
                return null;
            }
        });
        _cache[index] = task;
        return task;
    }

    /// <summary>Côté long de l'écran en pixels réels (Retina compris), entre 1280 et 4096.</summary>
    private int ScreenLongSide()
    {
        var screen = Screens.ScreenFromVisual(this) ?? Screens.Primary;
        var side = screen is null ? 2560 : Math.Max(screen.Bounds.Width, screen.Bounds.Height);
        return Math.Clamp(side, 1280, 4096);
    }
}
