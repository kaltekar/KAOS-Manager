using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Kaos.Settings.Pages.AppWide;

/// <summary>What the App settings page's folder rows do outside the window; the page uses the real ones, tests answer in code.</summary>
public interface IFolderActions
{
    /// <summary>Asks for a folder, starting in <paramref name="initialFolder"/>. Null when cancelled.</summary>
    string? PickFolder(string title, string initialFolder);

    /// <summary>Shows a folder in File Explorer.</summary>
    void OpenFolder(string folder);

    /// <summary>
    /// Starts everything again on the settings folder the pointer file now names: the engine (when it was
    /// running) and this window, which then closes.
    /// </summary>
    void Restart(bool restartEngine);
}

/// <summary>The real folder dialog, Explorer and restart.</summary>
public sealed class FolderActions : IFolderActions
{
    private const string EngineExe = "KAOS-Manager.exe";

    public string? PickFolder(string title, string initialFolder)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (Directory.Exists(initialFolder))
            dialog.InitialDirectory = initialFolder;
        return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FolderName : null;
    }

    public void OpenFolder(string folder) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { ArgumentList = { folder }, UseShellExecute = false })?.Dispose();

    /// <remarks>
    /// The engine is started with --replace, which closes the running one and takes its place; it reads the
    /// pointer file as it starts. This window starts a copy of itself that waits (--after) for this process
    /// to end before taking the single-instance names, then closes.
    /// </remarks>
    public void Restart(bool restartEngine)
    {
        var folder = AppContext.BaseDirectory;
        var engine = Path.Combine(folder, EngineExe);
        if (restartEngine && File.Exists(engine))
        {
            AppLog.Info("Restarting the engine for the new settings folder.");
            Process.Start(new ProcessStartInfo(engine) { ArgumentList = { "--replace" }, UseShellExecute = false, WorkingDirectory = folder })?.Dispose();
        }
        if (Environment.ProcessPath is { } self)
        {
            AppLog.Info("Restarting the settings window for the new settings folder.");
            Process.Start(new ProcessStartInfo(self)
            {
                ArgumentList = { "--page", "app", "--after", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) },
                UseShellExecute = false,
                WorkingDirectory = folder,
            })?.Dispose();
        }
        Application.Current?.Shutdown();
    }
}
