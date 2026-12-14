using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Series;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Ordre d'accrochage d'une série : le modèle propose un récit, ou l'ordinateur des transitions visuelles. L'ordre
/// proposé s'affiche ; il n'est appliqué à la série que si l'utilisateur le décide, et l'ordre précédent peut être rétabli.
/// </summary>
public sealed class ExhibitionOrderWindow : Window
{
    private sealed record Slot(int Position, PhotoItemViewModel Item);

    private readonly MainViewModel _main;
    private readonly PhotoSeries _series;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Single };
    private readonly TextBlock _explanation = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly TextBox _instructions = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 44,
        PlaceholderText = L.T("Consignes pour le modèle (facultatif) : commencer par…, finir sur…, alterner couleur et noir et blanc…"),
    };
    private readonly Button _ai = new() { Content = L.T("Demander à l'IA"), Classes = { "accent" } };
    private readonly Button _visual = new() { Content = L.T("Transitions visuelles") };
    private readonly Button _apply = new() { Content = L.T("Appliquer cet ordre"), IsEnabled = false };
    private readonly Button _undo = new() { Content = L.T("Rétablir l'ordre précédent"), IsVisible = false };
    private IReadOnlyList<long> _current = [];
    private IReadOnlyList<long>? _proposed;
    private IReadOnlyList<long>? _previous;
    private CancellationTokenSource? _cts;

    public ExhibitionOrderWindow(MainViewModel main, PhotoSeries series)
    {
        _main = main;
        _series = series;
        Title = L.F("Ordre de la série « {0} »", series.Name);
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 820;
        Height = 760;
        MinWidth = 560;
        MinHeight = 520;
        _instructions.Text = main.Settings.ExhibitionInstructions;
        _list.ItemsPanel = new Avalonia.Controls.Templates.FuncTemplate<Panel?>(() => new WrapPanel());
        _list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Slot>((row, _) =>
        {
            if (row is null) return new TextBlock();
            var image = new Image { Width = 120, Height = 90, Stretch = Stretch.Uniform };
            image.Bind(Image.SourceProperty, new Avalonia.Data.Binding(nameof(PhotoItemViewModel.Thumbnail)) { Source = row.Item });
            return new StackPanel
            {
                Width = 128, Spacing = 2,
                Children =
                {
                    image,
                    new TextBlock { Text = $"{row.Position}. {row.Item.FileName}", FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis },
                },
            };
        });

        _ai.Click += async (_, _) => await ProposeAsync(useAi: true);
        _visual.Click += async (_, _) => await ProposeAsync(useAi: false);
        _apply.Click += (_, _) => Apply();
        _undo.Click += (_, _) =>
        {
            if (_previous is null) return;
            _main.ApplySeriesOrder(_series, _previous);
            _current = _previous;
            _previous = null;
            _undo.IsVisible = false;
            _proposed = null;
            _apply.IsEnabled = false;
            _explanation.Text = string.Empty;
            Fill(_current);
            _info.Text = L.T("Ordre précédent rétabli.");
        };

        var help = new TextBlock
        {
            Text = L.T("« Demander à l'IA » envoie au modèle les descriptions, les mots-clés et la note de la série (pas les images) et lui demande un ordre qui raconte quelque chose : ouverture, fil, transitions, rythme et fin. « Transitions visuelles » enchaîne les photos qui se ressemblent le plus (couleurs, lumière, composition), calculé sur l'ordinateur. L'ordre n'est appliqué à la série que si vous cliquez sur « Appliquer cet ordre »."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var top = new StackPanel
        {
            Spacing = 8, Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                _instructions,
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { _ai, _visual, _apply, _undo } },
                _info,
            },
        };
        var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0), Children = { _explanation, help } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(16), Children = { top, bottom, _list } };
        Opened += (_, _) =>
        {
            using (var db = new PhotoDatabase(_main.DatabasePath)) _current = db.GetSeriesPhotoIds(_series.Id);
            Fill(_current);
            _info.Text = L.F("Ordre actuel : {0} photo(s).", _current.Count);
        };
        Closed += (_, _) => _cts?.Cancel();
    }

    private void Fill(IReadOnlyList<long> ids) =>
        _list.ItemsSource = _main.LoadItems(ids).Select((item, i) => new Slot(i + 1, item)).ToList();

    public async Task ProposeAsync(bool useAi)
    {
        var instructions = _instructions.Text?.Trim() ?? string.Empty;
        if (useAi) _main.SaveExhibitionInstructions(instructions);
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        _ai.IsEnabled = _visual.IsEnabled = false;
        _info.Text = useAi ? L.F("Le modèle {0} cherche un ordre pour la série…", _main.Settings.Vision.Model) : L.T("Calcul des transitions visuelles…");
        try
        {
            var proposal = await _main.ProposeExhibitionOrderAsync(_series, useAi, instructions, cts.Token);
            _proposed = proposal.PhotoIds;
            Fill(proposal.PhotoIds);
            _explanation.Text = proposal.Explanation;
            _apply.IsEnabled = true;
            _info.Text = proposal.PhotoIds.SequenceEqual(_current)
                ? L.T("L'ordre proposé est celui de la série.")
                : L.T("Ordre proposé ci-dessous. Il n'est pas encore appliqué : « Appliquer cet ordre » le donne à la série.");
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or HttpRequestException or IOException or TaskCanceledException)
        {
            _info.Text = L.F("Erreur : {0}", ex.Message);
        }
        finally
        {
            _ai.IsEnabled = _visual.IsEnabled = true;
        }
    }

    private void Apply()
    {
        if (_proposed is null) return;
        _previous = _current;
        _main.ApplySeriesOrder(_series, _proposed);
        _current = _proposed;
        _apply.IsEnabled = false;
        _undo.IsVisible = true;
        _info.Text = L.T("Ordre appliqué à la série. Les exports suivent désormais cet ordre.");
    }
}
