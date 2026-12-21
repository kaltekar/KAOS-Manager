using Kaos.Core.Settings;
using Kaos.Engine.Native;
using Kaos.Engine.Windows;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Thumbnails;

/// <summary>
/// One thumbnail: a window showing a live DWM preview of an EVE client, plus the click-through overlay
/// above it that draws the border and name label. Everything runs on the main thread.
/// </summary>
/// <remarks>
/// The view only draws and moves. Mouse gestures are handled by <see cref="ThumbnailInteraction"/>, which
/// has to be attached to every view; without it the thumbnail ignores the mouse.
/// </remarks>
internal sealed class ThumbnailView : NativeWindow
{
    private readonly OverlayWindow _overlay;
    private nint _thumbnail;          // the DWM thumbnail registration, 0 when it couldn't be made
    private nint _background;         // GDI brush for the background color
    private PixelRect _rect;
    private ThumbnailAppearance _appearance;
    private OverlayContent _content;
    private uint _overlayDpi;
    private bool _previewVisible;
    private bool _disposed;

    // Set by SetRects between planning and applying a move
    private uint _pendingFlags;

    public ThumbnailView(nint sourceHwnd, PixelRect rect, ThumbnailAppearance appearance, bool previewVisible)
    {
        Source = sourceHwnd;
        _rect = Normalize(rect);
        _appearance = appearance;
        _content = OverlayContent.From(appearance);
        _previewVisible = previewVisible;

        // No activation, no taskbar button, and layered so the whole window (preview included) can be made see-through
        var ex = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED | (appearance.AlwaysOnTop ? WS_EX_TOPMOST : 0);
        Create("KaosThumbnail", ex, WS_POPUP, _rect.X, _rect.Y, _rect.W, _rect.H, 0,
            appearance.Label.Length > 0 ? appearance.Label : null);
        try
        {
            SetLayeredWindowAttributes(Hwnd, 0, appearance.Opacity, LWA_ALPHA);
            _background = CreateSolidBrush(appearance.Background.ColorRef);

            if (DwmRegisterThumbnail(Hwnd, sourceHwnd, out _thumbnail) is var hr and not 0)
            {
                // The client may have closed already. The view still works, it just shows the background.
                Log.Warn($"DwmRegisterThumbnail failed for window 0x{sourceHwnd:X}: 0x{hr:X8}");
                _thumbnail = 0;
            }
            UpdateThumbnail();

            _overlay = new OverlayWindow(Hwnd, appearance.AlwaysOnTop, _rect);
            RenderOverlay();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The EVE client's window this thumbnail shows.</summary>
    public nint Source { get; }

    public PixelRect Rect => _rect;

    /// <summary>Whether the thumbnail is on screen (<see cref="Show"/> was called and <see cref="Hide"/> wasn't since).</summary>
    public bool IsShown { get; private set; }

    public ThumbnailAppearance Appearance => _appearance;

    public bool IsDisposed => _disposed;

    /// <summary>Free for the integrator.</summary>
    public object? Tag { get; set; }

    /// <summary>
    /// The thumbnail has a size of its own, rather than the size the others share: a mouse resize then
    /// changes only it. Set by the integrator from the settings, and by <see cref="ThumbnailInteraction"/>.
    /// </summary>
    public bool OwnSize { get; set; }

    /// <summary>
    /// The left button was pressed on the thumbnail without the right button held: (view, ctrlHeld).
    /// Raised on the press, not the release, like the old app, so switching feels immediate.
    /// </summary>
    public event Action<ThumbnailView, bool>? LeftClicked;

    /// <summary>Raised at the start of <see cref="Dispose"/>, while the windows still exist.</summary>
    internal event Action<ThumbnailView>? Disposing;

    /// <summary>Mouse and cursor messages go here first; a non-null result is the message's result. Set by <see cref="ThumbnailInteraction"/>.</summary>
    internal Func<ThumbnailView, uint, nint, nint, nint?>? MouseHandler { get; set; }

    internal void RaiseLeftClicked(bool ctrlHeld) => LeftClicked?.Invoke(this, ctrlHeld);

    /// <summary>
    /// Moves and resizes several thumbnails in one batch, so they all change in the same screen refresh
    /// (dragging all thumbnails at once would otherwise tear). Views that are already disposed are skipped.
    /// </summary>
    public static void SetRects(IReadOnlyList<(ThumbnailView View, PixelRect Rect)> items)
    {
        // Plan first: decide what each window has to do
        var count = 0;
        foreach (var (view, rect) in items)
        {
            view._pendingFlags = 0;
            if (view._disposed || view.Hwnd == 0)
                continue;
            var next = Normalize(rect);
            var moved = next.X != view._rect.X || next.Y != view._rect.Y;
            var resized = next.W != view._rect.W || next.H != view._rect.H;
            if (!moved && !resized)
                continue;
            view._rect = next;
            view._pendingFlags = SWP_NOACTIVATE | SWP_NOZORDER | (moved ? 0 : SWP_NOMOVE) | (resized ? 0 : SWP_NOSIZE);
            count++;
        }
        if (count == 0)
            return;

        // Then move the host and overlay of every view in one go. If the batch can't be made or fails, fall back to one by one.
        var batch = BeginDeferWindowPos(count * 2);
        foreach (var (view, _) in items)
        {
            if (view._pendingFlags == 0 || batch == 0)
                continue;
            var r = view._rect;
            batch = DeferWindowPos(batch, view.Hwnd, 0, r.X, r.Y, r.W, r.H, view._pendingFlags);
            if (batch != 0)
                batch = DeferWindowPos(batch, view._overlay.Hwnd, 0, r.X, r.Y, r.W, r.H, view._pendingFlags);
        }
        if (batch == 0 || !EndDeferWindowPos(batch))
        {
            foreach (var (view, _) in items)
            {
                if (view._pendingFlags == 0)
                    continue;
                var r = view._rect;
                SetWindowPos(view.Hwnd, 0, r.X, r.Y, r.W, r.H, view._pendingFlags);
                SetWindowPos(view._overlay.Hwnd, 0, r.X, r.Y, r.W, r.H, view._pendingFlags);
            }
        }

        // Only a size change needs the preview and overlay redone
        foreach (var (view, _) in items)
        {
            if (view._pendingFlags != 0 && (view._pendingFlags & SWP_NOSIZE) == 0)
            {
                view.UpdateThumbnail();
                view.RenderOverlay();
            }
            view._pendingFlags = 0;
        }
    }

    /// <summary>Applies a new look. Only what changed is redone.</summary>
    public void SetAppearance(ThumbnailAppearance appearance)
    {
        if (_disposed)
            return;
        var old = _appearance;
        _appearance = appearance;

        if (appearance.Opacity != old.Opacity)
            SetLayeredWindowAttributes(Hwnd, 0, appearance.Opacity, LWA_ALPHA);
        if (appearance.AlwaysOnTop != old.AlwaysOnTop)
        {
            var order = appearance.AlwaysOnTop ? HWND_TOPMOST : HWND_NOTOPMOST;
            const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            SetWindowPos(Hwnd, order, 0, 0, 0, 0, flags);
            SetWindowPos(_overlay.Hwnd, order, 0, 0, 0, 0, flags);
        }
        if (appearance.Background != old.Background)
        {
            var brush = CreateSolidBrush(appearance.Background.ColorRef);
            if (brush != 0)
            {
                if (_background != 0)
                    DeleteObject(_background);
                _background = brush;
                InvalidateRect(Hwnd, 0, true);
            }
        }
        var content = OverlayContent.From(appearance);
        if (content != _content)
        {
            _content = content;
            RenderOverlay();
        }
    }

    /// <summary>Turns the live preview on or off. The window stays and shows the background color.</summary>
    public void SetPreviewVisible(bool visible)
    {
        if (_disposed || visible == _previewVisible)
            return;
        _previewVisible = visible;
        UpdateThumbnail();
    }

    /// <summary>Shows the thumbnail without taking focus from the client.</summary>
    public void Show()
    {
        if (_disposed)
            return;
        ShowWindow(Hwnd, SW_SHOWNOACTIVATE);
        ShowWindow(_overlay.Hwnd, SW_SHOWNOACTIVATE);
        IsShown = true;
    }

    public void Hide()
    {
        if (_disposed)
            return;
        ShowWindow(_overlay.Hwnd, SW_HIDE);
        ShowWindow(Hwnd, SW_HIDE);
        IsShown = false;
    }

    /// <summary>Puts the thumbnail above the other thumbnails. A topmost thumbnail stays in the topmost layer.</summary>
    public void BringToTop()
    {
        if (_disposed)
            return;
        const uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
        SetWindowPos(Hwnd, HWND_TOP, 0, 0, 0, 0, flags);
        SetWindowPos(_overlay.Hwnd, HWND_TOP, 0, 0, 0, 0, flags);
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_ERASEBKGND:
                if (_background != 0 && GetClientRect(Hwnd, out var client))
                    FillRect(wParam, client, _background);
                return 1;
            case WM_PAINT:
                // Nothing to draw: the background is painted when erasing and DWM draws the preview
                BeginPaint(Hwnd, out var ps);
                EndPaint(Hwnd, ps);
                return 0;
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;
            case WM_DPICHANGED:
                // The thumbnail keeps its pixel size; only the label font depends on the DPI
                if (!_disposed && GetDpiForWindow(Hwnd) != _overlayDpi)
                    RenderOverlay();
                return 0;
            case WM_CONTEXTMENU:
                return 0;
            case WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONDOWN or WM_RBUTTONUP or WM_MOUSEMOVE or WM_CAPTURECHANGED or WM_SETCURSOR:
                return MouseHandler?.Invoke(this, msg, wParam, lParam);
        }
        return null;
    }

    /// <summary>Tells DWM where to draw the preview (the whole window) and whether to draw it.</summary>
    private void UpdateThumbnail()
    {
        if (_thumbnail == 0)
            return;
        // No source rectangle: DWM scales the whole client area into the destination, however the client is sized
        var properties = new DWM_THUMBNAIL_PROPERTIES
        {
            DwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_OPACITY | DWM_TNP_VISIBLE | DWM_TNP_SOURCECLIENTAREAONLY,
            RcDestination = new RECT(0, 0, _rect.W, _rect.H),
            Opacity = 255, // the window's own opacity does the fading
            FVisible = _previewVisible ? 1 : 0,
            FSourceClientAreaOnly = 1,
        };
        DwmUpdateThumbnailProperties(_thumbnail, properties);
    }

    private void RenderOverlay()
    {
        _overlayDpi = GetDpiForWindow(Hwnd);
        if (_overlayDpi == 0)
            _overlayDpi = 96;
        _overlay.Render(_content, _rect, _overlayDpi);
    }

    private static PixelRect Normalize(PixelRect rect) => rect with { W = Math.Max(1, rect.W), H = Math.Max(1, rect.H) };

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        Guard(() => Disposing?.Invoke(this), "thumbnail disposing");
        if (_thumbnail != 0)
        {
            DwmUnregisterThumbnail(_thumbnail);
            _thumbnail = 0;
        }
        _overlay?.Dispose();
        base.Dispose();
        if (_background != 0)
        {
            DeleteObject(_background);
            _background = 0;
        }
    }
}
