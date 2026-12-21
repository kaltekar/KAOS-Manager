using Kaos.Core.Hotkeys;
using Kaos.Core.Settings;
using Kaos.Engine.Thumbnails;

namespace Kaos.Engine.Host;

/// <summary>
/// The engine's decisions that don't need any windows: how a thumbnail looks, which character a group
/// cycles to, which clients get minimized, whether the thumbnail layout has moved. Kept free of Win32 so
/// the tests can check them directly.
/// </summary>
internal static class EngineLogic
{
    // A thumbnail this close to its saved place still counts as being there (rounding in old saves, DPI moves)
    private const int ThumbnailTolerance = 1;

    /// <summary>How a thumbnail looks, from the profile's thumbnail settings and the character's own settings.</summary>
    /// <param name="character">The logged-in character, or "" at character select (no label then).</param>
    /// <param name="active">The client is the foreground window.</param>
    public static ThumbnailAppearance Appearance(ThumbnailSettings t, string character, CharacterSettings? own, bool active)
    {
        // A character's own colors override the profile's, each one where the character sets it
        var colors = own?.Colors;

        RgbColor? border = null;
        var thickness = 0;
        if (active && t.ActiveBorder.Show)
        {
            border = colors?.ActiveBorder ?? t.ActiveBorder.Color;
            thickness = t.ActiveBorder.Thickness;
        }
        else if (!active && t.InactiveBorder.Show)
        {
            border = colors?.InactiveBorder ?? t.InactiveBorder.Color;
            thickness = t.InactiveBorder.Thickness;
        }

        return new ThumbnailAppearance(
            Background: t.Background,
            Opacity: OpacityToAlpha(t.Opacity),
            AlwaysOnTop: t.AlwaysOnTop,
            Label: character,
            ShowLabel: t.Label.Show,
            LabelStyle: t.Label,
            LabelColor: colors?.Label ?? t.Label.Color,
            BorderColor: border,
            BorderThickness: thickness);
    }

    /// <summary>
    /// Whether a client's thumbnail shows. With "hide when EVE isn't focused" only while an EVE client is in
    /// front, apart from character select thumbnails, which always show (they're how a new client gets
    /// found). With "hide the active client's thumbnail" never for the active client, the one with the
    /// active border: it's the client being looked at.
    /// </summary>
    public static bool ShowThumbnail(ThumbnailSettings t, bool atCharacterSelect, bool eveInFront, bool active)
    {
        if (t.HideActive && active)
            return false;
        return !t.HideWhenEveUnfocused || atCharacterSelect || eveInFront;
    }

    /// <summary>0–100 percent as a 0–255 alpha, rounded half up. Integer math, so 50 % is 128 and not 127 through a floating-point 2.55.</summary>
    public static byte OpacityToAlpha(int percent) => (byte)((Math.Clamp(percent, 0, 100) * 255 + 50) / 100);

    /// <summary>
    /// Where a character's thumbnail goes and how big it is: its saved position (else the profile's
    /// new-thumbnail place), and its own size (else <paramref name="shared"/>, the size the thumbnails
    /// without one share now: the profile's, or the one a mouse resize gave them since).
    /// </summary>
    public static PixelRect ThumbnailPlace(ThumbnailSettings t, CharacterSettings? own, PixelSize shared)
    {
        var at = own?.Thumbnail ?? t.NewThumbnail;
        var size = own?.ThumbnailSize ?? shared;
        return new PixelRect(at.X, at.Y, size.W, size.H);
    }

    /// <summary>Where a character's thumbnail belongs by the saved settings: <see cref="ThumbnailPlace"/> with the profile's shared size.</summary>
    public static PixelRect ThumbnailHome(ThumbnailSettings t, CharacterSettings? own) => ThumbnailPlace(t, own, t.Size);

