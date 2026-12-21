using Kaos.Core.Settings;
using Kaos.Engine.Host;
using Kaos.Engine.Native;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Thumbnails;

/// <summary>
/// The mouse gestures on thumbnails, shared by all of them:
/// left click (on release: see <see cref="_pressed"/>), right drag to move, Ctrl + right drag to move all, and left button while
/// the right is held to resize (Ctrl: only this one; Shift: keep its shape). Done with mouse capture and the cursor position, so it follows the mouse
/// even outside the thumbnail, and there's no polling.
/// </summary>
/// <remarks>
/// Resizing a thumbnail without a size of its own changes the size the thumbnails share, and every one
/// without its own follows as the mouse moves; with Ctrl it gets its own size instead. One with its own
/// size changes only itself (<see cref="EngineLogic.FollowsResize"/>, <see cref="EngineLogic.AfterResize"/>).
/// </remarks>
internal sealed class ThumbnailInteraction
{
    private enum Mode { None, Move, Resize }

    private readonly Func<IReadOnlyList<ThumbnailView>> _all;
    private readonly Func<ThumbnailSettings> _settings;
    private readonly Func<PixelSize> _getShared;
    private readonly Action<PixelSize> _setShared;

    // State of the gesture in progress
    private Mode _mode;
    private ThumbnailView? _view;               // the thumbnail the gesture started on, which holds the mouse capture
    private bool _moveAll;                      // Ctrl was held when the right button went down
    private POINT _origin;                      // cursor position when this Move or Resize phase began
    private (ThumbnailView View, PixelRect Rect)[] _origins = [];   // where every thumbnail was at that moment
    private bool _changed;                      // something has actually moved or resized
    private (PixelSize Size, bool OnlyDragged)? _resized;  // the last resize applied in this Resize phase

    // A left click counts when the button comes back up on the thumbnail it went down on. Acting on the
    // press would switch clients while the button is still down, and if the thumbnail then hid or moved,
    // the release would land on the EVE client under it: a mouse event the game should never get from us.
    private ThumbnailView? _pressed;
    private bool _pressedCtrl;

    /// <param name="all">Every thumbnail.</param>
    /// <param name="settings">The profile's thumbnail settings (minimum size, snapping).</param>
    /// <param name="getShared">The size the thumbnails without their own share now.</param>
    /// <param name="setShared">Called when a resize changed that size.</param>
    public ThumbnailInteraction(Func<IReadOnlyList<ThumbnailView>> all, Func<ThumbnailSettings> settings, Func<PixelSize> getShared, Action<PixelSize> setShared)
    {
        _all = all;
        _settings = settings;
        _getShared = getShared;
        _setShared = setShared;
    }

    /// <summary>A drag or resize ended and something moved or resized.</summary>
    public event Action? LayoutChanged;

    /// <summary>Makes a view react to the mouse. Call it for every new view.</summary>
    public void Attach(ThumbnailView view)
    {
        view.MouseHandler = OnMouse;
        view.Disposing += OnViewDisposing;
    }

