using Kaos.Core.Settings;
using Kaos.Engine.Native;
using Kaos.Engine.Windows;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Thumbnails;

/// <summary>What the overlay draws, copied out of the appearance so a later change to a shared settings object can't go unnoticed.</summary>
internal readonly record struct OverlayContent(
    string Label,
    bool ShowLabel,
    string Font,
    int FontSize,
    LabelPosition Position,
    int MarginX,
    int MarginY,
    RgbColor LabelColor,
    RgbColor? BorderColor,
    int BorderThickness)
{
    public static OverlayContent From(ThumbnailAppearance a) => new(
        a.Label, a.ShowLabel, a.LabelStyle.Font, a.LabelStyle.Size, a.LabelStyle.Position,
        a.LabelStyle.Margin.X, a.LabelStyle.Margin.Y, a.LabelColor, a.BorderColor, a.BorderThickness);
}

/// <summary>
/// The click-through window above a thumbnail that holds its border and name label. It's drawn with
/// UpdateLayeredWindow from a premultiplied-alpha bitmap, so the label gets real anti-aliased edges
/// instead of the color-key trick the old app needed.
/// </summary>
internal sealed unsafe class OverlayWindow : NativeWindow
{
    private const int HTTRANSPARENT = -1;

    // DrawText flags and GDI values
    private const uint DT_CALCRECT = 0x400, DT_SINGLELINE = 0x20, DT_NOPREFIX = 0x800, DT_END_ELLIPSIS = 0x8000;
    private const int TRANSPARENT = 1, FW_MEDIUM = 500;
    private const uint DEFAULT_CHARSET = 1, ANTIALIASED_QUALITY = 4;

    private nint _dc;                 // memory DC with the overlay bitmap selected
    private nint _bitmap, _oldBitmap;
    private uint* _pixels;            // top-down, premultiplied BGRA, _width * _height
    private int _width, _height;

    private nint _font;
    private string _fontFace = "";
    private int _fontHeight;
    private bool _disposed;

    public OverlayWindow(nint owner, bool topmost, PixelRect rect)
    {
        // Owned by the thumbnail window, so it always stays above it and follows its z-order.
        // Click-through: WS_EX_TRANSPARENT lets the mouse reach the thumbnail underneath.
        var ex = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (topmost ? WS_EX_TOPMOST : 0);
        Create("KaosThumbnailOverlay", ex, WS_POPUP, rect.X, rect.Y, Math.Max(1, rect.W), Math.Max(1, rect.H), owner);
        _dc = CreateCompatibleDC(0);
        if (_dc == 0)
        {
            base.Dispose();
            throw new InvalidOperationException("CreateCompatibleDC failed for the thumbnail overlay.");
        }
        SharedMask.AddUser();
    }

    protected override nint? OnMessage(uint msg, nint wParam, nint lParam) => msg switch
    {
        WM_NCHITTEST => HTTRANSPARENT,
        WM_MOUSEACTIVATE => MA_NOACTIVATE,
        _ => null,
    };

    /// <summary>Draws the overlay for a thumbnail at <paramref name="rect"/> and puts it on screen. The size follows the rect.</summary>
    public void Render(in OverlayContent content, PixelRect rect, uint dpi)
    {
        if (_disposed || Hwnd == 0)
            return;
        var w = Math.Max(1, rect.W);
        var h = Math.Max(1, rect.H);
        if (!EnsureSurface(w, h))
            return;

        new Span<uint>(_pixels, w * h).Clear();
        DrawBorder(content, w, h);
        DrawLabel(content, w, h, dpi);

        var dst = new POINT(rect.X, rect.Y);
        var size = new SIZE(w, h);
        var src = new POINT(0, 0);
        var blend = new BLENDFUNCTION { BlendOp = AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = AC_SRC_ALPHA };
        UpdateLayeredWindow(Hwnd, 0, &dst, &size, _dc, &src, 0, &blend, ULW_ALPHA);
    }

    /// <summary>Makes the bitmap match the window size. It's only replaced when the size changes.</summary>
    private bool EnsureSurface(int w, int h)
    {
        if (_bitmap != 0 && w == _width && h == _height)
            return true;

        var bitmap = SharedMask.CreateTopDownDib(w, h, out var bits);
        if (bitmap == 0)
        {
            Log.Warn($"Could not create a {w}x{h} bitmap for a thumbnail overlay.");
            return false;
        }
        var previous = SelectObject(_dc, bitmap);
        if (_bitmap == 0)
            _oldBitmap = previous;
        else
            DeleteObject(_bitmap);
        _bitmap = bitmap;
        _pixels = (uint*)bits;
        _width = w;
        _height = h;
        return true;
    }

