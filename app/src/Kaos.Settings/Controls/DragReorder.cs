using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Kaos.Settings.Controls;

/// <summary>Told when a drag has moved an item of a list; the list's collection has already been moved.</summary>
public interface IReorderTarget
{
    void Reordered(object item, int from, int to);
}

/// <summary>An <see cref="IReorderTarget"/> from a delegate, for view models to expose.</summary>
public sealed class ReorderTarget(Action<object, int, int> reordered) : IReorderTarget
{
    public void Reordered(object item, int from, int to) => reordered(item, from, to);
}

/// <summary>
/// Drag to reorder a list by its grab handles. Set <see cref="TargetProperty"/> on the ListBox (its
/// ItemsSource must be an ObservableCollection) and <see cref="IsHandleProperty"/> on the handle in the
/// item template. A drag starts only from a handle, so pressing one doesn't select the row. The item
/// moves as it's dragged over the others; dropping tells the target, Esc or dropping outside puts it back.
/// </summary>
public static class DragReorder
{
    private const string Format = "Kaos.Settings.DragReorder";

    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(IReorderTarget), typeof(DragReorder), new PropertyMetadata(null, OnTargetChanged));

    public static readonly DependencyProperty IsHandleProperty = DependencyProperty.RegisterAttached(
        "IsHandle", typeof(bool), typeof(DragReorder), new PropertyMetadata(false, OnIsHandleChanged));

    public static IReorderTarget? GetTarget(DependencyObject d) => (IReorderTarget?)d.GetValue(TargetProperty);
    public static void SetTarget(DependencyObject d, IReorderTarget? value) => d.SetValue(TargetProperty, value);
    public static bool GetIsHandle(DependencyObject d) => (bool)d.GetValue(IsHandleProperty);
    public static void SetIsHandle(DependencyObject d, bool value) => d.SetValue(IsHandleProperty, value);

    // The handle pressed, and where
    private static FrameworkElement? _pressed;
    private static Point _pressedAt;

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list)
            return;
        list.DragOver -= OnDragOver;
        list.Drop -= OnDrop;
        list.AllowDrop = e.NewValue is not null;
        if (e.NewValue is not null)
        {
            list.DragOver += OnDragOver;
            list.Drop += OnDrop;
        }
    }

    private static void OnIsHandleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement handle)
            return;
        handle.PreviewMouseLeftButtonDown -= OnHandleDown;
        handle.PreviewMouseMove -= OnHandleMove;
        handle.PreviewMouseLeftButtonUp -= OnHandleUp;
        if (e.NewValue is true)
        {
            handle.Cursor = Cursors.SizeNS;
            if (handle is Border { Background: null } border)
                border.Background = Brushes.Transparent; // hit-testable across its whole area
            handle.PreviewMouseLeftButtonDown += OnHandleDown;
            handle.PreviewMouseMove += OnHandleMove;
            handle.PreviewMouseLeftButtonUp += OnHandleUp;
        }
    }

    private static void OnHandleDown(object sender, MouseButtonEventArgs e)
    {
        var handle = (FrameworkElement)sender;
        if (FindList(handle) is null)
            return;
        _pressed = handle;
        _pressedAt = e.GetPosition(null);
        handle.CaptureMouse();
        e.Handled = true; // the row isn't selected by pressing its handle
    }

    private static void OnHandleUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressed is { } handle)
            handle.ReleaseMouseCapture();
        _pressed = null;
    }

    private static void OnHandleMove(object sender, MouseEventArgs e)
    {
        if (_pressed is not { } handle || !ReferenceEquals(handle, sender) || e.LeftButton != MouseButtonState.Pressed)
            return;
        var moved = e.GetPosition(null) - _pressedAt;
        if (Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance && Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance)
            return;
        _pressed = null;
        handle.ReleaseMouseCapture();
        if (FindList(handle) is not { ItemsSource: IList items } list || GetTarget(list) is not { } target)
            return;
        var item = handle.DataContext;
        var from = items.IndexOf(item);
        if (from < 0)
            return;

        // Feedback while dragging: the row stays highlighted and dimmed in its new place, a copy of it
        // follows the pointer, and the pointer is the up/down arrow rather than the drag-and-drop one
        list.SelectedItem = item;
        var ghost = Ghost.Create(list, item);
        void Feedback(object _, GiveFeedbackEventArgs f) { f.UseDefaultCursors = false; Mouse.SetCursor(Cursors.SizeNS); f.Handled = true; }
        list.GiveFeedback += Feedback;
        var state = new DragState(list, item, ghost);
        void Continue(object _, QueryContinueDragEventArgs q)
        {
            if (q.EscapePressed)
                state.Cancelled = true;
            else
                FollowPointer(state);
        }
        list.QueryContinueDrag += Continue;
        SetDimmed(list, item, true);
        try
        {
            DragDrop.DoDragDrop(list, new DataObject(Format, state), DragDropEffects.Move);
        }
        finally
        {
            list.GiveFeedback -= Feedback;
            list.QueryContinueDrag -= Continue;
            ghost?.Remove();
            SetDimmed(list, item, false);
        }
        var now = items.IndexOf(item);
        if (now < 0)
            return;
        // Dropping anywhere keeps the place the list shows (also past its top or bottom); only Esc puts it back
        if (state.Cancelled)
            Move(items, now, from);
        else if (now != from)
            target.Reordered(item, from, now);
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(Format) is not DragState state || !ReferenceEquals(state.List, sender) || state.List.ItemsSource is not IList items)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Move;
        state.Ghost?.MoveTo(e.GetPosition(state.List).Y);
        SetDimmed(state.List, state.Item, true);
        if (RowAt(e.OriginalSource) is { DataContext: { } over } row && !Equals(over, state.Item))
        {
            int from = items.IndexOf(state.Item), to = items.IndexOf(over);
            // Only once the pointer is past the middle of the row it's over, in the direction of the move:
            // swapping at the row's edge put the pointer straight back over the other row, so it swapped back
            var y = e.GetPosition(row).Y;
            var pastMiddle = to > from ? y > row.ActualHeight / 2 : y < row.ActualHeight / 2;
            if (from >= 0 && to >= 0 && pastMiddle)
                Move(items, from, to);
        }
    }

    /// <summary>
    /// Called all through the drag, wherever the pointer is: the copy follows it (held inside the list), and near
    /// or past the list's top or bottom the list scrolls and the row moves to the first or last row in view.
    /// </summary>
    private static void FollowPointer(DragState state)
    {
        var list = state.List;
        if (!GetCursorPos(out var cursor) || PresentationSource.FromVisual(list) is null)
            return;
        var at = list.PointFromScreen(new Point(cursor.X, cursor.Y));
        state.Ghost?.MoveTo(at.Y);

        var edge = Math.Min(24, list.ActualHeight / 4);
        var direction = at.Y < edge ? -1 : at.Y > list.ActualHeight - edge ? 1 : 0;
        if (direction == 0 || Environment.TickCount64 - state.LastScroll < ScrollEveryMs)
            return;
        state.LastScroll = Environment.TickCount64;
        if (FindScrollViewer(list) is { } scroller)
        {
            if (direction < 0)
                scroller.LineUp();
            else
                scroller.LineDown();
            scroller.UpdateLayout();
        }
        // Outside the rows, DragOver doesn't run: move it to the edge row in view here
        if (at.Y < 0 || at.Y > list.ActualHeight)
        {
            var probe = new Point(list.ActualWidth / 2, direction < 0 ? 2 : list.ActualHeight - 2);
            if (list.InputHitTest(probe) is DependencyObject hit && RowAt(hit) is { DataContext: { } edgeItem } && !Equals(edgeItem, state.Item)
                && list.ItemsSource is IList items)
            {
                int from = items.IndexOf(state.Item), to = items.IndexOf(edgeItem);
                if (from >= 0 && to >= 0 && Math.Sign(to - from) == direction)
                    Move(items, from, to);
            }
        }
        SetDimmed(list, state.Item, true);
    }

    private const int ScrollEveryMs = 60;

    private static ScrollViewer? FindScrollViewer(DependencyObject d)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var child = VisualTreeHelper.GetChild(d, i);
            if (child is ScrollViewer viewer)
                return viewer;
            if (FindScrollViewer(child) is { } found)
                return found;
        }
        return null;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorPoint
    {
        public int X;
        public int Y;
    }

    // Reads where the pointer is (the drag holds the mouse, so WPF's own position isn't updated outside the list)
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out CursorPoint point);

    /// <summary>Hides the dragged row, leaving a gap where it will land, while the copy follows the pointer.</summary>
    private static void SetDimmed(ListBox list, object item, bool dimmed)
    {
        // The list builds a new row when it moves one, so this is applied again after every move
        list.UpdateLayout();
        if (list.ItemContainerGenerator.ContainerFromItem(item) is UIElement row)
            row.Opacity = dimmed ? 0 : 1;
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = e.Data.GetDataPresent(Format) ? DragDropEffects.Move : DragDropEffects.None;
    }

    /// <summary>ObservableCollection.Move, so the selection and the containers stay.</summary>
    private static void Move(IList items, int from, int to)
    {
        if (from == to)
            return;
        items.GetType().GetMethod("Move", [typeof(int), typeof(int)])?.Invoke(items, [from, to]);
    }

    private static ListBox? FindList(DependencyObject element)
    {
        for (var d = element; d is not null; d = Parent(d))
        {
            if (d is ListBox list && GetTarget(list) is not null)
                return list;
        }
        return null;
    }

    private static ListBoxItem? RowAt(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = Parent(d))
        {
            if (d is ListBoxItem item)
                return item;
        }
        return null;
    }

    private static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    private sealed class DragState(ListBox list, object item, Ghost? ghost)
    {
        public ListBox List { get; } = list;
        public object Item { get; } = item;
        public Ghost? Ghost { get; } = ghost;
        public bool Cancelled { get; set; }
        public long LastScroll { get; set; }
    }

    /// <summary>A translucent copy of the dragged row, drawn over the list at the pointer's height.</summary>
    private sealed class Ghost : Adorner
    {
        private readonly AdornerLayer _layer;
        private readonly Brush _brush;
        private readonly Size _size;
        private readonly double _grabOffset;
        private double? _y;

        private Ghost(ListBox list, AdornerLayer layer, FrameworkElement row, double grabOffset) : base(list)
        {
            _layer = layer;
            // A picture of the row taken now: the list replaces the row itself as it moves it
            var dpi = VisualTreeHelper.GetDpi(row);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                Math.Max(1, (int)Math.Ceiling(row.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(row.ActualHeight * dpi.DpiScaleY)),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            // Drawn through a brush at 0,0: rendering the row itself would place it at its offset in the list
            var drawing = new DrawingVisual();
            using (var dc = drawing.RenderOpen())
                dc.DrawRectangle(new VisualBrush(row) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                    null, new Rect(0, 0, row.ActualWidth, row.ActualHeight));
            bitmap.Render(drawing);
            bitmap.Freeze();
            _brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
            _size = new Size(row.ActualWidth, row.ActualHeight);
            _grabOffset = grabOffset;
            IsHitTestVisible = false;
        }

        public static Ghost? Create(ListBox list, object item)
        {
            if (list.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement row || AdornerLayer.GetAdornerLayer(list) is not { } layer)
                return null;
            var ghost = new Ghost(list, layer, row, Mouse.GetPosition(row).Y);
            layer.Add(ghost);
            ghost.MoveTo(Mouse.GetPosition(list).Y);
            return ghost;
        }

        public void MoveTo(double? y)
        {
            _y = y;
            InvalidateVisual();
        }

        public void Remove() => _layer.Remove(this);

        protected override void OnRender(DrawingContext dc)
        {
            if (_y is not { } y || AdornedElement is not FrameworkElement list)
                return;
            var top = Math.Clamp(y - _grabOffset, 0, Math.Max(0, list.ActualHeight - _size.Height));
            var x = (list.ActualWidth - _size.Width) / 2;
            var rect = new Rect(new Point(x, top), _size);
            var accent = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? SystemColors.HighlightBrush;
            dc.DrawRoundedRectangle(TryFindResource("SolidBackgroundFillColorTertiaryBrush") as Brush ?? Brushes.DimGray, new Pen(accent, 1.5), rect, 4, 4);
            dc.DrawRectangle(_brush, null, rect);
        }
    }
}
