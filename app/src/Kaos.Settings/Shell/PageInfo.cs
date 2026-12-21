using System.Windows.Controls;
using Kaos.Settings.Pages.About;
using Kaos.Settings.Pages.AppWide;
using Kaos.Settings.Pages.Characters;
using Kaos.Settings.Pages.Groups;
using Kaos.Settings.Pages.Profiles;
using Kaos.Settings.Pages.Thumbnails;

namespace Kaos.Settings.Shell;

/// <summary>A page in the navigation: its key (for --page and <see cref="PageContext.Navigate"/>), title, icon and how to make it.</summary>
public sealed record PageInfo(string Key, string Title, string Glyph, Func<PageContext, UserControl> Create)
{
    /// <summary>Every page, in navigation order. Glyphs are Segoe Fluent Icons code points.</summary>
    public static IReadOnlyList<PageInfo> All { get; } =
    [
        new("profiles", "Profiles", "", c => new ProfilesPage(c)),
        new("thumbnails", "Thumbnails", "", c => new ThumbnailsPage(c)),
        new("characters", "Characters", "", c => new CharactersPage(c)),
        new("groups", "Groups", "", c => new GroupsPage(c)),
        new("app", "App settings", "\uE713", c => new AppSettingsPage(c)),
        new("about", "About", "", c => new AboutPage(c)),
    ];
}
