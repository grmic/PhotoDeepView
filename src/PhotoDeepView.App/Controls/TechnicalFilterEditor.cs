using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.App.Controls;

/// <summary>
/// Critères techniques de la recherche avancée (2.6) : appareil, objectif, focale, ouverture, ISO, vitesse, dates,
/// orientation, format, visages et état du fichier. Sert au panneau de recherche et aux priorités de l'IA.
/// </summary>
public sealed class TechnicalFilterEditor : UserControl
{
    private readonly AutoCompleteBox _camera = new() { FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, PlaceholderText = L.T("ex. X-T5, Canon R5") };
    private readonly AutoCompleteBox _lens = new() { FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0, PlaceholderText = L.T("ex. 56mm, 24-70") };
    private readonly TextBox _focalMin = Small("mm"), _focalMax = Small("mm");
    private readonly TextBox _apMin = Small("f/"), _apMax = Small("f/");
    private readonly TextBox _isoMin = Small("ISO"), _isoMax = Small("ISO");
    private readonly TextBox _shutterMin = Small("1/1000"), _shutterMax = Small("1/30");
    private readonly TextBox _dateFrom = new() { PlaceholderText = L.T("2026 ou 2026-05-01"), Width = 170, HorizontalAlignment = HorizontalAlignment.Left }, _dateTo = new() { PlaceholderText = L.T("2026-12-31"), Width = 170, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly ComboBox _orientation = new() { MinWidth = 160 };
    private readonly ComboBox _ratio = new() { MinWidth = 160 };
    private readonly ComboBox _faces = new() { MinWidth = 160 };
    private readonly ComboBox _state = new() { MinWidth = 160 };

    private static TextBox Small(string watermark) => new() { PlaceholderText = watermark, Width = 92 };

    public TechnicalFilterEditor(bool showFileState = true)
    {
        _orientation.ItemsSource = new[] { L.T("Peu importe"), L.T("Horizontale"), L.T("Verticale"), L.T("Carrée") };
        _ratio.ItemsSource = new[] { L.T("Peu importe") }.Concat(TechnicalFilter.Ratios.Select(r => r.Key == "pano" ? L.T("Panoramique (2:1 et plus)") : r.Key)).ToList();
        _faces.ItemsSource = new[] { L.T("Peu importe"), L.T("Avec visages"), L.T("Sans visage"), L.T("Avec une personne nommée") };
        _state.ItemsSource = new[] { L.T("Tous") }.Concat(FileStates.All.Select(FileStates.Label)).ToList();
        foreach (var combo in (ComboBox[])[_orientation, _ratio, _faces, _state]) combo.SelectedIndex = 0;

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*"),
            ColumnSpacing = 8,
            RowSpacing = 6,
        };
        var row = 0;
        void Line(string label, Control a, string? label2 = null, Control? b = null)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(l, row);
            Grid.SetRow(a, row);
            Grid.SetColumn(a, 1);
            grid.Children.Add(l);
            grid.Children.Add(a);
            if (label2 is not null && b is not null)
            {
                var l2 = new TextBlock { Text = label2, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(l2, row);
                Grid.SetColumn(l2, 2);
                Grid.SetRow(b, row);
                Grid.SetColumn(b, 3);
                grid.Children.Add(l2);
                grid.Children.Add(b);
            }
            else
            {
                Grid.SetColumnSpan(a, 3);
            }
            row++;
        }
        static Control Pair(Control a, Control b) => new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { a, new TextBlock { Text = "–", VerticalAlignment = VerticalAlignment.Center }, b },
        };
        Line(L.T("Appareil"), _camera);
        Line(L.T("Objectif"), _lens);
        Line(L.T("Focale (mm)"), Pair(_focalMin, _focalMax), L.T("Ouverture (f/)"), Pair(_apMin, _apMax));
        Line(L.T("ISO"), Pair(_isoMin, _isoMax), L.T("Vitesse"), Pair(_shutterMin, _shutterMax));
        Line(L.T("Prise de vue du"), _dateFrom, L.T("au"), _dateTo);
        Line(L.T("Orientation"), _orientation, L.T("Format"), _ratio);
        if (showFileState) Line(L.T("Visages"), _faces, L.T("Fichier"), _state);
        else Line(L.T("Visages"), _faces);
        Content = grid;
    }

    /// <summary>Choix proposés pour l'appareil et l'objectif (ceux de la base).</summary>
    public void SetChoices(IReadOnlyList<string> cameras, IReadOnlyList<string> lenses)
    {
        _camera.ItemsSource = cameras;
        _lens.ItemsSource = lenses;
    }

    public void Load(TechnicalFilter? filter)
    {
        var f = filter ?? TechnicalFilter.None;
        static string N(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? string.Empty;
        _camera.Text = f.Camera ?? string.Empty;
        _lens.Text = f.Lens ?? string.Empty;
        _focalMin.Text = N(f.FocalMin);
        _focalMax.Text = N(f.FocalMax);
        _apMin.Text = N(f.ApertureMin);
        _apMax.Text = N(f.ApertureMax);
        _isoMin.Text = f.IsoMin?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _isoMax.Text = f.IsoMax?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _shutterMin.Text = f.ShutterMin is { } smin ? TechnicalInfo.FormatSeconds(smin).Replace(" s", string.Empty, StringComparison.Ordinal) : string.Empty;
        _shutterMax.Text = f.ShutterMax is { } smax ? TechnicalInfo.FormatSeconds(smax).Replace(" s", string.Empty, StringComparison.Ordinal) : string.Empty;
        _dateFrom.Text = f.DateFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        _dateTo.Text = f.DateTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        _orientation.SelectedIndex = (int)f.Orientation;
        _ratio.SelectedIndex = f.Ratio is { } r ? Math.Max(0, TechnicalFilter.Ratios.ToList().FindIndex(x => x.Key == r) + 1) : 0;
        _faces.SelectedIndex = f.Faces switch { FacePresence.With => 1, FacePresence.Without => 2, FacePresence.Named => 3, _ => 0 };
        _state.SelectedIndex = f.FileState is { } s ? FileStates.All.ToList().IndexOf(s) + 1 : 0;
    }

    public void Clear() => Load(null);

    private static double? D(string? text) =>
        double.TryParse((text ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static int? I(string? text) => D(text) is { } v ? (int)Math.Round(v) : null;

    /// <summary>Date saisie : « 2026 » (début ou fin d'année), « 2026-05 » ou « 2026-05-01 ».</summary>
    private static DateOnly? Date(string? text, bool end)
    {
        var t = (text ?? string.Empty).Trim();
        if (t.Length == 4 && int.TryParse(t, out var y) && y is > 1800 and < 3000) return end ? new DateOnly(y, 12, 31) : new DateOnly(y, 1, 1);
        if (t.Length == 7 && DateOnly.TryParseExact(t + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m))
        {
            return end ? m.AddMonths(1).AddDays(-1) : m;
        }
        if (DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return DateOnly.TryParse(t, CultureInfo.CurrentCulture, DateTimeStyles.None, out var local) ? local : null;
    }

    public TechnicalFilter Read() => new()
    {
        Camera = string.IsNullOrWhiteSpace(_camera.Text) ? null : _camera.Text.Trim(),
        Lens = string.IsNullOrWhiteSpace(_lens.Text) ? null : _lens.Text.Trim(),
        FocalMin = D(_focalMin.Text),
        FocalMax = D(_focalMax.Text),
        ApertureMin = D(_apMin.Text),
        ApertureMax = D(_apMax.Text),
        IsoMin = I(_isoMin.Text),
        IsoMax = I(_isoMax.Text),
        // « 1/1000 » ou « 2 » : vitesse la plus rapide (Min) et la plus lente (Max).
        ShutterMin = TechnicalInfo.Seconds(_shutterMin.Text),
        ShutterMax = TechnicalInfo.Seconds(_shutterMax.Text),
        DateFrom = Date(_dateFrom.Text, end: false),
        DateTo = Date(_dateTo.Text, end: true),
        Orientation = (PhotoOrientation)Math.Max(0, _orientation.SelectedIndex),
        Ratio = _ratio.SelectedIndex > 0 ? TechnicalFilter.Ratios[_ratio.SelectedIndex - 1].Key : null,
        Faces = _faces.SelectedIndex switch { 1 => FacePresence.With, 2 => FacePresence.Without, 3 => FacePresence.Named, _ => FacePresence.Any },
        FileState = _state.SelectedIndex > 0 ? FileStates.All[_state.SelectedIndex - 1] : null,
    };
}
