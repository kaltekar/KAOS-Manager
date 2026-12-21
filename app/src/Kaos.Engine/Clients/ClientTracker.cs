using System.Runtime.InteropServices;
using Kaos.Engine.Windows;
using static Kaos.Engine.Native.Win32;

namespace Kaos.Engine.Clients;

/// <summary>
/// Finds the EVE client windows and reports when they appear, close, log in or out, minimize or get focus.
/// It runs on WinEvent hooks instead of polling. The hooks are out-of-context, so Windows delivers them
/// through the message loop of the thread that installed them (the main thread), and every event of this
/// class is raised there. A slow sweep catches whatever the hooks miss.
/// </summary>
internal sealed unsafe class ClientTracker : IDisposable
{
    private const int SweepIntervalMs = 5000;
    // Process ids get reused, so what we know about them is thrown away now and then
    private const int ProcessCacheSweeps = 12;
    private const uint HookFlags = WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS;

    // The WinEvent callback is a static method, so it finds its tracker through here. There is only ever one.
    private static ClientTracker? s_instance;

    private readonly MainWindow _main;
    private readonly string _clientExe;
    private readonly Dictionary<nint, EveClient> _clients = [];
    private readonly Dictionary<uint, ProcessNameHook> _nameHooks = [];
    private readonly Dictionary<uint, bool> _processCache = [];
    private readonly List<nint> _candidates = [];
    private readonly List<nint> _globalHooks = [];
    // Rebuilt when a client comes or goes, so callers can loop over it while events change the set
    private EveClient[] _snapshot = [];
    private nuint _sweepTimer;
    private int _sweeps;
    private bool _started, _disposed;

    /// <summary>
    /// The name-change hook of one EVE process. Hooking per process keeps the many name changes of other
    /// applications (browsers send lots of them) from ever reaching us.
    /// </summary>
    private sealed class ProcessNameHook(nint handle)
    {
        public nint Handle { get; } = handle;
        public int Clients { get; set; }
    }

    public event Action<EveClient>? Added;
    public event Action<EveClient>? Removed;
    /// <summary>A client's character changed: (client, previous character).</summary>
    public event Action<EveClient, string>? Renamed;
    /// <summary>Any foreground change, with the new foreground window (any application's).</summary>
    public event Action<nint>? ForegroundChanged;
    public event Action<EveClient, bool>? MinimizedChanged;

    public ClientTracker(MainWindow main, string clientExe)
    {
        _main = main;
        _clientExe = clientExe;
    }

    public IReadOnlyCollection<EveClient> Clients => _snapshot;

    /// <summary>The foreground window of any application. Asked live: our own process's events are not reported by the hooks.</summary>
    public nint Foreground => GetForegroundWindow();

    /// <summary>The foreground window if it's a client that isn't minimized.</summary>
    public EveClient? ForegroundClient
    {
        get
        {
            var hwnd = GetForegroundWindow();
            return _clients.TryGetValue(hwnd, out var client) && !IsIconic(hwnd) ? client : null;
        }
    }

    /// <summary>
    /// The client highest in the z-order that isn't minimized: the one used most recently while another
    /// program is in front. Null when there's none.
    /// </summary>
    public EveClient? TopmostClient
    {
        get
        {
            for (var hwnd = GetTopWindow(0); hwnd != 0; hwnd = GetWindow(hwnd, GW_HWNDNEXT))
            {
                if (_clients.TryGetValue(hwnd, out var client) && !IsIconic(hwnd))
                    return client;
            }
            return null;
        }
    }

    public EveClient? Find(nint hwnd) => _clients.GetValueOrDefault(hwnd);

    public EveClient? FindByCharacter(string name)
    {
        if (name.Length == 0)
            return null;
        foreach (var client in _snapshot)
            if (string.Equals(client.Character, name, StringComparison.OrdinalIgnoreCase))
                return client;
        return null;
    }

