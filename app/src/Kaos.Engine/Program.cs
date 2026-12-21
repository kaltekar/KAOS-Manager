using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Engine.Host;
using Kaos.Engine.Pipe;
using Kaos.Engine.Tray;
using Kaos.Engine.Windows;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine;

internal static class Program
{
    private const string PipePrefix = "KAOS-Manager-";
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(5);
    private const int ReplaceWaitMs = 5000;

    [STAThread]
    private static int Main(string[] args)
    {
        Log.Init();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception; the engine stops.", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };

        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException e)
        {
            Log.Error("Bad command line: " + string.Join(' ', args), e);
            UserMessage.Show(e.Message + "\n\nOptions: --quit, --replace, --settings-root <folder>, --client-exe <name>", error: true);
            return 2;
        }
        UserMessage.IsTestInstance = options.IsTestInstance;

        // The settings folder (a pointer file may have moved it) and the log folder its app.json names.
        // Read once here: a change made in the settings app applies the next time the engine starts.
        string? locationNote = null;
        var settingsRoot = options.SettingsRoot ?? SettingsLocation.Resolve(SettingsStore.DefaultRoot, out locationNote);
        var logProblem = Log.Init(SettingsLocation.LogFolder(settingsRoot));
        if (logProblem is not null)
            Log.Warn(logProblem);
        if (locationNote is not null)
            Log.Warn(locationNote);
        Log.Info($"KAOS Manager engine {UserMessage.Version} starting (process {Environment.ProcessId}, arguments: {string.Join(' ', args)})");

        // A test copy (other settings folder or client program) gets its own pipe and mutex, so it can run next to the real one
        var suffix = options.IsTestInstance ? "-test" : "";
        var pipeName = PipeProtocol.PipeName + suffix;
        var user = PipeProtocol.PipeName.StartsWith(PipePrefix, StringComparison.Ordinal) ? PipeProtocol.PipeName[PipePrefix.Length..] : PipeProtocol.PipeName;
        using var mutex = new Mutex(false, $@"Local\KAOS-Manager-Engine-{user}{suffix}");

        if (!TryOwn(mutex, 0))
        {
            if (!options.Replace)
            {
                // Another copy runs: pass the request on to it. A plain start means the user wants the settings.
                Request request = options.Quit ? new QuitRequest { CloseSettings = true } : new OpenSettingsRequest();
                var response = Send(pipeName, request);
                Log.Info($"Already running; sent {request.GetType().Name}, answer: {Describe(response)}.");
                // --quit returns once the running copy has exited, so its exe can be replaced right after (the installer)
                if (options.Quit && response is OkResponse)
                {
                    var deadline = Environment.TickCount64 + ReplaceWaitMs;
                    if (TryOwn(mutex, ReplaceWaitMs))
                    {
                        mutex.ReleaseMutex();
                        WaitForOtherCopies(deadline);
                    }
                    else
                        Log.Warn("The running copy did not stop within 5 seconds.");
                }
                Log.Info("Exiting.");
                return 0;
            }
            var quit = Send(pipeName, new QuitRequest());
            Log.Info($"Replacing the running copy; quit answer: {Describe(quit)}.");
            if (!TryOwn(mutex, ReplaceWaitMs))
            {
                Log.Error("The running copy did not stop within 5 seconds; not starting.");
                UserMessage.Show("The running KAOS Manager did not close, so the new one can't start.", error: true);
                return 1;
            }
        }
        else if (options.Quit)
        {
            Log.Info("--quit: no running copy. Exiting.");
            mutex.ReleaseMutex();
            return 0;
        }

        try
        {
            return Run(options, pipeName);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static int Run(Options options, string pipeName)
    {
        DarkMenus.Enable();
        MainWindow? main = null;
        EngineHost? engine = null;
        try
        {
            try
            {
                main = new MainWindow();
                engine = new EngineHost(main, options, pipeName);
                engine.Start();
            }
            catch (Exception e)
            {
                Log.Error("The engine could not start.", e);
                UserMessage.Show("KAOS Manager could not start:\n\n" + e.Message, error: true);
                return 1;
            }

            while (true)
            {
                var result = GetMessageW(out var msg, 0, 0, 0);
                if (result == 0)
                    break; // WM_QUIT
                if (result < 0)
                {
                    Log.Error("GetMessage failed; the engine stops.");
                    return 1;
                }
                TranslateMessage(msg);
                DispatchMessageW(msg);
            }
            Log.Info("Exiting.");
            return 0;
        }
        finally
        {
            // The engine removes the tray icon and the thumbnails; the main window goes last, as everything posts to it
            engine?.Dispose();
            main?.Dispose();
        }
    }

    /// <summary>Takes the single-instance mutex. A copy that crashed leaves it abandoned, which counts as free.</summary>
    private static bool TryOwn(Mutex mutex, int timeoutMs)
    {
        try
        {
            return mutex.WaitOne(timeoutMs);
        }
        catch (AbandonedMutexException)
        {
            Log.Warn("The previous copy ended without releasing its mutex.");
            return true;
        }
    }

    /// <summary>
    /// Waits until no other process of this same exe, or of the settings app beside it, runs in this session: the
    /// running copy frees the mutex a moment before its process ends, and its exe stays locked until it has.
    /// </summary>
    private static void WaitForOtherCopies(long deadline)
    {
        var self = Environment.ProcessPath;
        if (self is null)
            return;
        WaitForExe(self, deadline);
        // The settings app next to it, closed by the quit request (unless it's asking about unsaved changes)
        WaitForExe(Path.Combine(Path.GetDirectoryName(self) ?? "", "KAOS-Manager-Settings.exe"), deadline);
    }

    private static void WaitForExe(string self, long deadline)
    {
        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        foreach (var process in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(self)))
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId || process.SessionId != session
                        || !string.Equals(process.MainModule?.FileName, self, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var left = (int)Math.Max(0, deadline - Environment.TickCount64);
                    if (!process.WaitForExit(left))
                        Log.Warn($"Process {process.Id} is still running.");
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // It ended while being looked at, or can't be inspected: nothing to wait for
                }
            }
        }
    }

    private static Response? Send(string pipeName, Request request) =>
        PipeClient.SendAsync(pipeName, request, "engine", PipeTimeout).GetAwaiter().GetResult();

    private static string Describe(Response? response) => response switch
    {
        null => "none",
        ErrorResponse e => "error: " + e.Message,
        _ => response.GetType().Name,
    };
}
