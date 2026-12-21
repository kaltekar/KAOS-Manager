using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.About;

/// <summary>The About page: version, engine status, credits and licence. The folders are on the App settings page.</summary>
public sealed class AboutPageViewModel : PageViewModelBase
{
    public const string ProjectUrl = "https://github.com/kaltekar/KAOS-Manager";
    public const string LicenseUrl = ProjectUrl + "/blob/main/LICENSE";
    public const string UpstreamUrl = "https://github.com/g0nzo83/EVE-X-Preview";

    private readonly Action<string> _openLink;

    public AboutPageViewModel(PageContext context) : this(context, OpenInBrowser) { }

    /// <param name="openLink">Opens a web address (tests replace it).</param>
    public AboutPageViewModel(PageContext context, Action<string> openLink) : base(context)
    {
        _openLink = openLink;
        OpenLinkCommand = new RelayCommand<string>(url =>
        {
            if (!string.IsNullOrEmpty(url))
                _openLink(url);
        });
        Engine.PropertyChanged += OnEnginePropertyChanged;
    }

    public static string AppName => "KAOS Manager";

    public static string Tagline => "An ALTernative to KAOS.";

    /// <summary>The settings app's version, without the source revision the build appends after a "+".</summary>
    public static string Version { get; } = ReadVersion();

    public static string Copyright { get; } =
        typeof(AboutPageViewModel).Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

    public string EngineStatus =>
        !Engine.IsConnected ? "Not running. Changes are saved to the files and used when it starts."
        : string.IsNullOrEmpty(Engine.EngineVersion) ? $"Running, using the profile \"{Engine.CurrentProfile}\"."
        : $"Running, version {Engine.EngineVersion}, using the profile \"{Engine.CurrentProfile}\".";

    public bool EngineRunning => Engine.IsConnected;

    public IRelayCommand<string> OpenLinkCommand { get; }

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Engine.IsConnected) or nameof(Engine.EngineVersion) or nameof(Engine.CurrentProfile))
        {
            OnPropertyChanged(nameof(EngineStatus));
            OnPropertyChanged(nameof(EngineRunning));
        }
    }

    private static string ReadVersion()
    {
        var version = typeof(AboutPageViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }

    private static void OpenInBrowser(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
}