    private nint? OnMouse(ThumbnailView view, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_LBUTTONDOWN:
                if (_mode != Mode.None)
                    BeginResize();
                else if ((wParam & MK_RBUTTON) == 0)
                {
                    _pressed = view;
                    _pressedCtrl = (wParam & MK_CONTROL) != 0;
                }
                return 0;

            case WM_LBUTTONUP:
                if (_mode == Mode.Resize)
                    BeginMove(); // the right button is still held: carry on moving from here
                else if (_mode == Mode.None && _pressed == view)
                {
                    _pressed = null;
                    view.RaiseLeftClicked(_pressedCtrl);
                }
                return 0;

            case WM_RBUTTONDOWN:
                _pressed = null;
                if (_mode == Mode.None)
                    Start(view, (wParam & MK_CONTROL) != 0, (wParam & MK_LBUTTON) != 0);
                return 0;

            case WM_RBUTTONUP:
                if (_mode != Mode.None)
                    End(releaseCapture: true);
                return 0;

            case WM_CAPTURECHANGED:
                // Something else took the mouse (or the window went away): the gesture is over
                if (_mode != Mode.None)
                    End(releaseCapture: false);
                return 0;

            case WM_MOUSEMOVE:
                if (_mode != Mode.None)
                    Drag();
                return 0;

            case WM_SETCURSOR:
                if (_mode == Mode.None)
                    return null;
                SetCursor(LoadCursorW(0, IDC_SIZEALL));
                return 1;
        }
        return null;
    }

    private void Start(ThumbnailView view, bool moveAll, bool leftAlreadyDown)
    {
        _view = view;
        _moveAll = moveAll;
        _changed = false;
        SetCapture(view.Hwnd);
        if (leftAlreadyDown)
            BeginResize();
        else
            BeginMove();
    }

    // Each phase measures from where the cursor and thumbnails are when it starts, so switching between
    // moving and resizing never makes anything jump.
    private void BeginMove() => BeginPhase(Mode.Move);

    private void BeginResize() => BeginPhase(Mode.Resize);

    private void BeginPhase(Mode mode)
    {
        FinishResize();
        _mode = mode;
        GetCursorPos(out _origin);
        // Resizing and "move all" touch every thumbnail; a single move only needs the dragged one
        IReadOnlyList<ThumbnailView> affected = mode == Mode.Resize || _moveAll ? _all() : [_view!];
        var origins = new List<(ThumbnailView, PixelRect)>(affected.Count + 1);
        var hasDragged = false;
        foreach (var v in affected)
        {
            if (v.IsDisposed)
                continue;
            origins.Add((v, v.Rect));
            hasDragged |= v == _view;
        }
        // The dragged thumbnail has to be in the list even if the integrator's list is momentarily missing it
        if (!hasDragged && _view is { IsDisposed: false } dragged)
            origins.Add((dragged, dragged.Rect));
        _origins = [.. origins];
    }

    private void Drag()
    {
        if (_view is null || _view.IsDisposed)
        {
            End(releaseCapture: true);
            return;
        }
        GetCursorPos(out var cursor);
        var dx = cursor.X - _origin.X;
        var dy = cursor.Y - _origin.Y;

        if (_mode == Mode.Move)
            ApplyMove(dx, dy);
        else
            ApplyResize(dx, dy);
    }

    private void ApplyMove(int dx, int dy)
    {
        var moves = new List<(ThumbnailView, PixelRect)>(_origins.Length);
        foreach (var (view, rect) in _origins)
        {
            var moved = rect with { X = rect.X + dx, Y = rect.Y + dy };
            if (!_moveAll && view == _view)
                moved = Snap(view, moved);
            moves.Add((view, moved));
        }
        Apply(moves);
    }

    private void ApplyResize(int dx, int dy)
    {
        var settings = _settings();
        var minimum = settings.MinimumSize;

        // The size comes from the dragged thumbnail; the ones sharing its size follow (unless Ctrl is held),
        // the others stay as they were at the start. Shift keeps the dragged thumbnail's shape from the start
        // of the resize. Both keys are only read.
        var start = _origins.FirstOrDefault(o => o.View == _view).Rect;
        var keepShape = (GetKeyState(VK_SHIFT) & 0x8000) != 0;
        var size = EngineLogic.ResizedThumbnail(new PixelSize(start.W, start.H), dx, dy, minimum, keepShape);
        var onlyDragged = (GetKeyState(VK_CONTROL) & 0x8000) != 0;
        var draggedOwn = _view!.OwnSize;

        var resizes = new List<(ThumbnailView, PixelRect)>(_origins.Length);
        foreach (var (view, rect) in _origins)
        {
            var follows = EngineLogic.FollowsResize(view == _view, view.OwnSize, draggedOwn, onlyDragged);
            resizes.Add((view, follows ? rect with { W = size.W, H = size.H } : rect));
        }
        Apply(resizes);
        _resized = size == new PixelSize(start.W, start.H) ? null : (size, onlyDragged);
    }

    /// <summary>At the end of a Resize phase: the shared size, or the dragged thumbnail's own size, takes the result.</summary>
    private void FinishResize()
    {
        if (_mode != Mode.Resize || _resized is not { } resized || _view is not { } view)
        {
            _resized = null;
            return;
        }
        _resized = null;
        var shared = _getShared();
        var (newShared, own) = EngineLogic.AfterResize(shared, view.OwnSize, resized.OnlyDragged, resized.Size);
        view.OwnSize = own;
        if (newShared != shared)
            _setShared(newShared);
    }

    private void Apply(List<(ThumbnailView View, PixelRect Rect)> changes)
    {
        foreach (var (view, rect) in changes)
        {
            if (!view.IsDisposed && view.Rect != rect)
            {
                _changed = true;
                break;
            }
        }
        ThumbnailView.SetRects(changes);
    }

    /// <summary>
    /// Snaps to the nearest corner of another shown thumbnail, if one is within the snap distance: any corner
    /// of the moved thumbnail can meet any corner of another, so the two line up corner to corner.
    /// </summary>
    private PixelRect Snap(ThumbnailView view, PixelRect rect)
    {
        var settings = _settings();
        if (!settings.Snap || settings.SnapDistance <= 0)
            return rect;

        long best = (long)settings.SnapDistance * settings.SnapDistance + 1; // squared distance, to avoid square roots
        var result = rect;
        foreach (var other in _all())
        {
            if (other == view || !other.IsShown || other.IsDisposed)
                continue;
            var o = other.Rect;
            // Corners as (x, y); for the moved rectangle, also how far its corner is from its top-left
            for (var mine = 0; mine < 4; mine++)
            {
                var offsetX = mine is 1 or 3 ? rect.W : 0;   // right-hand corners
                var offsetY = mine is 2 or 3 ? rect.H : 0;   // bottom corners
                var cornerX = rect.X + offsetX;
                var cornerY = rect.Y + offsetY;
                for (var theirs = 0; theirs < 4; theirs++)
                {
                    var targetX = o.X + (theirs is 1 or 3 ? o.W : 0);
                    var targetY = o.Y + (theirs is 2 or 3 ? o.H : 0);
                    long ddx = targetX - cornerX, ddy = targetY - cornerY;
                    var distance = ddx * ddx + ddy * ddy;
                    if (distance < best)
                    {
                        best = distance;
                        result = rect with { X = targetX - offsetX, Y = targetY - offsetY };
                    }
                }
            }
        }
        return result;
    }

    private void End(bool releaseCapture)
    {
        FinishResize();
        // Leave the gesture first, so the capture change this causes is ignored
        _mode = Mode.None;
        var changed = _changed;
        _changed = false;
        _view = null;
        _origins = [];
        if (releaseCapture)
            ReleaseCapture();
        if (changed)
            LayoutChanged?.Invoke();
    }

    private void OnViewDisposing(ThumbnailView view)
    {
        if (view == _pressed)
            _pressed = null;
        if (_mode != Mode.None && view == _view)
            End(releaseCapture: false);
    }
}
