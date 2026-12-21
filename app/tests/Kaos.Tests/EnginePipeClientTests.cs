using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Engine.Pipe;
using Kaos.Settings.Services;

namespace Kaos.Tests;

/// <summary>The lasting pipe client and the settings app's engine connection, against the engine's own pipe server.</summary>
public sealed class EnginePipeClientTests : IAsyncDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _pipeName = "KaosTest-" + Guid.NewGuid().ToString("N");
    private readonly List<IDisposable> _disposables = [];
    private readonly List<IAsyncDisposable> _asyncDisposables = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var disposable in _asyncDisposables)
            await disposable.DisposeAsync();
        foreach (var disposable in _disposables)
            disposable.Dispose();
    }

    private PipeServer StartServer(Func<Request, Task<Response>>? handle = null)
    {
        var server = new PipeServer(_pipeName, "9.8.7", handle ?? (_ => Task.FromResult<Response>(new OkResponse())));
        _disposables.Add(server);
        server.Start();
        return server;
    }

    private async Task<EnginePipeClient> ConnectAsync()
    {
        var client = await EnginePipeClient.ConnectAsync(_pipeName, "test", Wait);
        _asyncDisposables.Add(client);
        return client;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("The condition did not come true in time.");
            await Task.Delay(20);
        }
    }

    /// <summary>
    /// A started connection with no synchronization context, so its events are raised in order on the reading
    /// thread (xUnit's own context runs posted work in parallel).
    /// </summary>
    private static EngineConnection StartConnection(string pipeName, TimeSpan? retryInterval = null)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var engine = new EngineConnection(pipeName, retryInterval);
            engine.Start();
            return engine;
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static StateResponse State(string profile, params string[] online) => new()
    {
        State = new EngineState { Profile = profile, Profiles = ["Mining", "Pvp"], OnlineCharacters = [.. online], Suspended = false },
    };

    // ## EnginePipeClient

    [Fact]
    public async Task Connecting_says_hello_and_keeps_the_engine_version()
    {
        StartServer();

        var client = await ConnectAsync();

        Assert.True(client.IsConnected);
        Assert.Equal("9.8.7", client.AppVersion);
    }

    [Fact]
    public async Task Connecting_with_no_engine_times_out()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => EnginePipeClient.ConnectAsync(_pipeName, "test", TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task Responses_are_matched_to_their_requests_by_id()
    {
        var recording = new TaskCompletionSource<Response>();
        StartServer(request => request switch
        {
            // Answered later, after the request sent after it
            RecordHotkeyRequest => recording.Task,
            GetStateRequest => Task.FromResult<Response>(State("Mining")),
            _ => Task.FromResult<Response>(new OkResponse()),
        });
        var client = await ConnectAsync();

        var record = client.SendAsync(new RecordHotkeyRequest(), Wait);
        var state = await client.SendAsync(new GetStateRequest(), Wait);
        Assert.False(record.IsCompleted);
        recording.SetResult(new RecordedResponse { Hotkey = Hotkey.Parse("Ctrl + F1") });

        Assert.Equal("Mining", Assert.IsType<StateResponse>(state).State.Profile);
        Assert.Equal("Ctrl + F1", Assert.IsType<RecordedResponse>(await record).Hotkey?.ToString());
    }

    [Fact]
    public async Task Error_responses_are_returned_not_thrown()
    {
        StartServer(_ => Task.FromResult<Response>(new ErrorResponse { Message = "No such profile." }));
        var client = await ConnectAsync();

        var response = await client.SendAsync(new SwitchProfileRequest { Profile = "Nope" }, Wait);

        Assert.Equal("No such profile.", Assert.IsType<ErrorResponse>(response).Message);
    }

    [Fact]
    public async Task Events_arrive_after_subscribing()
    {
        var server = StartServer();
        var client = await ConnectAsync();
        var received = new TaskCompletionSource<PipeEvent>();
        client.EventReceived += e => received.TrySetResult(e);

        await client.SendAsync(new SubscribeRequest(), Wait);
        server.Broadcast(new SettingsChangedEvent { Profile = "Mining" });

        var e = await received.Task.WaitAsync(Wait);
        Assert.Equal("Mining", Assert.IsType<SettingsChangedEvent>(e).Profile);
    }

    [Fact]
    public async Task A_request_without_an_answer_times_out()
    {
        var never = new TaskCompletionSource<Response>();
        StartServer(_ => never.Task);
        var client = await ConnectAsync();

        await Assert.ThrowsAsync<TimeoutException>(() => client.SendAsync(new ReloadRequest(), TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task When_the_engine_goes_away_waiting_requests_fail_and_disconnected_is_raised()
    {
        var never = new TaskCompletionSource<Response>();
        var server = StartServer(_ => never.Task);
        var client = await ConnectAsync();
        var disconnected = new TaskCompletionSource();
        client.Disconnected += _ => disconnected.TrySetResult();

        var waiting = client.SendAsync(new ReloadRequest(), Wait);
        server.Dispose();

        await Assert.ThrowsAsync<EnginePipeException>(() => waiting);
        await disconnected.Task.WaitAsync(Wait);
        Assert.False(client.IsConnected);
        await Assert.ThrowsAsync<EnginePipeException>(() => client.SendAsync(new ReloadRequest(), Wait));
    }

    [Fact]
    public async Task Disposing_fails_waiting_requests_without_raising_disconnected()
    {
        var never = new TaskCompletionSource<Response>();
        StartServer(_ => never.Task);
        var client = await ConnectAsync();
        var disconnected = false;
        client.Disconnected += _ => disconnected = true;

        var waiting = client.SendAsync(new ReloadRequest(), Wait);
        await client.DisposeAsync();

        await Assert.ThrowsAsync<EnginePipeException>(() => waiting);
        Assert.False(disconnected);
        Assert.True(client.Closed.IsCompleted);
    }

    // ## EngineConnection

    [Fact]
    public async Task The_connection_reads_the_state_and_follows_events()
    {
        var server = StartServer(request => Task.FromResult<Response>(request is GetStateRequest ? State("Mining", "Alt One") : new OkResponse()));
        using var engine = StartConnection(_pipeName, TimeSpan.FromMilliseconds(100));
        string? changedProfile = "unset";
        engine.SettingsChanged += (_, profile) => changedProfile = profile;

        await engine.FirstAttempt.WaitAsync(Wait);

        Assert.True(engine.IsConnected);
        Assert.Equal("9.8.7", engine.EngineVersion);
        Assert.Equal("Mining", engine.CurrentProfile);
        Assert.Equal(["Mining", "Pvp"], engine.Profiles);
        Assert.Equal(["Alt One"], engine.OnlineCharacters);
        Assert.Equal(EngineConnection.RunningStatus, engine.StatusText);

        server.Broadcast(new CharacterOnlineEvent { Character = "Alt Two" });
        server.Broadcast(new CharacterOfflineEvent { Character = "alt one" });
        server.Broadcast(new SuspendedChangedEvent { Suspended = true });
        await WaitUntilAsync(() => engine.Suspended);
        Assert.Equal(["Alt Two"], engine.OnlineCharacters);

        server.Broadcast(new SettingsChangedEvent { Profile = null });
        await WaitUntilAsync(() => changedProfile is null);

        // The tray's Exit: the settings window closes on this
        var exiting = false;
        engine.Exiting += (_, _) => exiting = true;
        server.Broadcast(new ExitingEvent());
        await WaitUntilAsync(() => exiting);
    }

    [Fact]
    public async Task The_connection_retries_until_the_engine_starts_and_notices_when_it_stops()
    {
        using var engine = StartConnection(_pipeName, TimeSpan.FromMilliseconds(100));
        await engine.FirstAttempt.WaitAsync(Wait);

        Assert.False(engine.IsConnected);
        Assert.Equal(EngineConnection.NotRunningStatus, engine.StatusText);
        Assert.Equal(EngineConnection.NotRunningMessage, await engine.ReloadAsync());
        Assert.Null((await engine.RecordHotkeyAsync(TimeSpan.FromSeconds(1))).Hotkey);

        var server = StartServer(request => Task.FromResult<Response>(request is GetStateRequest ? State("Pvp") : new OkResponse()));
        await WaitUntilAsync(() => engine.IsConnected);
        Assert.Equal("Pvp", engine.CurrentProfile);
        Assert.Null(await engine.ReloadAsync());

        server.Dispose();
        await WaitUntilAsync(() => !engine.IsConnected);
        Assert.Null(engine.CurrentProfile);
        Assert.Empty(engine.OnlineCharacters);
    }

    [Fact]
    public async Task Requests_through_the_connection_return_the_engine_errors()
    {
        StartServer(request => Task.FromResult<Response>(request switch
        {
            GetStateRequest => State("Mining"),
            LayoutRequest { Operation: LayoutOperation.Query } => new LayoutResponse { Changed = true },
            RecordHotkeyRequest => new RecordedResponse { Hotkey = Hotkey.Parse("Shift + F2") },
            SwitchProfileRequest => new ErrorResponse { Message = "There is no profile called \"Nope\"." },
            _ => new OkResponse(),
        }));
        using var engine = StartConnection(_pipeName);
        await engine.FirstAttempt.WaitAsync(Wait);

        Assert.Equal("There is no profile called \"Nope\".", await engine.SwitchProfileAsync("Nope"));
        Assert.Equal(new LayoutResult(null, true), await engine.LayoutAsync(LayoutTarget.Thumbnails, LayoutOperation.Query));
        Assert.Equal("Shift + F2", (await engine.RecordHotkeyAsync(TimeSpan.FromSeconds(5))).Hotkey?.ToString());
        Assert.Null(await engine.RunActionAsync(new ToggleSuspendAction()));
    }

    [Fact]
    public async Task Switching_profile_sends_whether_to_restore_the_client_positions()
    {
        var switches = new System.Collections.Concurrent.ConcurrentQueue<bool?>();
        StartServer(request =>
        {
            if (request is SwitchProfileRequest s)
                switches.Enqueue(s.RestoreClients);
            return Task.FromResult<Response>(request is GetStateRequest ? State("Mining") : new OkResponse());
        });
        using var engine = StartConnection(_pipeName);
        await engine.FirstAttempt.WaitAsync(Wait);

        Assert.Null(await engine.SwitchProfileAsync("Pvp"));
        Assert.Null(await engine.SwitchProfileAsync("Pvp", restoreClients: false));

        // Left out when true, so the request is the same as before the option existed
        Assert.Equal([null, false], switches);
    }
}
