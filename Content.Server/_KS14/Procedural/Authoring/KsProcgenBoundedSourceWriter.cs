using System.IO;
using System.Text;
using System.Threading;

namespace Content.Server._KS14.Procedural.Authoring;

/// <summary>Bound intermediate YAML text before strict UTF-8 encoding enforces the final byte allowance.</summary>
internal sealed class KsProcgenBoundedSourceWriter(int maximumCharacters, CancellationToken cancellationToken) : TextWriter
{
    private readonly StringBuilder _text = new();
    public override Encoding Encoding => new UTF8Encoding(false, true);
    public override void Write(char value)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_text.Length >= maximumCharacters) throw new KsProcgenCapturedPrototypeException("AuthoredSourceWriteBudget");
        _text.Append(value);
    }
    public override void Write(string? value) { if (value != null) Write(value.AsSpan()); }
    public override void Write(ReadOnlySpan<char> value)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (value.Length > maximumCharacters - _text.Length) throw new KsProcgenCapturedPrototypeException("AuthoredSourceWriteBudget");
        _text.Append(value);
    }
    public override void Write(char[] buffer, int index, int count) => Write(buffer.AsSpan(index, count));
    public override string ToString() => _text.ToString();
}