    private void DrawBorder(in OverlayContent c, int w, int h)
    {
        if (c.BorderColor is not { } color || c.BorderThickness <= 0)
            return;

        var value = 0xFF000000u | (uint)(color.R << 16 | color.G << 8 | color.B);
        var t = c.BorderThickness;
        if (2 * t >= w || 2 * t >= h)
        {
            FillBlock(0, 0, w, h, value);
            return;
        }
        FillBlock(0, 0, w, t, value);            // top
        FillBlock(0, h - t, w, h, value);        // bottom
        FillBlock(0, t, t, h - t, value);        // left
        FillBlock(w - t, t, w, h - t, value);    // right
    }

    private void FillBlock(int x0, int y0, int x1, int y1, uint value)
    {
        for (var y = y0; y < y1; y++)
            new Span<uint>(_pixels + y * _width + x0, x1 - x0).Fill(value);
    }

    /// <summary>
    /// GDI text doesn't write alpha, so the label is drawn white on black into a mask bitmap with plain
    /// anti-aliasing (not ClearType, which has per-color-channel edges). The mask's brightness is then used
    /// as the coverage to blend the label color over the overlay.
    /// </summary>
    private void DrawLabel(in OverlayContent c, int w, int h, uint dpi)
    {
        if (!c.ShowLabel || c.Label.Length == 0)
            return;
        var font = GetFont(c.Font, c.FontSize, dpi);
        if (font == 0)
            return;

        var dc = SharedMask.Dc;
        var oldFont = SelectObject(dc, font);
        try
        {
            SetBkMode(dc, TRANSPARENT);
            SetTextColor(dc, 0xFFFFFF);

            fixed (char* text = c.Label)
            {
                // Measure first, so the label is only as wide as it needs to be (and ellipsized if the thumbnail is narrower)
                var measure = new RECT(0, 0, 10_000, 0);
                DrawTextW(dc, text, c.Label.Length, ref measure, DT_CALCRECT | DT_SINGLELINE | DT_NOPREFIX);
                var available = Math.Max(1, (c.Position == LabelPosition.Center ? w : w - 2 * c.MarginX));
                var textW = Math.Min(measure.Width, available);
                var textH = measure.Height;
                if (textW <= 0 || textH <= 0)
                    return;

                var mask = SharedMask.Acquire(textW, textH, out var stride);
                if (mask is null)
                    return;
                var area = new RECT(0, 0, textW, textH);
                DrawTextW(dc, text, c.Label.Length, ref area, DT_SINGLELINE | DT_NOPREFIX | DT_END_ELLIPSIS);
                GdiFlush(); // GDI may still have the drawing queued; the pixels are read directly next

                var x = c.Position switch
                {
                    LabelPosition.TopRight or LabelPosition.BottomRight => w - c.MarginX - textW,
                    LabelPosition.Center => (w - textW) / 2,
                    _ => c.MarginX,
                };
                var y = c.Position switch
                {
                    LabelPosition.BottomLeft or LabelPosition.BottomRight => h - c.MarginY - textH,
                    LabelPosition.Center => (h - textH) / 2,
                    _ => c.MarginY,
                };
                Composite(mask, stride, textW, textH, Math.Max(0, x), Math.Max(0, y), c.LabelColor, w, h);
            }
        }
        finally
        {
            SelectObject(dc, oldFont);
        }
    }

    /// <summary>Blends the label color over the overlay, using the mask's green channel as coverage (premultiplied alpha math).</summary>
    private void Composite(byte* mask, int stride, int textW, int textH, int x, int y, RgbColor color, int w, int h)
    {
        for (var row = 0; row < textH; row++)
        {
            var dy = y + row;
            if (dy >= h)
                break;
            var source = mask + row * stride;
            var target = _pixels + dy * _width;
            for (var col = 0; col < textW; col++)
            {
                var dx = x + col;
                if (dx >= w)
                    break;
                uint coverage = source[col * 4 + 1];
                if (coverage == 0)
                    continue;

                var back = target[dx];
                var inverse = 255 - coverage;
                var a = coverage + ((back >> 24) * inverse + 127) / 255;
                var r = (color.R * coverage + ((back >> 16) & 0xFF) * inverse + 127) / 255;
                var g = (color.G * coverage + ((back >> 8) & 0xFF) * inverse + 127) / 255;
                var b = (color.B * coverage + (back & 0xFF) * inverse + 127) / 255;
                target[dx] = a << 24 | r << 16 | g << 8 | b;
            }
        }
    }

