using System.Reflection;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine;

/// <summary>Message boxes for the user, and the name and version they show.</summary>
internal static class UserMessage
{
    /// <summary>Set at start-up for a test copy (other settings folder or client program), so its messages can't be taken for the real one's.</summary>
    public static bool IsTestInstance { get; set; }

    public static string Caption => IsTestInstance ? "KAOS Manager (test)" : "KAOS Manager";

    /// <summary>The app version without the source revision the build appends after a "+".</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary>Shows a message and waits until it's closed. Only for start-up and shutdown, before or after the message loop runs.</summary>
    public static void Show(string text, bool error = false) =>
        MessageBoxW(0, text, Caption, (error ? MB_ICONERROR : MB_ICONWARNING) | MB_SETFOREGROUND | MB_TOPMOST);

    /// <summary>
    /// Shows a message from a thread of its own and returns at once. A message box on the main thread
    /// would run its own message loop there, so pipe requests and timers would be handled in the middle of
    /// whatever showed it, and a pipe client would wait for its answer until the box was closed.
    /// </summary>
    public static void ShowInBackground(string text, bool error = false)
    {
        var thread = new Thread(() => Show(text, error)) { IsBackground = true, Name = "Message box" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private static string ReadVersion()
    {
        var version = typeof(UserMessage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }
}
