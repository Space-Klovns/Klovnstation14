using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Content.Server._KS14.Procedural;

/// <summary>Strict streaming UTF-8 fingerprint encoding with fixed scratch storage and cancellation.</summary>
internal sealed class KsProcgenFingerprintWriter(CancellationToken cancellationToken) : IDisposable
{
    private readonly Encoder _encoder = new UTF8Encoding(false, true).GetEncoder();
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private readonly byte[] _buffer = new byte[8192];
    private bool _finished;

    internal KsProcgenFingerprintWriter Append(string value) => Append(value.AsSpan());
    internal KsProcgenFingerprintWriter Append(char value)
    {
        Span<char> character = stackalloc char[1];
        character[0] = value;
        return Append(character);
    }

    private KsProcgenFingerprintWriter Append(ReadOnlySpan<char> value)
    {
        if (_finished) throw new InvalidOperationException("Fingerprint has already been finalized.");
        cancellationToken.ThrowIfCancellationRequested();
        while (!value.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _encoder.Convert(value, _buffer, flush: false, out var used, out var bytes, out _);
            _hash.AppendData(_buffer.AsSpan(0, bytes));
            value = value[used..];
        }
        return this;
    }

    internal string Finish()
    {
        if (_finished) throw new InvalidOperationException("Fingerprint has already been finalized.");
        cancellationToken.ThrowIfCancellationRequested();
        _encoder.Convert(ReadOnlySpan<char>.Empty, _buffer, flush: true, out _, out var bytes, out _);
        _hash.AppendData(_buffer.AsSpan(0, bytes));
        _finished = true;
        return Convert.ToHexString(_hash.GetHashAndReset());
    }

    public void Dispose() => _hash.Dispose();
}