    /// <summary>The font for the current face, size and DPI. It's only recreated when one of them changes.</summary>
    private nint GetFont(string face, int points, uint dpi)
    {
        var height = -Math.Max(1, (int)Math.Round(points * (double)dpi / 72.0));
        if (_font != 0 && height == _fontHeight && face == _fontFace)
            return _font;

        var font = CreateFontW(height, 0, 0, 0, FW_MEDIUM, 0, 0, 0, DEFAULT_CHARSET, 0, 0, ANTIALIASED_QUALITY, 0, face);
        if (font == 0)
        {
            Log.Warn($"Could not create the thumbnail font \"{face}\".");
            return _font; // keep drawing with the previous one, if any
        }
        if (_font != 0)
            DeleteObject(_font);
        _font = font;
        _fontFace = face;
        _fontHeight = height;
        return font;
    }

    public override void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        base.Dispose();
        if (_dc != 0)
        {
            if (_oldBitmap != 0)
                SelectObject(_dc, _oldBitmap);
            DeleteDC(_dc);
            _dc = 0;
        }
        if (_bitmap != 0)
        {
            DeleteObject(_bitmap);
            _bitmap = 0;
            _pixels = null;
        }
        if (_font != 0)
        {
            DeleteObject(_font);
            _font = 0;
        }
        SharedMask.RemoveUser();
    }

    /// <summary>
    /// One scratch bitmap and DC for measuring and drawing label text, shared by all overlays. Everything
    /// runs on the main thread one overlay at a time, so each thumbnail doesn't need its own. It's created
    /// with the first overlay and freed with the last.
    /// </summary>
    private static class SharedMask
    {
        private static nint _dc, _bitmap, _defaultBitmap;
        private static byte* _bits;
        private static int _width, _height, _stride, _users;

        public static nint Dc => _dc;

        public static void AddUser()
        {
            if (_users++ == 0)
                _dc = CreateCompatibleDC(0);
        }

        public static void RemoveUser()
        {
            if (--_users > 0)
                return;
            _users = 0;
            if (_dc != 0 && _defaultBitmap != 0)
                SelectObject(_dc, _defaultBitmap);
            if (_bitmap != 0)
                DeleteObject(_bitmap);
            if (_dc != 0)
                DeleteDC(_dc);
            _dc = _bitmap = _defaultBitmap = 0;
            _bits = null;
            _width = _height = _stride = 0;
        }

        /// <summary>A cleared area of at least w by h pixels, top-down 32-bit BGRA. Null if the bitmap can't be made.</summary>
        public static byte* Acquire(int w, int h, out int stride)
        {
            if (w > _width || h > _height)
            {
                var newW = Math.Max(w, _width);
                var newH = Math.Max(h, _height);
                var bitmap = CreateTopDownDib(newW, newH, out var bits);
                if (bitmap == 0)
                {
                    stride = 0;
                    return null;
                }
                var previous = SelectObject(_dc, bitmap);
                if (_bitmap == 0)
                    _defaultBitmap = previous;
                else
                    DeleteObject(_bitmap);
                _bitmap = bitmap;
                _bits = (byte*)bits;
                _width = newW;
                _height = newH;
                _stride = newW * 4;
            }
            for (var row = 0; row < h; row++)
                new Span<byte>(_bits + row * _stride, w * 4).Clear();
            stride = _stride;
            return _bits;
        }

        public static nint CreateTopDownDib(int w, int h, out nint bits)
        {
            var info = new BITMAPINFOHEADER
            {
                BiSize = (uint)sizeof(BITMAPINFOHEADER),
                BiWidth = w,
                BiHeight = -h, // negative: top-down
                BiPlanes = 1,
                BiBitCount = 32,
            };
            return CreateDIBSection(0, info, 0, out bits, 0, 0);
        }
    }
}
