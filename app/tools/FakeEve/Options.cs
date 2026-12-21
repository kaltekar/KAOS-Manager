using System.Drawing;
using System.Globalization;

namespace FakeEve;

/// <summary>
/// Command-line options. Unknown options are ignored and malformed values fall back to the defaults.
/// </summary>
internal sealed class Options
{
    private static readonly string[] KnownOptions =
    {
        "--name", "--select-seconds", "--color", "--x", "--y", "--w", "--h", "--logout-after", "--key-log",
    };

    public string Name { get; private init; } = "Test Pilot";

    /// <summary>0 means start logged in.</summary>
    public int SelectSeconds { get; private init; }

    /// <summary>Null means pick from the palette by name.</summary>
    public Color? BackColor { get; private init; }

    /// <summary>Window position, and the client (content) size.</summary>
    public Rectangle Bounds { get; private init; } = new(200, 200, 800, 450);

    /// <summary>Seconds after logging in until the title goes back to "EVE". Null means never.</summary>
    public int? LogoutAfter { get; private init; }

    /// <summary>A file to append every key and mouse button the window receives to. Null means none.</summary>
    public string? KeyLog { get; private init; }

    public static Options Parse(string[] args)
    {
        string name = "Test Pilot";
        int selectSeconds = 0;
        Color? backColor = null;
        int x = 200, y = 200, w = 800, h = 450;
        int? logoutAfter = null;
        string? keyLog = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!KnownOptions.Contains(arg) || i + 1 >= args.Length)
            {
                continue;
            }

            string value = args[++i];
            switch (arg)
            {
                case "--name":
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        name = value.Trim();
                    }
                    break;
                case "--select-seconds":
                    selectSeconds = Math.Max(0, ParseInt(value, 0));
                    break;
                case "--color":
                    backColor = ParseColor(value) ?? backColor;
                    break;
                case "--x":
                    x = ParseInt(value, x);
                    break;
                case "--y":
                    y = ParseInt(value, y);
                    break;
                case "--w":
                    w = Math.Max(100, ParseInt(value, w));
                    break;
                case "--h":
                    h = Math.Max(80, ParseInt(value, h));
                    break;
                case "--logout-after":
                    int seconds = ParseInt(value, 0);
                    logoutAfter = seconds > 0 ? seconds : null;
                    break;
                case "--key-log":
                    keyLog = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
                    break;
            }
        }

        return new Options
        {
            Name = name,
            SelectSeconds = selectSeconds,
            BackColor = backColor,
            Bounds = new Rectangle(x, y, w, h),
            LogoutAfter = logoutAfter,
            KeyLog = keyLog,
        };
    }

    private static int ParseInt(string value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

    private static Color? ParseColor(string value)
    {
        if (value.Length == 7 && value[0] == '#'
            && int.TryParse(value[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
        {
            return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        }

        return null;
    }
}
