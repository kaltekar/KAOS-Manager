using System.IO.Pipes;
using System.Security.Principal;
using Kaos.Core.Protocol;

namespace Kaos.Engine.Pipe;

/// <summary>
/// A one-shot client for the engine's pipe. The engine uses it when it is started a second time, to pass
/// the request on to the instance that is already running.
/// </summary>
internal static class PipeClient
{
    private const int HelloId = 1;

    /// <summary>
    /// Connects, says hello, sends the request and returns its response. Null when no engine answers
    /// within the timeout, or the connection fails. The request's Id is replaced (it must differ from the hello's).
    /// </summary>
    public static async Task<Response?> SendAsync(string pipeName, Request request, string client, TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource(timeout);
        try
        {
            // CurrentUserOnly: refuse a pipe that another account created under the engine's name. Identification:
            // the engine may see who connects but can't act as them.
            await using var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                TokenImpersonationLevel.Identification);
            await stream.ConnectAsync(cancel.Token);
            var reader = new PipeLineReader(stream, PipeProtocol.MaxMessageBytes);

            var hello = new HelloRequest { Id = HelloId, Client = client };
            if (await ExchangeAsync(stream, reader, hello, cancel.Token) is not HelloResponse)
            {
                Log.Info("The engine on the pipe did not accept the hello.");
                return null;
            }

            if (request.Id == 0 || request.Id == HelloId)
                request.Id = HelloId + 1;
            return await ExchangeAsync(stream, reader, request, cancel.Token);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or TimeoutException
            or UnauthorizedAccessException or InvalidDataException)
        {
            Log.Info($"No answer from the engine on the pipe: {e.Message}");
            return null;
        }
    }

    /// <summary>Sends the request and reads until the response with its Id. Events and unreadable lines in between are skipped.</summary>
    private static async Task<Response?> ExchangeAsync(Stream stream, PipeLineReader reader, Request request, CancellationToken token)
    {
        await stream.WriteAsync(PipeProtocol.EncodeLine(request), token);
        while (await reader.ReadLineAsync(token) is { } line)
        {
            PipeMessage message;
            try
            {
                message = PipeProtocol.Decode(line);
            }
            catch (FormatException)
            {
                continue;
            }
            if (message is Response response && response.Id == request.Id)
                return response;
        }
        return null; // the engine closed the connection
    }
}
