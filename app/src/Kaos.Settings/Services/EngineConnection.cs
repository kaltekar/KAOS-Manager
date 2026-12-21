using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;

namespace Kaos.Settings.Services;

/// <summary>
/// Keeps a connection to the engine's pipe: says hello, subscribes to events and reads the state, and
/// while the engine isn't running tries again every few seconds. Properties change and events are raised
/// on the synchronization context it was created on (the UI thread in the app).
/// </summary>
public sealed class EngineConnection : ObservableObject, IEngineConnection, IDisposable
{
    public const string NotRunningMessage = "The engine isn't running.";
    public const string RunningStatus = "Engine running";
    public const string NotRunningStatus = "Engine not running";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    // A recording request is answered when the keys are pressed: allow for the engine's own timeout and then some
    private static readonly TimeSpan RecordAnswerMargin = TimeSpan.FromSeconds(5);

    private readonly string _pipeName;
    private readonly TimeSpan _retryInterval;
    private readonly SynchronizationContext? _context;
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _firstAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private EnginePipeClient? _client;
    private bool _loggedNotRunning;

    private bool _isConnected;
    private string _engineVersion = "";
    private string? _currentProfile;
    private IReadOnlyList<string> _profiles = [];
    private IReadOnlyList<string> _onlineCharacters = [];
    private bool _suspended;
    private bool _previewsPaused;

    /// <param name="pipeName">The engine's pipe, see <see cref="AppOptions.PipeName"/>.</param>
    /// <param name="retryInterval">How long to wait between attempts while the engine isn't running; 3 seconds by default.</param>
    public EngineConnection(string pipeName, TimeSpan? retryInterval = null)
    {
        _pipeName = pipeName;
        _retryInterval = retryInterval ?? TimeSpan.FromSeconds(3);
        _context = SynchronizationContext.Current;
    }

    public bool IsConnected
    {
        get => _isConnected;
        private set
        {
            if (SetProperty(ref _isConnected, value))
                OnPropertyChanged(nameof(StatusText));
        }
    }

    public string EngineVersion { get => _engineVersion; private set => SetProperty(ref _engineVersion, value); }

    public string? CurrentProfile
    {
        get => _currentProfile;
        private set
        {
            if (SetProperty(ref _currentProfile, value))
                OnPropertyChanged(nameof(StatusText));
        }
    }

    public IReadOnlyList<string> Profiles { get => _profiles; private set => SetProperty(ref _profiles, value); }

    public IReadOnlyList<string> OnlineCharacters { get => _onlineCharacters; private set => SetProperty(ref _onlineCharacters, value); }

    public bool Suspended { get => _suspended; private set => SetProperty(ref _suspended, value); }

    public bool PreviewsPaused { get => _previewsPaused; private set => SetProperty(ref _previewsPaused, value); }

    public string StatusText => IsConnected ? RunningStatus : NotRunningStatus;

    /// <summary>Completes once the first attempt to connect has succeeded or failed, so start-up can pick the engine's profile.</summary>
    public Task FirstAttempt => _firstAttempt.Task;

    public event EventHandler<string?>? SettingsChanged;

    public event EventHandler<LayoutTarget>? LayoutChanged;
    public event EventHandler? Exiting;

    /// <summary>Starts connecting in the background. Call once, on the thread events should be raised on.</summary>
    public void Start() => _ = RunAsync();

    public async Task RefreshAsync()
    {
        if (_client is not { IsConnected: true } client)
            return;
        try
        {
            if (await client.SendAsync(new GetStateRequest(), RequestTimeout) is StateResponse state)
                Post(() => ApplyState(state.State));
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            AppLog.Warn("Reading the engine's state failed: " + e.Message);
        }
    }

