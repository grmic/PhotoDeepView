using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace PhotoDeepView.App.Controls;

/// <summary>
/// Grille virtualisée pour la liste des photos : cases de taille identique, rangées de gauche à droite.
/// Seules les cases visibles (plus une rangée de marge de chaque côté) existent, comme dans la liste :
/// des milliers de photos défilent sans créer des milliers de contrôles. Sélection, clavier et menus de la ListBox inchangés.
/// </summary>
public sealed class VirtualizingWrapPanel : VirtualizingPanel
{
    public static readonly StyledProperty<double> ItemWidthProperty =
        AvaloniaProperty.Register<VirtualizingWrapPanel, double>(nameof(ItemWidth), 180);

    public static readonly StyledProperty<double> ItemHeightProperty =
        AvaloniaProperty.Register<VirtualizingWrapPanel, double>(nameof(ItemHeight), 210);

    static VirtualizingWrapPanel()
    {
        AffectsMeasure<VirtualizingWrapPanel>(ItemWidthProperty, ItemHeightProperty);
    }

    private readonly Dictionary<int, Control> _realized = [];
    private Rect _viewport;

    public VirtualizingWrapPanel()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            if (e.EffectiveViewport == _viewport) return;
            _viewport = e.EffectiveViewport;
            InvalidateMeasure();
        };
    }

    public double ItemWidth
    {
        get => GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    private int _columns = 1;

    private static int Columns(double width, double itemWidth) =>
        double.IsFinite(width) && itemWidth > 0 ? Math.Max(1, (int)(width / itemWidth)) : 1;

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = Items.Count;
        _columns = Columns(availableSize.Width, ItemWidth);
        var rows = (count + _columns - 1) / _columns;

        var (first, last) = VisibleRange(count);
        foreach (var index in _realized.Keys.Where(i => i < first || i > last).ToList()) Recycle(index);
        for (var i = first; i <= last && i < count; i++) Realize(i);
        foreach (var child in _realized.Values) child.Measure(new Size(ItemWidth, ItemHeight));

        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : _columns * ItemWidth;
        return new Size(width, rows * ItemHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, child) in _realized) child.Arrange(Slot(index));
        return finalSize;
    }

    private Rect Slot(int index) =>
        new(index % _columns * ItemWidth, index / _columns * ItemHeight, ItemWidth, ItemHeight);

    /// <summary>Cases à créer : les rangées visibles, plus une rangée au-dessus et en dessous.</summary>
    private (int First, int Last) VisibleRange(int count)
    {
        if (count == 0 || ItemHeight <= 0) return (0, -1);
        // Avant le premier affichage, la zone visible est inconnue : on prépare de quoi remplir un écran.
        var top = _viewport.Height > 0 ? _viewport.Top : 0;
        var height = _viewport.Height > 0 ? _viewport.Height : 1200;
        var firstRow = Math.Max(0, (int)(top / ItemHeight) - 1);
        var lastRow = (int)((top + height) / ItemHeight) + 1;
        return (Math.Min(count - 1, firstRow * _columns), Math.Min(count - 1, (lastRow + 1) * _columns - 1));
    }

    private Control Realize(int index)
    {
        if (_realized.TryGetValue(index, out var existing)) return existing;
        var item = Items[index];
        var generator = ItemContainerGenerator!;
        Control container;
        if (generator.NeedsContainer(item, index, out var recycleKey))
        {
            container = generator.CreateContainer(item, index, recycleKey);
        }
        else
        {
            container = (Control)item!;
        }
        _realized[index] = container;
        AddInternalChild(container);
        generator.PrepareItemContainer(container, item, index);
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    private void Recycle(int index)
    {
        if (!_realized.Remove(index, out var container)) return;
        ItemContainerGenerator!.ClearItemContainer(container);
        RemoveInternalChild(container);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);
        // Nouvelle recherche, photo remplacée… : tout est recréé à la prochaine mesure (seules les cases visibles).
        foreach (var index in _realized.Keys.ToList()) Recycle(index);
        InvalidateMeasure();
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count) return null;
        var container = Realize(index);
        container.Measure(new Size(ItemWidth, ItemHeight));
        container.Arrange(Slot(index));
        container.BringIntoView();
        return container;
    }

    protected override Control? ContainerFromIndex(int index) => _realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, child) in _realized)
        {
            if (ReferenceEquals(child, container)) return index;
        }
        return -1;
    }

    protected override IEnumerable<Control>? GetRealizedContainers() => _realized.Values;

    /// <summary>Flèches du clavier dans la grille : gauche/droite d'une case, haut/bas d'une rangée.</summary>
    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        var count = Items.Count;
        if (count == 0) return null;
        var current = from is Control c ? IndexFromContainer(c) : -1;
        var target = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => count - 1,
            NavigationDirection.Left or NavigationDirection.Previous => current - 1,
            NavigationDirection.Right or NavigationDirection.Next => current + 1,
            NavigationDirection.Up => current - _columns,
            NavigationDirection.Down => current + _columns,
            NavigationDirection.PageUp => current - _columns * Math.Max(1, (int)(_viewport.Height / ItemHeight)),
            NavigationDirection.PageDown => current + _columns * Math.Max(1, (int)(_viewport.Height / ItemHeight)),
            _ => current,
        };
        if (current < 0) target = 0;
        target = Math.Clamp(target, 0, count - 1);
        return ScrollIntoView(target);
    }
}
