using System.Windows;
using System.Windows.Threading;
using Kaos.Settings.Editing;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Settings;

public partial class App : Application
{
    private SingleInstance? _instance;
    private EngineConnection? _engine;
    private ShellWindow? _window;

    /// <summary>Services for code that isn't handed a <see cref="PageContext"/> (the shared controls). Set once at start-up.</summary>
    public static PageContext? Services { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Controls.ClickToSelect.Register();
        AppLog.Init();
        DispatcherUnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };

        AppOptions options;
        try
        {
            options = AppOptions.Parse(e.Args);
        }
        catch (ArgumentException error)
        {
            MessageBox.Show(error.Message + "\n\nOptions: --settings-root <folder>, --page <name>, --after <process id>", "KAOS Manager settings",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
            return;
        }
        AppLog.Info($"Settings app {VersionText} starting (process {Environment.ProcessId}, arguments: {string.Join(' ', e.Args)})");

        // Restarting after the settings folder moved: the old window lets go of the single-instance names first
        if (options.AfterProcess is { } previous)
            WaitForExit(previous);

        _instance = new SingleInstance(options.InstanceSuffix);
        if (!_instance.TryOwn())
        {
            AppLog.Info("Another settings window is open: bringing it to the front and exiting.");
            _instance.SignalFirstInstance();
            _instance.Dispose();
            _instance = null;
            Shutdown(0);
            return;
        }

        try
        {
            var store = options.CreateStore(out var locationNote);
            // The log folder app.json names; read once, so a change applies the next time the window opens
            if (AppLog.Init(Core.Settings.SettingsLocation.LogFolder(store.Root)) is { } logProblem)
                AppLog.Warn(logProblem);
            if (locationNote is not null)
                AppLog.Warn(locationNote);
            AppLog.Info($"Settings folder: {store.Root}; pipe: {options.PipeName}");
            _engine = new EngineConnection(options.PipeName);
            _engine.Start();
            // Wait briefly for the engine, so the window opens on the profile it's using
            await _engine.FirstAttempt.WaitAsync(TimeSpan.FromSeconds(3)).ContinueWith(_ => { }, TaskScheduler.Default);

            var prompts = new PromptService();
            var session = new EditingSession(store, _engine, prompts);
            var window = new ShellWindow();
            Services = new PageContext(session, _engine, prompts, store, options, window.Navigate);
            window.Initialize(Services, options.Page);
            MainWindow = _window = window;
            window.Show();
            _instance.ListenForSignals(() => Dispatcher.BeginInvoke(() =>
            {
                if (WindowIsGone)
                    ExitNow("Asked to show the window after it closed: exiting, so the next start opens a new one.");
                window.BringToFront();
            }));
        }
        catch (Exception error)
        {
            AppLog.Error("The settings window could not start.", error);
            MessageBox.Show("The settings window could not start:\n\n" + error.Message, "KAOS Manager settings",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static void WaitForExit(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            if (!process.WaitForExit(TimeSpan.FromSeconds(10)))
                AppLog.Warn($"Process {processId} is still running; starting anyway.");
        }
        catch (ArgumentException)
        {
            // Already gone
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            AppLog.Warn($"Can't wait for process {processId}: {error.Message}");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _engine?.Dispose();
        _instance?.Dispose();
        AppLog.Info("Exiting.");
        base.OnExit(e);
    }

    /// <summary>The app version without the source revision the build appends after a "+".</summary>
    public static string VersionText { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var version = typeof(App).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "";
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }

    /// <summary>
    /// True once the window has closed (or lost its native window). The process should be ending then; if shutting
    /// down failed (an exe replaced by an update while it ran, say), it would otherwise live on without a window and
    /// keep the single-instance lock, so every later start would only signal it.
    /// </summary>
    private bool WindowIsGone => _window is { } window && (window.IsClosed || PresentationSource.FromVisual(window) is null);

    private static void ExitNow(string reason)
    {
        AppLog.Warn(reason);
        Environment.Exit(1);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("Unhandled exception.", e.Exception);
        if (WindowIsGone)
            ExitNow("The window has closed: exiting.");
        MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message + "\n\nThe details are in the log: " + AppLog.Directory,
            "KAOS Manager settings", MessageBoxButton.OK, MessageBoxImage.Error);
        // Keep the window open, so unsaved changes can still be saved
        e.Handled = true;
    }
}