    public Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true) =>
        RequestAsync(new SwitchProfileRequest { Profile = profile, RestoreClients = restoreClients ? null : false });

    public Task<string?> ReloadAsync() => RequestAsync(new ReloadRequest());

    public async Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation)
    {
        var (response, error) = await SendAsync(new LayoutRequest { Target = target, Operation = operation }, RequestTimeout);
        return response switch
        {
            LayoutResponse layout => new LayoutResult(null, layout.Changed),
            ErrorResponse e => new LayoutResult(e.Message, false),
            _ => new LayoutResult(error, false),
        };
    }

    public async Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null)
    {
        var ms = (int)Math.Clamp(timeout.TotalMilliseconds, RecordHotkeyRequest.MinTimeoutMs, RecordHotkeyRequest.MaxTimeoutMs);
        var (response, error) = await SendAsync(new RecordHotkeyRequest { TimeoutMs = ms, StopArea = stopArea }, TimeSpan.FromMilliseconds(ms) + RecordAnswerMargin);
        return response switch
        {
            RecordedResponse recorded => new RecordResult(recorded.Hotkey, null),
            ErrorResponse e => new RecordResult(null, e.Message),
            _ => new RecordResult(null, error),
        };
    }

    public Task CancelRecordAsync() => RequestAsync(new CancelRecordRequest());

    public Task<string?> RunActionAsync(BindingAction action) => RequestAsync(new RunActionRequest { Action = action });

    public void Dispose()
    {
        if (_stop.IsCancellationRequested)
            return;
        _stop.Cancel();
        _client?.Dispose();
    }

    private async Task<string?> RequestAsync(Request request)
    {
        var (response, error) = await SendAsync(request, RequestTimeout);
        return response is ErrorResponse e ? e.Message : error;
    }

    /// <summary>The response, or null and why there is none.</summary>
    private async Task<(Response? Response, string? Error)> SendAsync(Request request, TimeSpan timeout)
    {
        if (_client is not { IsConnected: true } client)
            return (null, NotRunningMessage);
        try
        {
            return (await client.SendAsync(request, timeout), null);
        }
        catch (TimeoutException e)
        {
            AppLog.Warn(e.Message);
            return (null, e.Message);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            return (null, "The connection to the engine was lost.");
        }
    }

    private async Task RunAsync()
    {
        var token = _stop.Token;
        while (!token.IsCancellationRequested)
        {
            EnginePipeClient? client = null;
            try
            {
                client = await EnginePipeClient.ConnectAsync(_pipeName, "settings", ConnectTimeout, token);
                var connected = client;
                connected.EventReceived += e => Post(() => OnEvent(connected, e));
                await client.SendAsync(new SubscribeRequest(), RequestTimeout, token);
                if (await client.SendAsync(new GetStateRequest(), RequestTimeout, token) is not StateResponse state)
                    throw new EnginePipeException("The engine did not send its state.");

                await SwitchToContextAsync();
                _client = client;
                ApplyState(state.State);
                EngineVersion = client.AppVersion;
                IsConnected = true;
                _loggedNotRunning = false;
                AppLog.Info($"Connected to the engine {client.AppVersion} on {_pipeName}.");
                _firstAttempt.TrySetResult();

                var error = await client.Closed.WaitAsync(token);
                AppLog.Info("The connection to the engine closed" + (error is null ? "." : ": " + error.Message));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                // Logged once per stretch of the engine not running, not every few seconds
                if (!_loggedNotRunning)
                {
                    AppLog.Info($"No engine on {_pipeName}: {e.Message}");
                    _loggedNotRunning = true;
                }
            }
            finally
            {
                if (client is not null)
                    await client.DisposeAsync();
            }

            await SwitchToContextAsync();
            if (_client is not null)
            {
                _client = null;
                SetDisconnected();
            }
            _firstAttempt.TrySetResult();
            try
            {
                await Task.Delay(_retryInterval, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private void SetDisconnected()
    {
        IsConnected = false;
        EngineVersion = "";
        CurrentProfile = null;
        Profiles = [];
        OnlineCharacters = [];
        Suspended = false;
        PreviewsPaused = false;
    }

    private void ApplyState(EngineState state)
    {
        CurrentProfile = state.Profile;
        Profiles = state.Profiles.ToArray();
        OnlineCharacters = Sorted(state.OnlineCharacters);
        Suspended = state.Suspended;
        PreviewsPaused = state.PreviewsPaused;
    }

    private void OnEvent(EnginePipeClient from, PipeEvent e)
    {
        // An event from a connection that has since been replaced is stale
        if (!ReferenceEquals(from, _client))
            return;
        switch (e)
        {
            case ProfileChangedEvent p:
                CurrentProfile = p.Profile;
                _ = RefreshAsync();
                break;
            case CharacterOnlineEvent online:
                OnlineCharacters = Sorted(OnlineCharacters.Append(online.Character));
                break;
            case CharacterOfflineEvent offline:
                OnlineCharacters = OnlineCharacters.Where(c => !string.Equals(c, offline.Character, StringComparison.OrdinalIgnoreCase)).ToArray();
                break;
            case SuspendedChangedEvent s:
                Suspended = s.Suspended;
                break;
            case SettingsChangedEvent changed:
                // Pausing previews from a hotkey or the tray is also saved this way
                _ = RefreshAsync();
                SettingsChanged?.Invoke(this, changed.Profile);
                break;
            case LayoutChangedEvent layout:
                LayoutChanged?.Invoke(this, layout.Target);
                break;
            case ExitingEvent:
                Exiting?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private static string[] Sorted(IEnumerable<string> names) =>
        names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    private void Post(Action action)
    {
        if (_context is null)
            action();
        else
            _context.Post(_ => action(), null);
    }

    /// <summary>Continues on the context the connection was created on (a no-op when it's already there or there is none).</summary>
    private Task SwitchToContextAsync()
    {
        if (_context is null || SynchronizationContext.Current == _context)
            return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.None);
        _context.Post(_ => done.SetResult(), null);
        return done.Task;
    }
}
