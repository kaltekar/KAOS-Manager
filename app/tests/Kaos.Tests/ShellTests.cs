using Kaos.Settings;
using Kaos.Settings.Shell;

namespace Kaos.Tests;

public sealed class ShellTests
{
    // ## Command line and single instance

    [Fact]
    public void The_normal_settings_folder_keeps_the_old_single_instance_names()
    {
        var options = AppOptions.Parse([]);

        Assert.False(options.IsTestInstance);
        Assert.Equal("", options.InstanceSuffix);
        Assert.Equal("", options.Suffix);
    }

    [Fact]
    public void Each_test_folder_has_its_own_single_instance_names()
    {
        var one = AppOptions.Parse(["--settings-root", @"C:\Temp\KaosTest\One"]);
        var two = AppOptions.Parse(["--settings-root", @"C:\Temp\KaosTest\Two"]);

        Assert.StartsWith("-test-", one.InstanceSuffix);
        Assert.NotEqual(one.InstanceSuffix, two.InstanceSuffix);
        // Both still talk to the test engine's pipe
        Assert.Equal(one.PipeName, two.PipeName);
        Assert.EndsWith("-test", one.PipeName);
    }

    [Fact]
    public void The_same_folder_written_another_way_is_the_same_instance()
    {
        Assert.Equal(AppOptions.FolderKey(@"C:\Temp\KaosTest\One"), AppOptions.FolderKey(@"c:\temp\kaosTest\one\"));
        Assert.Equal(12, AppOptions.FolderKey(@"C:\Temp\KaosTest\One").Length);
    }

    [Theory]
    [InlineData("--page", "groups")]
    [InlineData("--settings-root", @"C:\Temp\KaosTest\One")]
    public void Options_are_read(string option, string value)
    {
        var options = AppOptions.Parse([option, value]);

        Assert.Equal(value, option == "--page" ? options.Page : options.SettingsRoot);
    }

    [Fact]
    public void An_unknown_option_is_refused() => Assert.Throws<ArgumentException>(() => AppOptions.Parse(["--nope"]));

    // ## Pages

    [Fact]
    public void Every_page_has_a_key_for_the_page_option()
    {
        Assert.Equal(["profiles", "thumbnails", "characters", "groups", "app", "about"], PageInfo.All.Select(p => p.Key));
        Assert.All(PageInfo.All, p => Assert.False(string.IsNullOrWhiteSpace(p.Title)));
    }
}
