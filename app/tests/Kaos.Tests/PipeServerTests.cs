using System.IO.Pipes;
using System.Text;
using Kaos.Core.Protocol;
using Kaos.Engine.Pipe;

namespace Kaos.Tests;

public sealed class PipeServerTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _pipeName = "KaosTest-" + Guid.NewGuid().ToString("N");
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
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

    private async Task<RawClient> ConnectAsync(bool hello = true)
    {
        var client = new RawClient(_pipeName);
        _disposables.Add(client);
        await client.ConnectAsync();
        if (hello)
            Assert.IsType<HelloResponse>(await client.CallAsync(new HelloRequest { Id = 1, Client = "test" }));
        return client;
    }

    [Fact]
    public async Task Hello_is_answered_with_the_app_version()
    {
        StartServer();
        var client = await ConnectAsync(hello: false);

        var response = Assert.IsType<HelloResponse>(await client.CallAsync(new HelloRequest { Id = 7, Client = "test" }));

        Assert.Equal(7, response.Id);
        Assert.Equal("9.8.7", response.AppVersion);
        Assert.Equal(PipeProtocol.Version, response.ProtocolVersion);
    }

    [Fact]
    public async Task Hello_with_another_protocol_version_gets_an_error_and_the_connection_is_closed()
    {
        StartServer();
        var client = await ConnectAsync(hello: false);

        var response = Assert.IsType<ErrorResponse>(await client.CallAsync(
            new HelloRequest { Id = 3, ProtocolVersion = PipeProtocol.Version + 1 }));

        Assert.Equal(3, response.Id);
        Assert.Contains("version", response.Message);
        Assert.True(await client.IsClosedAsync());
    }

    [Fact]
    public async Task A_first_message_other_than_hello_gets_an_error_and_the_connection_is_closed()
    {
        StartServer();
        var client = await ConnectAsync(hello: false);

        var response = Assert.IsType<ErrorResponse>(await client.CallAsync(new GetStateRequest { Id = 4 }));

        Assert.Equal(4, response.Id);
        Assert.True(await client.IsClosedAsync());
    }

    [Fact]
    public async Task Responses_carry_the_id_of_their_request()
    {
        StartServer(request => Task.FromResult<Response>(request switch
        {
            SwitchProfileRequest switchProfile => new ErrorResponse { Id = 999, Message = "switched to " + switchProfile.Profile },
            _ => new OkResponse { Id = 999 }, // a handler's own id is replaced
        }));
        var client = await ConnectAsync();

        var first = await client.CallAsync(new SwitchProfileRequest { Id = 41, Profile = "Mining" });
        var second = await client.CallAsync(new GetStateRequest { Id = 42 });

        Assert.Equal(41, first.Id);
        Assert.Equal("switched to Mining", Assert.IsType<ErrorResponse>(first).Message);
        Assert.Equal(42, second.Id);
        Assert.IsType<OkResponse>(second);
    }

    [Fact]
    public async Task Requests_on_one_connection_are_handled_in_order()
    {
        var seen = new List<int>();
        StartServer(async request =>
        {
            // The first request is the slowest; the second must still wait for it
            if (request.Id == 10)
                await Task.Delay(200);
            lock (seen)
                seen.Add(request.Id);
            return new OkResponse();
        });
        var client = await ConnectAsync();

        await client.SendAsync(new GetStateRequest { Id = 10 });
        await client.SendAsync(new GetStateRequest { Id = 11 });
        var first = await client.ReadAsync();
        var second = await client.ReadAsync();

        Assert.Equal([10, 11], [first!.Id, second!.Id]);
        lock (seen)
            Assert.Equal([10, 11], seen);
    }

    [Fact]
    public async Task A_pending_recording_does_not_hold_up_later_requests_on_the_same_connection()
    {
        var recorded = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        StartServer(request => request switch
        {
            RecordHotkeyRequest => recorded.Task,
            CancelRecordRequest => Task.FromResult<Response>(new OkResponse()).ContinueWith(t =>
            {
                recorded.TrySetResult(new RecordedResponse());
                return t.Result;
            }),
            _ => Task.FromResult<Response>(new OkResponse()),
        });
        var client = await ConnectAsync();

        await client.SendAsync(new RecordHotkeyRequest { Id = 20 });
        Assert.Equal(21, (await client.CallAsync(new GetStateRequest { Id = 21 })).Id);
        await client.SendAsync(new CancelRecordRequest { Id = 22 });
        var answers = new[] { await client.ReadAsync(), await client.ReadAsync() };

        Assert.Contains(answers, m => m is OkResponse { Id: 22 });
        Assert.Contains(answers, m => m is RecordedResponse { Id: 20, Hotkey: null });
    }

    [Fact]
    public async Task Closing_a_connection_with_a_pending_recording_cancels_it()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        StartServer(request =>
        {
            if (request is CancelRecordRequest)
                cancelled.TrySetResult();
            return request is RecordHotkeyRequest ? new TaskCompletionSource<Response>().Task : Task.FromResult<Response>(new OkResponse());
        });
        var client = await ConnectAsync();
        await client.SendAsync(new RecordHotkeyRequest { Id = 5 });
        Assert.Equal(6, (await client.CallAsync(new GetStateRequest { Id = 6 })).Id);

        client.Dispose();

        await cancelled.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task Subscribe_is_answered_without_the_handler_and_the_connection_then_receives_broadcasts()
    {
        var handled = new List<Request>();
        var server = StartServer(request =>
        {
            lock (handled)
                handled.Add(request);
            return Task.FromResult<Response>(new OkResponse());
        });
        var subscriber = await ConnectAsync();
        var bystander = await ConnectAsync();

        Assert.IsType<OkResponse>(await subscriber.CallAsync(new SubscribeRequest { Id = 2 }));
        server.Broadcast(new ProfileChangedEvent { Profile = "Mining" });
        server.Broadcast(new SuspendedChangedEvent { Suspended = true });

        var first = Assert.IsType<ProfileChangedEvent>(await subscriber.ReadAsync());
        Assert.Equal("Mining", first.Profile);
        Assert.True(Assert.IsType<SuspendedChangedEvent>(await subscriber.ReadAsync()).Suspended);
        // The connection that didn't subscribe saw neither event: its next message is the reply to its own request
        Assert.Equal(5, (await bystander.CallAsync(new GetStateRequest { Id = 5 })).Id);
        lock (handled)
            Assert.Single(handled);
    }

    [Fact]
    public async Task A_handler_exception_becomes_an_error_response_and_the_connection_stays_usable()
    {
        StartServer(request => request is SwitchProfileRequest
            ? throw new InvalidOperationException("no such profile")
            : Task.FromResult<Response>(new OkResponse()));
        var client = await ConnectAsync();

        var failed = Assert.IsType<ErrorResponse>(await client.CallAsync(new SwitchProfileRequest { Id = 8, Profile = "x" }));
        var next = await client.CallAsync(new GetStateRequest { Id = 9 });

        Assert.Equal(8, failed.Id);
        Assert.Equal("no such profile", failed.Message);
        Assert.IsType<OkResponse>(next);
    }

    [Fact]
    public async Task A_handler_that_returns_a_faulted_task_becomes_an_error_response_too()
    {
        StartServer(_ => Task.FromException<Response>(new InvalidOperationException("async failure")));
        var client = await ConnectAsync();

        var response = Assert.IsType<ErrorResponse>(await client.CallAsync(new GetStateRequest { Id = 6 }));

        Assert.Equal(6, response.Id);
        Assert.Equal("async failure", response.Message);
    }

    [Fact]
    public async Task An_unreadable_line_gets_an_error_with_id_0_and_the_connection_stays_open()
    {
        StartServer();
        var client = await ConnectAsync();

        await client.SendLineAsync("this is not json");
        var error = Assert.IsType<ErrorResponse>(await client.ReadAsync());
        var next = await client.CallAsync(new GetStateRequest { Id = 12 });

        Assert.Equal(0, error.Id);
        Assert.Equal(12, next.Id);
    }

    [Fact]
    public async Task Windows_line_breaks_are_accepted()
    {
        StartServer();
        var client = await ConnectAsync();

        await client.SendLineAsync(PipeProtocol.Encode(new GetStateRequest { Id = 13 }) + "\r");

        Assert.Equal(13, (await client.ReadAsync())!.Id);
    }

    [Fact]
    public async Task A_line_over_the_size_limit_closes_the_connection()
    {
        StartServer();
        var client = await ConnectAsync();

        // No line break, so the server never sees the end of the line
        await client.SendBytesAsync(new byte[PipeProtocol.MaxMessageBytes + 1024], Wait);

        Assert.True(await client.IsClosedAsync());
    }

    [Fact]
    public async Task A_large_line_within_the_limit_is_still_read()
    {
        Request? received = null;
        StartServer(request =>
        {
            received = request;
            return Task.FromResult<Response>(new OkResponse());
        });
        var client = await ConnectAsync();

        var profile = new string('p', 300_000);
        var response = await client.CallAsync(new SwitchProfileRequest { Id = 14, Profile = profile });

        Assert.IsType<OkResponse>(response);
        Assert.Equal(profile, Assert.IsType<SwitchProfileRequest>(received).Profile);
    }

    [Fact]
    public async Task Concurrent_responses_and_events_do_not_interleave()
    {
        var server = StartServer();
        var client = await ConnectAsync();
        Assert.IsType<OkResponse>(await client.CallAsync(new SubscribeRequest { Id = 2 }));

        var broadcasts = Task.Run(() =>
        {
            for (var i = 0; i < 200; i++)
                server.Broadcast(new ProfileChangedEvent { Profile = "profile " + i });
        });
        for (var i = 0; i < 200; i++)
            await client.SendAsync(new GetStateRequest { Id = 100 + i });
        await broadcasts;

        // Every line must decode; 200 responses and 200 events arrive in some mix
        int responses = 0, events = 0;
        while (responses + events < 400)
        {
            var message = await client.ReadAsync();
            Assert.NotNull(message);
            if (message is ProfileChangedEvent)
                events++;
            else
                responses++;
        }
        Assert.Equal(200, responses);
    }

    [Fact]
    public async Task Disposing_the_server_closes_its_connections()
    {
        var server = StartServer();
        var client = await ConnectAsync();

        server.Dispose();

        Assert.True(await client.IsClosedAsync());
    }

    [Fact]
    public async Task The_pipe_is_gone_after_the_server_is_disposed()
    {
        StartServer().Dispose();

        var response = await PipeClient.SendAsync(_pipeName, new GetStateRequest(), "test", TimeSpan.FromMilliseconds(300));

        Assert.Null(response);
    }

    [Fact]
    public async Task PipeClient_sends_hello_then_the_request_and_returns_the_response()
    {
        Request? received = null;
        StartServer(request =>
        {
            received = request;
            return Task.FromResult<Response>(new StateResponse { State = new EngineState { Profile = "Mining", Suspended = true } });
        });

        var request = new SwitchProfileRequest { Profile = "Mining" };
        var response = await PipeClient.SendAsync(_pipeName, request, "test", Wait);

        var state = Assert.IsType<StateResponse>(response).State;
        Assert.Equal("Mining", state.Profile);
        Assert.True(state.Suspended);
        Assert.Equal("Mining", Assert.IsType<SwitchProfileRequest>(received).Profile);
        Assert.Equal(request.Id, response.Id);
        Assert.NotEqual(1, request.Id); // 1 is the hello's
    }

    [Fact]
    public async Task PipeClient_returns_the_engines_error_response()
    {
        StartServer(_ => throw new InvalidOperationException("nope"));

        var response = await PipeClient.SendAsync(_pipeName, new QuitRequest(), "test", Wait);

        Assert.Equal("nope", Assert.IsType<ErrorResponse>(response).Message);
    }

    [Fact]
    public async Task PipeClient_returns_null_when_no_server_is_running()
    {
        var started = DateTime.UtcNow;

        var response = await PipeClient.SendAsync(_pipeName, new GetStateRequest(), "test", TimeSpan.FromMilliseconds(300));

        Assert.Null(response);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task PipeClient_returns_null_when_the_server_does_not_answer_in_time()
    {
        StartServer(async _ =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            return new OkResponse();
        });

        var response = await PipeClient.SendAsync(_pipeName, new GetStateRequest(), "test", TimeSpan.FromMilliseconds(300));

        Assert.Null(response);
    }

    [Fact]
    public void A_second_server_on_the_same_pipe_name_fails_to_start()
    {
        StartServer();
        var second = new PipeServer(_pipeName, "1", _ => Task.FromResult<Response>(new OkResponse()));
        _disposables.Add(second);

        Assert.ThrowsAny<Exception>(second.Start); // UnauthorizedAccessException from Windows
    }

    /// <summary>A bare pipe client that speaks the protocol line by line, so the tests can send anything.</summary>
    private sealed class RawClient : IDisposable
    {
        private readonly NamedPipeClientStream _stream;
        private readonly PipeLineReader _reader;

        public RawClient(string pipeName)
        {
            _stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            _reader = new PipeLineReader(_stream, PipeProtocol.MaxMessageBytes);
        }

        public async Task ConnectAsync()
        {
            using var cancel = new CancellationTokenSource(Wait);
            await _stream.ConnectAsync(cancel.Token);
        }

        public Task SendAsync(Request request) => SendLineAsync(PipeProtocol.Encode(request));

        public Task SendLineAsync(string line) => SendBytesAsync(Encoding.UTF8.GetBytes(line + "\n"), Wait);

        public async Task SendBytesAsync(byte[] bytes, TimeSpan timeout)
        {
            using var cancel = new CancellationTokenSource(timeout);
            try
            {
                await _stream.WriteAsync(bytes, cancel.Token);
            }
            catch (IOException)
            {
                // The server may close the pipe while a too-long line is still being written
            }
        }

        /// <summary>The next message, or null when the server closed the connection.</summary>
        public async Task<PipeMessage?> ReadAsync()
        {
            using var cancel = new CancellationTokenSource(Wait);
            try
            {
                var line = await _reader.ReadLineAsync(cancel.Token);
                return line is null ? null : PipeProtocol.Decode(line);
            }
            catch (IOException)
            {
                return null;
            }
        }

        public async Task<Response> CallAsync(Request request)
        {
            await SendAsync(request);
            return Assert.IsAssignableFrom<Response>(await ReadAsync());
        }

        /// <summary>Reads until the server has closed the connection. False if a message arrives instead or nothing happens in time.</summary>
        public async Task<bool> IsClosedAsync()
        {
            while (true)
            {
                var message = await ReadAsync();
                if (message is null)
                    return true;
                if (message is not ErrorResponse)
                    return false;
            }
        }

        public void Dispose() => _stream.Dispose();
    }
}
