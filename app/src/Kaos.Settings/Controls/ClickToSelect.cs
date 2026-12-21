using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kaos.Settings.Controls;

/// <summary>
/// Single-selection lists select only the row that was clicked. WPF's ListBox otherwise keeps the mouse
/// after a click and selects each row the mouse enters while the button is held, which on the Profiles page
/// loads every profile on the way.
/// </summary>
public static class ClickToSelect
{
    private static bool _registered;

    /// <summary>Applies to every ListBox in the app; call once at startup.</summary>
    public static void Register()
    {
        if (_registered)
            return;
        _registered = true;
        // Also for handled presses: the row handles the press (selecting itself) before it reaches the list
        EventManager.RegisterClassHandler(typeof(ListBox), UIElement.MouseLeftButtonDownEvent, new MouseButtonEventHandler(OnMouseDown), handledEventsToo: true);
        // Runs before the row's own mouse-enter handling (a class handler of the derived type), so marking it
        // handled keeps the row from selecting itself while the button is held
        EventManager.RegisterClassHandler(typeof(ListBoxItem), UIElement.MouseEnterEvent, new MouseEventHandler(OnItemMouseEnter));
        EventManager.RegisterClassHandler(typeof(ListBox), UIElement.MouseMoveEvent, new MouseEventHandler(OnListMouseMove));
    }

    private static void OnItemMouseEnter(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && ItemsControl.ItemsControlFromItemContainer((DependencyObject)sender) is ListBox { SelectionMode: SelectionMode.Single })
            e.Handled = true;
    }

    // The list's own move handling also selects under the cursor while it holds the mouse
    private static void OnListMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is ListBox { SelectionMode: SelectionMode.Single } list && e.LeftButton == MouseButtonState.Pressed && list.IsMouseCaptured)
            e.Handled = true;
    }

    // The row has been selected and the list has captured the mouse; letting go of the capture ends the drag
    // selection before it starts (drag handles capture the mouse themselves, so reordering is untouched)
    private static void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBox { SelectionMode: SelectionMode.Single } list && list.IsMouseCaptured)
            list.ReleaseMouseCapture();
    }
}