    /// <summary>Whether a thumbnail is away from where it belongs, by more than a pixel in any direction or size.</summary>
    public static bool ThumbnailMoved(PixelRect current, PixelRect home) =>
        Math.Abs(current.X - home.X) > ThumbnailTolerance || Math.Abs(current.Y - home.Y) > ThumbnailTolerance
        || SizeChanged(new PixelSize(current.W, current.H), new PixelSize(home.W, home.H));

    /// <summary>Whether two sizes differ by more than a pixel either way.</summary>
    public static bool SizeChanged(PixelSize a, PixelSize b) =>
        Math.Abs(a.W - b.W) > ThumbnailTolerance || Math.Abs(a.H - b.H) > ThumbnailTolerance;

    /// <summary>
    /// Whether the thumbnail layout differs from the saved one: the shared size (<paramref name="shared"/>,
    /// changed by a mouse resize) differs from the profile's, or a logged-in character's thumbnail is away
    /// from where it belongs or has gained or lost its own size.
    /// </summary>
    /// <param name="thumbnails">Each logged-in character's thumbnail: where it is, whether it has its own size now, and the character's saved settings.</param>
    public static bool ThumbnailLayoutChanged(ThumbnailSettings t, PixelSize shared, IEnumerable<(PixelRect Current, bool OwnSize, CharacterSettings? Saved)> thumbnails) =>
        SizeChanged(shared, t.Size)
        || thumbnails.Any(x => x.OwnSize != (x.Saved?.ThumbnailSize is not null) || ThumbnailMoved(x.Current, ThumbnailHome(t, x.Saved)));

    /// <summary>
    /// Whether a thumbnail changes size while another one (or itself) is resized with the mouse. The dragged
    /// one always does. When it has no size of its own, every other thumbnail without one follows it (they
    /// share the size), unless only the dragged one is being resized (Ctrl held). One with its own size
    /// changes only itself.
    /// </summary>
    public static bool FollowsResize(bool isDragged, bool hasOwnSize, bool draggedHasOwnSize, bool onlyDragged) =>
        isDragged || (!onlyDragged && !draggedHasOwnSize && !hasOwnSize);

    /// <summary>
    /// After a mouse resize gave the dragged thumbnail <paramref name="size"/>: the shared size, and whether
    /// the dragged thumbnail has its own size. A thumbnail without its own size changes the shared size; with
    /// Ctrl (only the dragged one) it gets its own size instead, and one that has its own keeps it.
    /// </summary>
    public static (PixelSize Shared, bool DraggedOwnSize) AfterResize(PixelSize shared, bool draggedHasOwnSize, bool onlyDragged, PixelSize size) =>
        draggedHasOwnSize || onlyDragged ? (shared, true) : (size, false);

    /// <summary>
    /// A thumbnail's size while it's resized with the mouse: the size at the start of the resize plus how
    /// far the cursor has moved, at least <paramref name="minimum"/>. With <paramref name="keepShape"/>
    /// (Shift held) the start's width-to-height ratio is kept: the axis the cursor moved further along,
    /// relative to the start size, decides the scale, and the other side follows, rounded to whole pixels;
    /// a scale that would take either side under the minimum is raised until neither is.
    /// </summary>
    public static PixelSize ResizedThumbnail(PixelSize start, int dx, int dy, PixelSize minimum, bool keepShape)
    {
        if (!keepShape || start.W < 1 || start.H < 1)
            return new PixelSize(Math.Max(minimum.W, start.W + dx), Math.Max(minimum.H, start.H + dy));

        // Compare dx / W with dy / H without dividing
        var scaleW = (double)(start.W + dx) / start.W;
        var scaleH = (double)(start.H + dy) / start.H;
        var scale = (long)Math.Abs(dx) * start.H >= (long)Math.Abs(dy) * start.W ? scaleW : scaleH;
        scale = Math.Max(scale, Math.Max((double)minimum.W / start.W, (double)minimum.H / start.H));
        var width = Math.Max(minimum.W, (int)Math.Round(start.W * scale, MidpointRounding.AwayFromZero));
        var height = Math.Max(minimum.H, (int)Math.Round(start.H * scale, MidpointRounding.AwayFromZero));
        return new PixelSize(width, height);
    }