    /// <summary>
    /// Installs the hooks and raises <see cref="Added"/> for every client that already exists. Call it on
    /// the main thread: the hooks deliver their events to the thread that installs them.
    /// </summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
            throw new InvalidOperationException("ClientTracker is already started.");
        _started = true;
        s_instance = this;

        // Hooks first, so a window that appears during the first enumeration isn't missed. Handling a
        // window twice is harmless: Refresh only acts on changes.
        InstallGlobalHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND);
        InstallGlobalHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        InstallGlobalHook(EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE);

        Sweep();
        _sweepTimer = _main.StartTimer(SweepIntervalMs, Sweep, repeat: true);
    }

    private void InstallGlobalHook(uint min, uint max)
    {
        var hook = SetWinEventHook(min, max, 0, &OnWinEvent, 0, 0, HookFlags);
        if (hook == 0)
            throw new InvalidOperationException($"SetWinEventHook 0x{min:X}..0x{max:X} failed");
        _globalHooks.Add(hook);
    }

    [UnmanagedCallersOnly]
    private static void OnWinEvent(nint hook, uint eventId, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        // An exception that escapes into Windows ends the process
        try
        {
            s_instance?.HandleEvent(eventId, hwnd, idObject, idChild);
        }
        catch (Exception e)
        {
            Log.Error($"ClientTracker WinEvent 0x{eventId:X}", e);
        }
    }

    private void HandleEvent(uint eventId, nint hwnd, int idObject, int idChild)
    {
        // Only events about a window as a whole; the hooks also report every child object
        if (_disposed || hwnd == 0 || idObject != OBJID_WINDOW || idChild != CHILDID_SELF)
            return;

        switch (eventId)
        {
            case EVENT_SYSTEM_FOREGROUND:
                // The client may have been missed, and has to be known before anyone is told it's in front
                if (!_clients.ContainsKey(hwnd))
                    Refresh(hwnd);
                ForegroundChanged?.Invoke(hwnd);
                break;
            case EVENT_SYSTEM_MINIMIZESTART:
            case EVENT_SYSTEM_MINIMIZEEND:
                if (_clients.TryGetValue(hwnd, out var minimizing))
                    MinimizedChanged?.Invoke(minimizing, eventId == EVENT_SYSTEM_MINIMIZESTART);
                break;
            case EVENT_OBJECT_CREATE:
            case EVENT_OBJECT_SHOW:
            case EVENT_OBJECT_NAMECHANGE:
                Refresh(hwnd);
                break;
            case EVENT_OBJECT_DESTROY:
            case EVENT_OBJECT_HIDE:
                // The window may no longer be valid, so this only looks at what is already known
                if (_clients.TryGetValue(hwnd, out var gone))
                    Remove(gone);
                break;
        }
    }

    /// <summary>
    /// Brings what we know about one window up to date: adds it when it has become a client, removes it
    /// when it has stopped being one, and reports a changed character.
    /// </summary>
    private void Refresh(nint hwnd)
    {
        if (!TryReadClient(hwnd, out var processId, out var title, out var character))
        {
            if (_clients.TryGetValue(hwnd, out var stale))
                Remove(stale);
            return;
        }

        if (_clients.TryGetValue(hwnd, out var client))
        {
            if (title == client.Title)
                return;
            var previous = client.Update(title, character);
            if (!string.Equals(previous, character, StringComparison.Ordinal))
                Renamed?.Invoke(client, previous);
            return;
        }

        client = new EveClient(hwnd, processId, title, character);
        _clients[hwnd] = client;
        _snapshot = [.. _clients.Values];
        AddNameHook(client);
        Log.Info($"Client found: {client}");
        Added?.Invoke(client);
    }

    private void Remove(EveClient client)
    {
        if (!_clients.Remove(client.Hwnd))
            return;
        _snapshot = [.. _clients.Values];
        RemoveNameHook(client);
        Log.Info($"Client gone: {client}");
        Removed?.Invoke(client);
    }

    // The cheap checks come first: this runs for every window Windows creates or shows
    private bool TryReadClient(nint hwnd, out uint processId, out string title, out string character)
    {
        title = "";
        character = "";
        processId = 0;
        if (!IsWindowVisible(hwnd) || GetAncestor(hwnd, GA_ROOT) != hwnd)
            return false;
        if (GetWindowThreadProcessId(hwnd, out processId) == 0 || !IsClientProcess(processId))
            return false;

        char* buffer = stackalloc char[256];
        var length = GetWindowTextW(hwnd, buffer, 256);
        title = length > 0 ? new string(buffer, 0, length) : "";
        return EveClient.TryParseTitle(title, out character);
    }

    private bool IsClientProcess(uint processId)
    {
        if (_processCache.TryGetValue(processId, out var known))
            return known;
        var result = ProcessImageMatches(processId);
        _processCache[processId] = result;
        return result;
    }

    private bool ProcessImageMatches(uint processId)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
            return false;
        try
        {
            char* buffer = stackalloc char[1024];
            uint size = 1024;
            if (!QueryFullProcessImageNameW(process, 0, buffer, ref size))
                return false;
            var path = new ReadOnlySpan<char>(buffer, (int)size);
            return Path.GetFileName(path).Equals(_clientExe, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private void AddNameHook(EveClient client)
    {
        if (!_nameHooks.TryGetValue(client.ProcessId, out var hook))
        {
            var handle = SetWinEventHook(EVENT_OBJECT_NAMECHANGE, EVENT_OBJECT_NAMECHANGE, 0, &OnWinEvent, client.ProcessId, 0, HookFlags);
            if (handle == 0)
                Log.Warn($"Name-change hook for process {client.ProcessId} failed; the sweep will notice log-ins instead");
            hook = _nameHooks[client.ProcessId] = new ProcessNameHook(handle);
        }
        hook.Clients++;
    }

    private void RemoveNameHook(EveClient client)
    {
        if (!_nameHooks.TryGetValue(client.ProcessId, out var hook) || --hook.Clients > 0)
            return;
        _nameHooks.Remove(client.ProcessId);
        if (hook.Handle != 0)
            UnhookWinEvent(hook.Handle);
    }

    /// <summary>
    /// Looks at every top-level window once. The hooks do the real work; this finds clients they missed,
    /// removes clients that vanished without an event, and catches title changes that went unnoticed.
    /// </summary>
    private void Sweep()
    {
        if (_disposed)
            return;
        if (++_sweeps % ProcessCacheSweeps == 0)
            _processCache.Clear();

        // The enumeration only collects: reacting to a client (which creates windows) inside the callback is asking for trouble
        _candidates.Clear();
        EnumWindows(&EnumWindowsProc, 0);

        foreach (var hwnd in _candidates)
            Guard(() => Refresh(hwnd), "ClientTracker sweep");
        // A client that isn't among the candidates is gone, hidden or no longer in the EVE process
        foreach (var client in _snapshot)
            if (!_candidates.Contains(client.Hwnd))
                Guard(() => Remove(client), "ClientTracker sweep");
    }

    [UnmanagedCallersOnly]
    private static int EnumWindowsProc(nint hwnd, nint param)
    {
        try
        {
            var tracker = s_instance;
            if (tracker is not null && IsWindowVisible(hwnd) && GetWindowThreadProcessId(hwnd, out var processId) != 0 && tracker.IsClientProcess(processId))
                tracker._candidates.Add(hwnd);
        }
        catch (Exception e)
        {
            Log.Error("ClientTracker EnumWindows", e);
        }
        return 1; // keep going
    }

    private static void Guard(Action action, string where) => NativeWindow.Guard(action, where);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _main.StopTimer(_sweepTimer);
        foreach (var hook in _globalHooks)
            UnhookWinEvent(hook);
        _globalHooks.Clear();
        foreach (var hook in _nameHooks.Values)
            if (hook.Handle != 0)
                UnhookWinEvent(hook.Handle);
        _nameHooks.Clear();
        if (ReferenceEquals(s_instance, this))
            s_instance = null;
    }
}
