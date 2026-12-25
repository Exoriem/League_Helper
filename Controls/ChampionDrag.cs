using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace LolWpfApp;

/// <summary>
/// Przeciąganie championów między listami draftu. Chwycony element leci za myszką na warstwie nad oknem,
/// a lista pod nim rozsuwa się i pokazuje miejsce, w które trafi. Alt kopiuje zamiast przenosić.
/// Puszczenie poza listami, Esc albo champion już obecny na liście docelowej przywraca stan sprzed przeciągania.
/// </summary>
public sealed class ChampionDrag(Canvas layer, DataTemplate ghostTemplate, Action changed)
{
    private const double DefaultRowHeight = 30;
    private const double ZoneMargin = 7; // łapie też odstępy między listami

    private readonly List<ListBox> _lists = [];

    private FrameworkElement? _source; // element, który przechwytuje mysz: lista albo wybrany champion obok wyszukiwarki
    private ListBox? _home;            // lista, z której wzięto championa (null = spoza list)
    private ListBox? _target;          // lista, na której jest teraz podgląd miejsca
    private ListBox? _blocked;         // lista pod myszką, na której ten champion już jest
    private ChampionInfo? _item;
    private Point _start, _grab;       // miejsce chwycenia względem źródła i względem przeciąganego elementu
    private int _homeIndex;
    private ContentControl? _ghost;

    public void AttachList(ListBox list)
    {
        _lists.Add(list);
        Attach(list, e =>
        {
            var origin = (DependencyObject)e.OriginalSource;
            if (HasParent<ButtonBase>(origin, list) || HasParent<ScrollBar>(origin, list)) return null;
            return ItemsControl.ContainerFromElement(list, origin) is ListBoxItem { DataContext: ChampionInfo item } row ? (item, row) : null;
        });
    }

    /// <summary>Element spoza list, z którego champion jest tylko kopiowany.</summary>
    public void AttachSource(FrameworkElement source) =>
        Attach(source, _ => source.DataContext is ChampionInfo item ? (item, source) : null);