    /// <summary>
    /// The character a group cycles to, as the old app did: one step on from the character in front (or
    /// the first, going forward, or the last, going back, when the one in front isn't in the group), with
    /// wraparound, skipping characters that aren't logged in. Null when nobody in the group is online.
    /// </summary>
    public static string? CycleTarget(IReadOnlyList<string> group, string? foreground, CycleDirection direction, Func<string, bool> isOnline)
    {
        var count = group.Count;
        if (count == 0)
            return null;

        var current = -1;
        if (!string.IsNullOrEmpty(foreground))
        {
            for (var i = 0; i < count; i++)
            {
                if (string.Equals(group[i], foreground, StringComparison.OrdinalIgnoreCase))
                {
                    current = i;
                    break;
                }
            }
        }

        var step = direction == CycleDirection.Forward ? 1 : -1;
        var index = current >= 0 ? current + step : direction == CycleDirection.Forward ? 0 : count - 1;
        for (var tried = 0; tried < count; tried++, index += step)
        {
            index = ((index % count) + count) % count;
            if (isOnline(group[index]))
                return group[index];
        }
        return null;
    }

    /// <summary>
    /// Whether a binding action's target is logged in, which decides whether its hotkey is in effect (the
    /// old app registered a character's hotkey only while its client existed, and a group's only while a
    /// member was online). Activate character: that character. Cycle group: at least one member of the
    /// profile's group of that name (none when there's no such group). Other actions have no target: true.
    /// </summary>
    /// <param name="isLoggedIn">Whether a character is logged in (a client with that name, not at character select).</param>
    public static bool TargetOnline(BindingAction action, Profile profile, Func<string, bool> isLoggedIn) => action switch
    {
        ActivateCharacterAction a => isLoggedIn(a.Character),
        CycleGroupAction c => profile.Group(c.Group) is { } group && group.Characters.Exists(isLoggedIn.Invoke),
        _ => true,
    };

    /// <summary>The tray icon's tooltip: the program, the profile, and whether its file has errors or hotkeys are suspended.</summary>
    public static string TrayTooltip(string caption, string profile, bool fileHasErrors, bool suspended)
    {
        var text = $"{caption} - {profile}";
        if (fileHasErrors)
            text += " (file has errors)";
        if (suspended)
            text += " (hotkeys suspended)";
        return text;
    }

    /// <summary>What the short note near the cursor says when hotkeys are suspended or resumed (the old app's words).</summary>
    public static string SuspendNote(bool suspended) => suspended ? "Hotkeys disabled" : "Hotkeys enabled";

    /// <summary>
    /// Where "restore positions" puts a client: its character's saved window position, when the profile
    /// restores positions and the client is logged in (not at character select). Null leaves it where it is.
    /// </summary>
    public static WindowPlacement? RestorePlacement(ClientSettings clients, bool atCharacterSelect, CharacterSettings? own) =>
        atCharacterSelect || !clients.RestorePositions ? null : own?.Window;

    /// <summary>
    /// The clients "minimize inactive clients" minimizes after a switch: all of them except the one just
    /// activated, whatever is in front now, clients at character select and characters set to never minimize.
    /// </summary>
    public static List<nint> ClientsToMinimize(IEnumerable<(nint Hwnd, string Character)> clients, nint activated, nint foreground, Func<string, bool> neverMinimize)
    {
        var result = new List<nint>();
        foreach (var (hwnd, character) in clients)
        {
            if (hwnd == activated || hwnd == foreground || character.Length == 0 || neverMinimize(character))
                continue;
            result.Add(hwnd);
        }
        return result;
    }
}
