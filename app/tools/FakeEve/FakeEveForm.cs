using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace FakeEve;

/// <summary>
/// The fake client window. Draws its state every 100 ms, so a thumbnail of it visibly updates.
/// </summary>
internal sealed class FakeEveForm : Form
{
    private static readonly Color[] Palette =
    {
        Color.FromArgb(0x1F, 0x4E, 0x79),
        Color.FromArgb(0x5B, 0x2C, 0x6F),
        Color.FromArgb(0x1E, 0x6B, 0x4F),
        Color.FromArgb(0x8A, 0x4B, 0x12),
        Color.FromArgb(0x7A, 0x1F, 0x2B),
        Color.FromArgb(0x2E, 0x4A, 0x8A),
        Color.FromArgb(0x4D, 0x5A, 0x1C),
        Color.FromArgb(0x3F, 0x3F, 0x46),
    };

    private readonly Options _options;
    private readonly Color _background;
    private readonly string _loggedInTitle;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Windows.Forms.Timer _timer;
    private bool _loggedIn;
    private bool _loggedOut;
    private double _loggedInAt;
    private long _count;
    private bool _focused;
    // The last input the window received, shown on screen and (with --key-log) appended to a file
    private string _lastInput = "No input yet";

    public FakeEveForm(Options options)
    {
        _options = options;
        _background = options.BackColor ?? PickColor(options.Name);
        _loggedInTitle = "EVE - " + options.Name;
        _loggedIn = options.SelectSeconds == 0;
        Text = _loggedIn ? _loggedInTitle : "EVE";

        StartPosition = FormStartPosition.Manual;
        Location = options.Bounds.Location;
        ClientSize = options.Bounds.Size;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.UserPaint | ControlStyles.ResizeRedraw,
            true);

        _timer = new System.Windows.Forms.Timer { Interval = 100 };
        _timer.Tick += OnTick;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _focused = ActiveForm == this;
        _timer.Start();
        Invalidate();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _focused = true;
        Invalidate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        _focused = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // Not calling base.OnPaint: the whole client area is drawn here.
        Graphics g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(_background);

        Color foreground = Luminance(_background) > 0.55 ? Color.Black : Color.White;
        int width = ClientSize.Width;
        int height = ClientSize.Height;
        float maxWidth = width * 0.92f;

        // Each line: text, style, and font size as a fraction of the client height.
        var lines = new (string Text, FontStyle Style, float Rel)[]
        {
            (_loggedIn ? _options.Name : "Character select", FontStyle.Bold, 0.14f),
            (DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture), FontStyle.Regular, 0.22f),
            ("Ticks: " + _count.ToString(CultureInfo.InvariantCulture), FontStyle.Regular, 0.09f),
            ("Client " + width + " x " + height, FontStyle.Regular, 0.08f),
            (_focused ? "Focused" : "Not focused", FontStyle.Bold, 0.09f),
            (_lastInput, FontStyle.Regular, 0.07f),
        };

        var sized = new List<(string Text, FontStyle Style, float Size)>();
        foreach (var line in lines)
        {
            float size = FitSize(g, line.Text, line.Style, Math.Max(10f, height * line.Rel), maxWidth);
            sized.Add((line.Text, line.Style, size));
        }

        float lineHeight(float size) => size * 1.3f;
        float total = sized.Sum(s => lineHeight(s.Size));
        float y = (height - total) / 2f;

        using var brush = new SolidBrush(foreground);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Near,
        };
        foreach (var line in sized)
        {
            using var font = new Font(FontFamily.GenericSansSerif, line.Size, line.Style, GraphicsUnit.Pixel);
            float h = lineHeight(line.Size);
            g.DrawString(line.Text, font, brush, new RectangleF(0, y, width, h), format);
            y += h;
        }
    }

    protected override void WndProc(ref Message m)
    {
        // Keys and mouse buttons the window receives, so a test can tell whether a blocked hotkey got through
        string? input = m.Msg switch
        {
            0x0100 or 0x0104 => $"down {VirtualKey(m)}{((m.LParam.ToInt64() & 0x40000000) != 0 ? " repeat" : "")}",
            0x0101 or 0x0105 => $"up {VirtualKey(m)}",
            0x0201 => "down LeftButton",
            0x0202 => "up LeftButton",
            0x0204 => "down RightButton",
            0x0205 => "up RightButton",
            0x0207 => "down MiddleButton",
            0x020B => $"down XButton{(int)((m.WParam.ToInt64() >> 16) & 0xFFFF)}",
            0x020A => $"wheel {(short)((m.WParam.ToInt64() >> 16) & 0xFFFF)}",
            _ => null,
        };
        if (input is not null)
        {
            _lastInput = input;
            if (_options.KeyLog is { } log)
            {
                try
                {
                    File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.fff} {_options.Name}: {input}{Environment.NewLine}");
                }
                catch (IOException)
                {
                    // Another fake client writing at the same moment; the screen still shows it
                }
            }
            Invalidate();
        }
        base.WndProc(ref m);
    }

    private static string VirtualKey(Message m) => "0x" + ((int)m.WParam.ToInt64() & 0xFF).ToString("X2", CultureInfo.InvariantCulture);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _count++;
        double elapsed = _clock.Elapsed.TotalSeconds;

        if (!_loggedIn && !_loggedOut && _options.SelectSeconds > 0 && elapsed >= _options.SelectSeconds)
        {
            _loggedIn = true;
            _loggedInAt = elapsed;
            Text = _loggedInTitle;
        }

        if (_loggedIn && !_loggedOut && _options.LogoutAfter is int logoutAfter
            && elapsed - _loggedInAt >= logoutAfter)
        {
            _loggedIn = false;
            _loggedOut = true;
            Text = "EVE";
        }

        Invalidate();
    }

    private static float FitSize(Graphics g, string text, FontStyle style, float size, float maxWidth)
    {
        while (size > 8f)
        {
            using var font = new Font(FontFamily.GenericSansSerif, size, style, GraphicsUnit.Pixel);
            if (g.MeasureString(text, font).Width <= maxWidth)
            {
                break;
            }

            size -= 2f;
        }

        return size;
    }

    private static Color PickColor(string name)
    {
        // FNV-1a, so the choice is the same in every run (string.GetHashCode is randomized per process).
        uint hash = 2166136261;
        foreach (char c in name)
        {
            hash ^= c;
            hash *= 16777619;
        }

        return Palette[hash % (uint)Palette.Length];
    }

    private static double Luminance(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
}
