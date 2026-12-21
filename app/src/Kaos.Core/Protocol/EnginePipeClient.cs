using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Principal;

namespace Kaos.Core.Protocol;

/// <summary>The engine refused something on the pipe (a hello with another protocol version, say), or the connection broke.</summary>
public sealed class EnginePipeException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>
/// A lasting connection to the engine's pipe, for the settings app and other long-lived clients. Requests
/// can be sent from any thread and several at a time; each one is matched with its response by Id. Events
/// the engine pushes (after <see cref="SubscribeRequest"/>) are raised through <see cref="EventReceived"/>.
/// </summary>
/// <remarks>
/// <see cref="EventReceived"/> and <see cref="Disconnected"/> are raised on the reading thread, never on
/// the caller's: a UI has to pass them on to its own thread.
/// </remarks>
public sealed class EnginePipeClient : IAsyncDisposable, IDisposable
{
    /// <summary>How long a request waits for its answer when the caller gives no timeout.</summary>
    public static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(10);

    private readonly NamedPipeClientStream _stream;
    private readonly PipeLineReader _reader;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<Response>> _pending = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource<Exception?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _readLoop = Task.CompletedTask;
    private int _nextId;
    private int _disposed;

    private EnginePipeClient(NamedPipeClientStream stream)
    {
        _stream = stream;
        _reader = new PipeLineReader(stream, PipeProtocol.MaxMessageBytes);
    }

    /// <summary>The engine's version, from its hello response.</summary>
    public string AppVersion { get; private set; } = "";

    public bool IsConnected => !_closed.Task.IsCompleted;

    /// <summary>Completes when the connection has ended, with the error that ended it or null for a normal close.</summary>
    public Task<Exception?> Closed => _closed.Task;

    /// <summary>An event from the engine. Raised on the reading thread, one at a time, in the order they arrive.</summary>
    public event Action<PipeEvent>? EventReceived;

    /// <summary>Raised once when the connection ends, on whichever thread noticed it. Not raised by <see cref="Dispose"/>.</summary>
    public event Action<Exception?>? Disconnected;

    /// <summary>
    /// Connects to the engine and says hello. Throws <see cref="TimeoutException"/> when no engine
    /// listens within the timeout, <see cref="EnginePipeException"/> when it refuses the hello, and
    /// <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the pipe can't be opened.
    /// </summary>
    /// <param name="pipeName">The pipe name without the \\.\pipe\ prefix, usually <see cref="PipeProtocol.PipeName"/>.</param>
    /// <param name="clientName">Who is connecting, for the engine's log: "settings", "streamdeck".</param>
    public static async Task<EnginePipeClient> ConnectAsync(string pipeName, string clientName, TimeSpan timeout, CancellationToken token = default)
    {
        // CurrentUserOnly: refuse a pipe that another account created under the engine's name. Identification:
        // the engine may see who connects but can't act as them.
        var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
            TokenImpersonationLevel.Identification);
        EnginePipeClient? client = null;
        try
        {
            await stream.ConnectAsync((int)Math.Clamp(timeout.TotalMilliseconds, 0, int.MaxValue), token).ConfigureAwait(false);
            client = new EnginePipeClient(stream);
            client._readLoop = Task.Run(client.ReadLoopAsync, CancellationToken.None);
            var response = await client.SendAsync(new HelloRequest { Client = clientName }, timeout, token).ConfigureAwait(false);
            switch (response)
            {
                case HelloResponse hello:
                    client.AppVersion = hello.AppVersion;
                    return client;
                case ErrorResponse error:
                    throw new EnginePipeException(error.Message);
                default:
                    throw new EnginePipeException($"The engine answered the hello with {response.GetType().Name}.");
            }
        }
        catch
        {
            if (client is not null)
                await client.DisposeAsync().ConfigureAwait(false);
            else
                await stream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Sends a request and waits for its response, which may be an <see cref="ErrorResponse"/>. The request's
    /// Id is set here. Throws <see cref="TimeoutException"/> when no answer comes in time,
    /// <see cref="EnginePipeException"/> when the connection is or becomes closed, and
    /// <see cref="OperationCanceledException"/> when the token is cancelled.
    /// </summary>
    public async Task<Response> SendAsync(Request request, TimeSpan? timeout = null, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (!IsConnected)
            throw new EnginePipeException("The connection to the engine is closed.");

        var id = Interlocked.Increment(ref _nextId);
        request.Id = id;
        var answer = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = answer;
        try
        {
            var line = PipeProtocol.EncodeLine(request);
            await _writeLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                await _stream.WriteAsync(line, token).ConfigureAwait(false);
                await _stream.FlushAsync(token).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                throw new EnginePipeException("The connection to the engine broke: " + e.Message, e);
            }
            finally
            {
                _writeLock.Release();
            }

            // The read loop may have ended between the check above and the registration
            if (!IsConnected)
                answer.TrySetException(new EnginePipeException("The connection to the engine is closed."));
            return await answer.Task.WaitAsync(timeout ?? DefaultRequestTimeout, token).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"The engine did not answer {Describe(request)} in time.");
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _stop.Cancel();
        _stream.Dispose();
        FailPending(new EnginePipeException("The connection to the engine was closed."));
        _closed.TrySetResult(null);
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        try
        {
            await _readLoop.ConfigureAwait(false);
        }
        catch (Exception) { } // the loop ends with whatever the closed stream threw; nobody needs it now
    }

    private async Task ReadLoopAsync()
    {
        Exception? error = null;
        try
        {
            while (await _reader.ReadLineAsync(_stop.Token).ConfigureAwait(false) is { } line)
            {
                if (line.Length == 0)
                    continue;
                PipeMessage message;
                try
                {
                    message = PipeProtocol.Decode(line);
                }
                catch (FormatException)
                {
                    continue; // a message type from a newer engine: skip it
                }
                switch (message)
                {
                    case Response response when _pending.TryGetValue(response.Id, out var waiting):
                        waiting.TrySetResult(response);
                        break;
                    case PipeEvent e:
                        try
                        {
                            EventReceived?.Invoke(e);
                        }
                        catch (Exception handlerError)
                        {
                            // A handler's bug must not end the connection
                            System.Diagnostics.Debug.WriteLine("An event handler failed: " + handlerError);
                        }
                        break;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidDataException)
        {
            error = e;
        }
        finally
        {
            var disposed = _disposed != 0;
            FailPending(new EnginePipeException("The connection to the engine closed.", error));
            if (_closed.TrySetResult(error) && !disposed)
                Disconnected?.Invoke(error);
        }
    }

    private void FailPending(Exception error)
    {
        foreach (var waiting in _pending.Values)
            waiting.TrySetException(error);
    }

    private static string Describe(Request request) => request.GetType().Name.Replace("Request", "", StringComparison.Ordinal) switch
    {
        "" => "the request",
        var name => char.ToLowerInvariant(name[0]) + name[1..],
    };
}
