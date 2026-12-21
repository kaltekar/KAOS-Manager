using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading.Channels;
using Kaos.Core.Protocol;

namespace Kaos.Engine.Pipe;

/// <summary>
/// The engine's control pipe. Each client gets a connection that reads one JSON request per line and
/// answers it; clients that sent <see cref="SubscribeRequest"/> also receive every broadcast event.
/// Only <c>hello</c> and <c>subscribe</c> are handled here, everything else goes to the handler passed in.
/// </summary>
internal sealed class PipeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly string _appVersion;
    private readonly Func<Request, Task<Response>> _handle;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<int, Connection> _connections = new();
    private PipeSecurity? _security;
    private NamedPipeServerStream? _listening;
    private Task _acceptLoop = Task.CompletedTask;
    private int _nextConnectionId;
    private bool _disposed;

    /// <param name="handle">
    /// Called on a thread-pool thread with every request except hello and subscribe. Returns the response;
    /// the server sets its Id to the request's. Requests of one connection are handled one after the other.
    /// </param>
    public PipeServer(string pipeName, string appVersion, Func<Request, Task<Response>> handle)
    {
        _pipeName = pipeName;
        _appVersion = appVersion;
        _handle = handle;
    }

    /// <summary>
    /// Starts listening. Throws (UnauthorizedAccessException or IOException) when the pipe can't be created, for example because another process already
    /// owns the name. The first instance is created here, so clients can connect as soon as this returns.
    /// </summary>
    public void Start()
    {
        // Only the current user may connect; no other entries, so not even administrators
        var sid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The current user has no SID.");
        _security = new PipeSecurity();
        _security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));

        // FirstPipeInstance makes creation fail if someone else already made a pipe with this name,
        // so another process can't stand in for the engine
        _listening = CreateInstance(first: true);
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    /// <summary>Sends the event to every subscribed connection. Safe to call from any thread; never blocks on a slow client.</summary>
    public void Broadcast(PipeEvent e)
    {
        if (_disposed)
            return;
        byte[]? line = null;
        foreach (var connection in _connections.Values)
        {
            if (connection.Subscribed)
                connection.Send(line ??= PipeProtocol.EncodeLine(e));
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stop.Cancel();
        foreach (var connection in _connections.Values)
            connection.Abort();
        try
        {
            // The loop sees the cancellation, disposes the instance it is listening on and ends
            _acceptLoop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException) { } // already logged by the loop
    }

    private NamedPipeServerStream CreateInstance(bool first = false)
    {
        var options = PipeOptions.Asynchronous | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None);
        return NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, options, 0, 0, _security);
    }

    /// <summary>Keeps one instance listening; every connection is handed to its own task and a new instance listens right away.</summary>
    private async Task AcceptLoopAsync()
    {
        var listening = _listening!;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    await listening.WaitForConnectionAsync(_stop.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException e)
                {
                    // The client went away before it was accepted; the instance can't be reused
                    Log.Info("A pipe client dropped while connecting: " + e.Message);
                    listening.Dispose();
                    listening = await CreateInstanceWithRetryAsync();
                    continue;
                }

                var connected = listening;
                _ = RunConnectionAsync(connected);
                listening = await CreateInstanceWithRetryAsync();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Error("The pipe server stopped listening.", e);
        }
        finally
        {
            listening?.Dispose();
        }
    }

    // Creating an instance can fail in rare cases (out of handles); trying again is better than ending the server
    private async Task<NamedPipeServerStream> CreateInstanceWithRetryAsync()
    {
        while (true)
        {
            try
            {
                return CreateInstance();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Error("Creating a pipe instance failed; trying again in a second.", e);
                await Task.Delay(1000, _stop.Token);
            }
        }
    }

    private async Task RunConnectionAsync(NamedPipeServerStream stream)
    {
        var connection = new Connection(Interlocked.Increment(ref _nextConnectionId), stream);
        _connections[connection.Id] = connection;
        if (_stop.IsCancellationRequested)
            connection.Abort(); // the server was disposed while this connection was being accepted
        var reason = "the client closed it";
        Task? recording = null;
        try
        {
            var reader = new PipeLineReader(stream, PipeProtocol.MaxMessageBytes);
            var greeted = false;
            while (await reader.ReadLineAsync(connection.Token) is { } line)
            {
                if (line.Length == 0)
                    continue;

                PipeMessage message;
                try
                {
                    message = PipeProtocol.Decode(line);
                }
                catch (FormatException e)
                {
                    connection.Send(new ErrorResponse { Message = e.Message });
                    continue;
                }
                if (message is not Request request)
                {
                    connection.Send(new ErrorResponse { Id = message.Id, Message = "Only requests can be sent to the engine." });
                    continue;
                }

                if (request is HelloRequest hello)
                {
                    if (hello.ProtocolVersion != PipeProtocol.Version)
                    {
                        connection.Send(new ErrorResponse
                        {
                            Id = hello.Id,
                            Message = $"Protocol version {hello.ProtocolVersion} is not supported; this engine speaks version {PipeProtocol.Version}.",
                        });
                        reason = "the protocol version doesn't match";
                        break;
                    }
                    greeted = true;
                    Log.Info($"Pipe connection {connection.Id}: client \"{hello.Client}\" connected.");
                    connection.Send(new HelloResponse { Id = hello.Id, AppVersion = _appVersion });
                    continue;
                }
                if (!greeted)
                {
                    connection.Send(new ErrorResponse { Id = request.Id, Message = "The first message must be hello." });
                    reason = "it didn't start with hello";
                    break;
                }

                if (request is SubscribeRequest)
                {
                    connection.Subscribed = true;
                    connection.Send(new OkResponse { Id = request.Id });
                    continue;
                }

                // A recording is answered when a key is pressed, which can take a while: the connection
                // keeps reading meanwhile, so it can send cancelRecord (responses carry their request's id)
                if (request is RecordHotkeyRequest)
                {
                    recording = AnswerAsync(connection, request);
                    continue;
                }
                await AnswerAsync(connection, request);
            }
        }
        catch (OperationCanceledException)
        {
            reason = "the engine closed it";
        }
        catch (InvalidDataException e)
        {
            reason = e.Message;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            reason = "the connection broke: " + e.Message;
        }
        catch (Exception e)
        {
            Log.Error($"Pipe connection {connection.Id} failed.", e);
            reason = "an error";
        }
        finally
        {
            // Nobody is left to receive the recording, and every key pressed meanwhile would be swallowed
            if (recording is { IsCompleted: false } && !_stop.IsCancellationRequested)
            {
                Log.Info($"Pipe connection {connection.Id} closed while recording a hotkey; recording cancelled.");
                _ = _handle(new CancelRecordRequest());
            }
            _connections.TryRemove(connection.Id, out _);
            await connection.CloseAsync();
            Log.Info($"Pipe connection {connection.Id} closed: {reason}.");
        }
    }

    private async Task AnswerAsync(Connection connection, Request request)
    {
        Response response;
        try
        {
            response = await _handle(request);
        }
        catch (Exception e)
        {
            Log.Error($"Handling a {request.GetType().Name} from pipe connection {connection.Id} failed.", e);
            response = new ErrorResponse { Message = e.Message };
        }
        response.Id = request.Id;
        connection.Send(response);
    }

    /// <summary>
    /// One client. Everything written to it, responses and events alike, goes through a queue with a single
    /// writer, so concurrent senders can't interleave their lines and keep their order.
    /// </summary>
    private sealed class Connection
    {
        // A client that doesn't read can't make the engine collect events without limit: past this it is dropped
        private const int MaxQueuedMessages = 1024;

        private readonly NamedPipeServerStream _stream;
        private readonly CancellationTokenSource _cancel = new();
        private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(MaxQueuedMessages) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });
        private readonly Task _writer;
        private volatile bool _closing;

        public Connection(int id, NamedPipeServerStream stream)
        {
            Id = id;
            _stream = stream;
            _writer = Task.Run(WriteLoopAsync);
        }

        public int Id { get; }
        public CancellationToken Token => _cancel.Token;
        public volatile bool Subscribed;

        public void Send(PipeMessage message) => Send(PipeProtocol.EncodeLine(message));

        public void Send(byte[] line)
        {
            if (_queue.Writer.TryWrite(line) || _cancel.IsCancellationRequested)
                return;
            // Not accepted although the connection is alive: either it's finishing (fine) or the queue is full
            if (_closing)
                return;
            Log.Warn($"Pipe connection {Id} is not reading its messages; dropping it.");
            Abort();
        }

        /// <summary>Stops everything at once, without sending what is still queued.</summary>
        public void Abort()
        {
            try { _cancel.Cancel(); }
            catch (ObjectDisposedException) { }
            _stream.Dispose();
        }

        /// <summary>Sends what is queued (an error reply before a close, for instance), then closes the pipe.</summary>
        public async Task CloseAsync()
        {
            _closing = true;
            _queue.Writer.TryComplete();
            // A client that has stopped reading must not hold this up for long
            await Task.WhenAny(_writer, Task.Delay(TimeSpan.FromSeconds(2)));
            Abort();
            await _writer;
        }

        private async Task WriteLoopAsync()
        {
            try
            {
                await foreach (var line in _queue.Reader.ReadAllAsync(_cancel.Token))
                    await _stream.WriteAsync(line, _cancel.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                Log.Info($"Writing to pipe connection {Id} failed: {e.Message}");
                Abort();
            }
        }
    }
}