    private void Attach(FrameworkElement source, Func<MouseButtonEventArgs, (ChampionInfo, FrameworkElement)?> find)
    {
        source.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (_ghost != null || find(e) is not var (item, element)) return;
            (_source, _item, _home) = (source, item, source as ListBox);
            _homeIndex = _home == null ? -1 : Items(_home).IndexOf(item);
            _start = e.GetPosition(source);
            _grab = e.GetPosition(element);
            Mouse.Capture(source); // od razu, bo szybki ruch wyprowadza kursor poza listę przed pierwszym zdarzeniem
            e.Handled = true; // bez zaznaczania i własnego przechwytywania myszy przez ListBox
        };
        source.PreviewMouseMove += (_, e) =>
        {
            if (_source != source) return;
            if (e.LeftButton != MouseButtonState.Pressed) { Finish(cancel: true); return; }
            var moved = e.GetPosition(source) - _start;
            if (_ghost == null && Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                               && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            if (_ghost == null) BeginDrag();
            Update();
        };
        source.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_source != source) return;
            if (_ghost != null) e.Handled = true;
            Finish(cancel: false);
        };
        source.LostMouseCapture += (_, _) => { if (_source == source) Finish(cancel: true); };
    }

    /// <summary>Esc przerywa przeciąganie, a Alt w jego trakcie przełącza kopiowanie. Zwraca true, gdy klawisz obsłużono.</summary>
    public bool HandleKey(Key key)
    {
        if (_ghost == null) return false;
        if (key == Key.Escape) Finish(cancel: true);
        else if (key is Key.LeftAlt or Key.RightAlt) Update();
        return true;
    }

    /// <summary>Mryga elementem, który już jest na liście.</summary>
    public void Flash(ObservableCollection<ChampionInfo> items, ChampionInfo item)
    {
        if (_lists.FirstOrDefault(l => l.ItemsSource == items) is not { } list) return;
        list.ScrollIntoView(item);
        list.UpdateLayout();
        if (Row(list, item) is not { } row) return;

        var position = row.TranslatePoint(new Point(), layer);
        var highlight = new Rectangle
        {
            Width = row.ActualWidth,
            Height = row.ActualHeight,
            RadiusX = 4,
            RadiusY = 4,
            Fill = (Brush)layer.FindResource("GoldTintBrush"),
            Stroke = (Brush)layer.FindResource("GoldBrush"),
            StrokeThickness = 1.5,
        };
        Canvas.SetLeft(highlight, position.X);
        Canvas.SetTop(highlight, position.Y);
        layer.Children.Add(highlight);

        var blink = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250))
        {
            AutoReverse = true,
            RepeatBehavior = new RepeatBehavior(2),
        };
        blink.Completed += (_, _) => layer.Children.Remove(highlight);
        highlight.BeginAnimation(UIElement.OpacityProperty, blink);
    }

    private static ObservableCollection<ChampionInfo> Items(ListBox list) => (ObservableCollection<ChampionInfo>)list.ItemsSource;

    private static ListBoxItem? Row(ListBox list, object item) =>
        list.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;

    private void BeginDrag()
    {
        var row = _home == null ? null : Row(_home, _item!);
        _ghost = new ContentControl
        {
            Content = _item,
            ContentTemplate = ghostTemplate,
            Height = row?.ActualHeight ?? DefaultRowHeight,
            Width = row?.ActualWidth ?? _source!.ActualWidth,
        };
        layer.Children.Add(_ghost);
        _target = _home;
    }

    /// <summary>Dopasowuje podgląd do położenia myszy i klawisza Alt.</summary>
    private void Update()
    {
        var mouse = Mouse.GetPosition(layer);
        Canvas.SetLeft(_ghost!, mouse.X - _grab.X);
        Canvas.SetTop(_ghost!, mouse.Y - _grab.Y);

        var hovered = _lists.FirstOrDefault(IsMouseOverZone);
        bool copy = (Keyboard.Modifiers & ModifierKeys.Alt) != 0 && _home != null && hovered != _home;
        _blocked = hovered != null && hovered != _home && hovered != _target && Items(hovered).Contains(_item!) ? hovered : null;
        var target = _blocked == null ? hovered : null;

        if (target != null) ScrollNearEdge(target);
        Place(target, target == null ? -1 : IndexUnderMouse(target), copy);

        // Szablon elementu pokazuje "+" przy kopiowaniu i czerwoną ramkę, gdy champion już tam jest
        _ghost!.Tag = _blocked != null ? "Blocked" : copy ? "Copy" : null;
        Mouse.OverrideCursor = _blocked != null ? Cursors.No : Cursors.SizeAll;
    }

    /// <summary>Strefa upuszczenia to cała sekcja razem z nagłówkiem, a nie tylko sama lista.</summary>
    private static bool IsMouseOverZone(ListBox list)
    {
        if (!list.IsVisible || VisualTreeHelper.GetParent(list) is not FrameworkElement zone) return false;
        var bounds = new Rect(zone.RenderSize);
        bounds.Inflate(ZoneMargin, ZoneMargin);
        return bounds.Contains(Mouse.GetPosition(zone));
    }

    private int IndexUnderMouse(ListBox list)
    {
        var items = Items(list);
        int count = items.Contains(_item!) ? items.Count - 1 : items.Count; // miejsca poza przeciąganym
        for (int i = 0; i < items.Count; i++)
        {
            // Pierwszy istniejący wiersz wystarczy, bo wszystkie mają równą wysokość
            if (Row(list, items[i]) is not { ActualHeight: > 0 } row) continue;
            double top = LayoutTop(row, list) - i * row.ActualHeight;
            return Math.Clamp((int)Math.Floor((Mouse.GetPosition(list).Y - top) / row.ActualHeight), 0, count);
        }
        return 0;
    }

    /// <summary>Docelowe położenie wiersza, bez trwającej animacji przesuwania.</summary>
    private static double LayoutTop(ListBoxItem row, ListBox list) =>
        row.TranslatePoint(new Point(), list).Y - ((row.RenderTransform as TranslateTransform)?.Y ?? 0);

    private static void ScrollNearEdge(ListBox list)
    {
        if (FindChild<ScrollViewer>(list) is not { ScrollableHeight: > 0 } scroll) return;
        double y = Mouse.GetPosition(list).Y;
        if (y < 12) scroll.LineUp();
        else if (y > list.ActualHeight - 12) scroll.LineDown();
    }

    /// <summary>Ustawia championa na liście target (null = tylko tam, skąd go wzięto).</summary>
    private void Place(ListBox? target, int index, bool copy)
    {
        var affected = new[] { _home, _target, target }.OfType<ListBox>().Distinct().ToList();
        var before = affected.ToDictionary(l => l, l => Items(l).ToDictionary(i => i, i => Row(l, i)?.TranslatePoint(new Point(), l).Y));

        bool changedNow = false;
        if (_target != null && _target != _home && _target != target)
            changedNow |= Items(_target).Remove(_item!);
        if (_home != null)
            changedNow |= target == _home ? Put(_home, index)
                : target == null || copy ? Put(_home, _homeIndex)
                : Items(_home).Remove(_item!);
        if (target != null && target != _home) changedNow |= Put(target, index);
        _target = target;

        if (changedNow)
            foreach (var list in affected)
            {
                list.UpdateLayout();
                SlideRows(list, before[list]);
            }

        // Miejsce, w które trafi element, jest puste; oryginał widać tylko przy kopiowaniu
        foreach (var list in affected)
            if (Row(list, _item!) is { } row)
                row.Opacity = list == target || !copy ? 0 : 1;
    }

    private bool Put(ListBox list, int index)
    {
        var items = Items(list);
        int current = items.IndexOf(_item!);
        if (current == index) return false;
        if (current < 0) items.Insert(Math.Min(index, items.Count), _item!);
        else items.Move(current, index);
        return true;
    }

    /// <summary>Płynnie przesuwa wiersze ze starych miejsc na nowe.</summary>
    private void SlideRows(ListBox list, Dictionary<ChampionInfo, double?> before)
    {
        foreach (var item in Items(list))
        {
            if (Row(list, item) is not { } row) continue;
            row.RenderTransform = null;
            row.Opacity = 1;
            if (item == _item || before.GetValueOrDefault(item) is not { } oldY) continue;

            double delta = oldY - row.TranslatePoint(new Point(), list).Y;
            if (Math.Abs(delta) < 0.5) continue;
            var transform = new TranslateTransform();
            row.RenderTransform = transform;
            transform.BeginAnimation(TranslateTransform.YProperty, Slide(delta, 0));
        }
    }

    private void Finish(bool cancel)
    {
        var (source, item, ghost, home, homeIndex, blocked) = (_source, _item, _ghost, _home, _homeIndex, _blocked);
        if (ghost == null)
        {
            _source = null;
            source?.ReleaseMouseCapture();
            return;
        }

        if (cancel) Place(null, -1, copy: false);
        var target = _target;
        (_source, _ghost, _target, _blocked) = (null, null, null, null); // przed zwolnieniem myszy, które wywoła Finish ponownie
        Mouse.OverrideCursor = null;
        source!.ReleaseMouseCapture();

        // Dolot na docelowe miejsce
        var list = target ?? home;
        FrameworkElement? place = list == null ? source : Row(list, item!);
        if (place == null) layer.Children.Remove(ghost);
        else
        {
            var point = place.TranslatePoint(new Point(), layer);
            var landing = Slide(Canvas.GetTop(ghost), point.Y);
            landing.Completed += (_, _) =>
            {
                layer.Children.Remove(ghost);
                // Wiersz mógł w tym czasie dostać nowy kontener albo zostać chwycony ponownie
                if (list != null && (_ghost == null || _item != item) && Row(list, item!) is { } landed) landed.Opacity = 1;
            };
            ghost.BeginAnimation(Canvas.LeftProperty, Slide(Canvas.GetLeft(ghost), point.X));
            ghost.BeginAnimation(Canvas.TopProperty, landing);
        }

        if (blocked != null && !cancel) Flash(Items(blocked), item!);
        if (target != null && (target != home || Items(target).IndexOf(item!) != homeIndex)) changed();
    }

    private static DoubleAnimation Slide(double from, double to) => new(from, to, TimeSpan.FromMilliseconds(140))
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
    };

    private static bool HasParent<T>(DependencyObject? child, DependencyObject limit)
    {
        for (; child is Visual && child != limit; child = VisualTreeHelper.GetParent(child))
            if (child is T) return true;
        return false;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : class
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as T ?? FindChild<T>(child)) is { } match) return match;
        }
        return null;
    }
}
