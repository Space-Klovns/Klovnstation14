using System.IO;
using System.Threading;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Bounded/cancellable JSON file IO. The caller owns and closes the wrapped stream.</summary>
internal sealed class KsProcgenProjectFileStream(Stream inner, int maximumBytes, CancellationToken cancellationToken) : Stream
{
    private long _used;
    public override bool CanRead => inner.CanRead;
    public override bool CanWrite => inner.CanWrite;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _used; set => throw new NotSupportedException(); }
    public override void Flush() { cancellationToken.ThrowIfCancellationRequested(); inner.Flush(); }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var allowed = (int) Math.Min(buffer.Length, maximumBytes - _used + 1);
        var count = inner.Read(buffer[..allowed]);
        if (count > maximumBytes - _used) throw new KsProcgenCapturedPrototypeException("ProjectFileBudget");
        _used += count;
        return count;
    }
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.Length > maximumBytes - _used) throw new KsProcgenCapturedPrototypeException("ProjectFileBudget");
        inner.Write(buffer); _used += buffer.Length;
    }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
