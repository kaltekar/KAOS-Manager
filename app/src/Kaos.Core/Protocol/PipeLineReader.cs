using System.Text;

namespace Kaos.Core.Protocol;

/// <summary>
/// Reads UTF-8 lines from a stream, with a limit on the line length. A plain StreamReader.ReadLine would
/// keep collecting a line that never ends; here such a line is an error.
/// </summary>
public sealed class PipeLineReader
{
    private readonly Stream _stream;
    private readonly int _maxBytes;
    private readonly byte[] _buffer = new byte[4096];
    private int _start, _end;
    private byte[] _line = new byte[256];
    private int _lineLength;

    public PipeLineReader(Stream stream, int maxBytes)
    {
        _stream = stream;
        _maxBytes = maxBytes;
    }

    /// <summary>
    /// The next line without its line break ("\n" or "\r\n"), or null when the stream has ended (a last
    /// line without a break is dropped). Throws <see cref="InvalidDataException"/> for a line over the limit.
    /// </summary>
    public async ValueTask<string?> ReadLineAsync(CancellationToken token)
    {
        while (true)
        {
            var pending = _buffer.AsSpan(_start, _end - _start);
            var lineBreak = pending.IndexOf((byte)'\n');
            if (lineBreak >= 0)
            {
                Append(pending[..lineBreak]);
                _start += lineBreak + 1;
                return TakeLine();
            }
            Append(pending);
            _start = _end = 0;

            var read = await _stream.ReadAsync(_buffer.AsMemory(), token);
            if (read == 0)
                return null;
            _end = read;
        }
    }

    private void Append(ReadOnlySpan<byte> data)
    {
        if (data.Length > _maxBytes - _lineLength)
            throw new InvalidDataException($"a message is longer than {_maxBytes} bytes");
        if (_lineLength + data.Length > _line.Length)
            Array.Resize(ref _line, Math.Max(_line.Length * 2, _lineLength + data.Length));
        data.CopyTo(_line.AsSpan(_lineLength));
        _lineLength += data.Length;
    }

    private string TakeLine()
    {
        var length = _lineLength;
        _lineLength = 0;
        if (length > 0 && _line[length - 1] == '\r')
            length--;
        var text = Encoding.UTF8.GetString(_line, 0, length);
        // Don't keep a megabyte around after one big message
        if (_line.Length > 64 * 1024)
            _line = new byte[256];
        return text;
    }
}
