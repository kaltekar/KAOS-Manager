namespace Kaos.Engine.Tray;

/// <summary>
/// One entry of the tray menu. The menu is described as plain data and rebuilt every time it opens, so
/// it always shows the current state (checked items, profile list) without anything having to update it.
/// </summary>
internal sealed record TrayMenuItem(string Text, Action? OnClick = null, bool Checked = false, bool Enabled = true,
    IReadOnlyList<TrayMenuItem>? Children = null, bool IsDefault = false)
{
    /// <summary>A horizontal line between groups of items.</summary>
    public static TrayMenuItem Separator { get; } = new("");

    // Compared by reference: a record would otherwise treat any empty item as equal to the separator
    public bool IsSeparator => ReferenceEquals(this, Separator);
}
