using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace LolWpfApp;

/// <summary>
/// Zmiana kolejności championów przeciąganiem. Chwycony wiersz leci za myszką na warstwie nad oknem,
/// a pozostałe rozsuwają się i pokazują miejsce, w które trafi.
/// </summary>
public sealed class ListReorder(Canvas layer, DataTemplate ghostTemplate, Action changed)
{
    private static readonly Duration SlideTime = TimeSpan.FromMilliseconds(140);

    private ListBox? _list;
    private ChampionInfo? _item;
    private Point _start;   // miejsce chwycenia względem listy
    private Point _grab;    // miejsce chwycenia względem wiersza
    private int _originalIndex;
    private ContentControl? _ghost;

    public void Attach(ListBox list)
    {
        list.PreviewMouseLeftButtonDown += OnMouseDown;
        list.PreviewMouseMove += OnMouseMove;
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (_ghost != null) e.Handled = true;
            Finish(cancel: false);
        };
        list.LostMouseCapture += (_, _) => Finish(cancel: false);
    }

    /// <summary>Esc podczas przeciągania przywraca poprzednią kolejność.</summary>
    public bool Cancel()
    {
        if (_ghost == null) return false;
        Finish(cancel: true);
        return true;
    }

    private static ObservableCollection<ChampionInfo> Items(ListBox list) => (ObservableCollection<ChampionInfo>)list.ItemsSource;

    private static ListBoxItem? Row(ListBox list, object item) =>
        list.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        var source = (DependencyObject)e.OriginalSource;
        if (FindParent<ButtonBase>(source, list) != null || FindParent<ScrollBar>(source, list) != null) return;
        if (ItemsControl.ContainerFromElement(list, source) is not ListBoxItem { DataContext: ChampionInfo item } row) return;

        _list = list;
        _item = item;
        _start = e.GetPosition(list);
        _grab = e.GetPosition(row);
        _originalIndex = Items(list).IndexOf(item);
        e.Handled = true; // bez zaznaczania i własnego przechwytywania myszy przez ListBox
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_list == null || _item == null || sender != _list) return;
        if (e.LeftButton != MouseButtonState.Pressed) { Finish(cancel: false); return; }

        var position = e.GetPosition(_list);
        if (_ghost == null)
        {
            if (Math.Abs(position.X - _start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(position.Y - _start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            BeginDrag();
        }

        var onLayer = e.GetPosition(layer);
        Canvas.SetLeft(_ghost!, onLayer.X - _grab.X);
        Canvas.SetTop(_ghost!, onLayer.Y - _grab.Y);
        ScrollNearEdge(position.Y);
        MoveTo(position.Y);
    }

    private void BeginDrag()
    {
        var row = Row(_list!, _item!)!;
        _ghost = new ContentControl
        {
            Content = _item,
            ContentTemplate = ghostTemplate,
            Width = row.ActualWidth,
            Height = row.ActualHeight,
        };
        layer.Children.Add(_ghost);
        row.Opacity = 0;
        if (!Mouse.Capture(_list)) Finish(cancel: true);
        Mouse.OverrideCursor = Cursors.SizeAll;
    }

    private void ScrollNearEdge(double y)
    {
        if (FindChild<ScrollViewer>(_list!) is not { ScrollableHeight: > 0 } scroll) return;
        if (y < 12) scroll.LineUp();
        else if (y > _list!.ActualHeight - 12) scroll.LineDown();
    }

    private void MoveTo(double mouseY)
    {
        var list = _list!;
        var items = Items(list);
        var row = Row(list, _item!);
        if (row == null || row.ActualHeight <= 0) return;

        int from = items.IndexOf(_item!);
        double top = row.TranslatePoint(new Point(), list).Y; // przeciągany wiersz nie jest animowany
        int to = Math.Clamp(from + (int)Math.Floor((mouseY - top) / row.ActualHeight), 0, items.Count - 1);
        if (to == from) return;

        // Zapamiętaj, gdzie wiersze są teraz widoczne, i przesuń je płynnie na nowe miejsca
        var before = items.ToDictionary(i => i, i => Row(list, i)?.TranslatePoint(new Point(), list).Y);
        items.Move(from, to);
        list.UpdateLayout();
        foreach (var item in items)
        {
            if (Row(list, item) is not { } moved) continue;
            moved.Opacity = item == _item ? 0 : 1;
            moved.RenderTransform = null;
            if (item == _item || before[item] is not { } oldY) continue;

            double delta = oldY - moved.TranslatePoint(new Point(), list).Y;
            if (Math.Abs(delta) < 0.5) continue;
            var transform = new TranslateTransform();
            moved.RenderTransform = transform;
            transform.BeginAnimation(TranslateTransform.YProperty, Slide(delta, 0));
        }
    }

    private void Finish(bool cancel)
    {
        var (list, item, ghost) = (_list, _item, _ghost);
        (_list, _item, _ghost) = (null, null, null); // przed zwolnieniem myszy, które wywoła Finish ponownie
        if (list == null || item == null || ghost == null) return;

        Mouse.OverrideCursor = null;
        list.ReleaseMouseCapture();

        var items = Items(list);
        int index = items.IndexOf(item);
        if (cancel && index != _originalIndex)
        {
            items.Move(index, _originalIndex);
            list.UpdateLayout();
        }

        // Dolot na docelowe miejsce
        if (Row(list, item) is { } row)
        {
            row.Opacity = 0;
            var target = row.TranslatePoint(new Point(), layer);
            var landing = Slide(Canvas.GetTop(ghost), target.Y);
            landing.Completed += (_, _) =>
            {
                layer.Children.Remove(ghost);
                // Wiersz mógł w tym czasie dostać nowy kontener
                if (item != _item && Row(list, item) is { } landed) landed.Opacity = 1;
            };
            ghost.BeginAnimation(Canvas.LeftProperty, Slide(Canvas.GetLeft(ghost), target.X));
            ghost.BeginAnimation(Canvas.TopProperty, landing);
        }
        else layer.Children.Remove(ghost);

        if (items.IndexOf(item) != _originalIndex) changed();
    }

    private static DoubleAnimation Slide(double from, double to) => new(from, to, SlideTime)
    {
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
    };

    private static T? FindParent<T>(DependencyObject? child, DependencyObject limit) where T : class
    {
        while (child is Visual && child != limit)
        {
            if (child is T match) return match;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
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
