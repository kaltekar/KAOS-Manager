using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Kaos.Settings;

/// <summary>
/// One settings window per Windows user. The first start owns a named mutex and waits on a named event;
/// a second start sets the event, which brings the first window to the front, and exits.
/// </summary>
internal sealed partial class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _wait;
    private bool _owned;

    public SingleInstance(string suffix)
    {
        var user = WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        _mutex = new Mutex(false, $@"Local\KAOS-Manager-Settings-{user}{suffix}");
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\KAOS-Manager-Settings-Show-{user}{suffix}");
    }

    /// <summary>Takes the mutex. False when another settings window is already open.</summary>
    public bool TryOwn()
    {
        try
        {
            _owned = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            _owned = true; // the previous window crashed: the mutex is ours now
        }
        return _owned;
    }

    /// <summary>
    /// Asks the open window to come to the front. It may take the foreground, which this process is allowed
    /// to hand on: only to that window's process (another settings process in this session), never to any.
    /// </summary>
    public void SignalFirstInstance()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                if (other.Id != self.Id && other.SessionId == self.SessionId)
                    AllowSetForegroundWindow(other.Id);
            }
        }
        _show.Set();
    }

    /// <summary>Calls <paramref name="show"/> on a pool thread each time another start asks for the window.</summary>
    public void ListenForSignals(Action show) =>
        _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _wait?.Unregister(null);
        if (_owned)
        {
            _mutex.ReleaseMutex();
            _owned = false;
        }
        _mutex.Dispose();
        _show.Dispose();
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int processId);
}
