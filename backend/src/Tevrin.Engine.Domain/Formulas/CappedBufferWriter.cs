using System.Buffers;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>FR-521: a buffer for <see cref="System.Text.Json.Utf8JsonWriter"/> that stops the write (with
/// <see cref="FullException"/>) as soon as more than its cap has been written, so writing a huge value costs about the cap.</summary>
internal sealed class CappedBufferWriter(int maxBytes) : IBufferWriter<byte>
{
    private readonly ArrayBufferWriter<byte> _inner = new();

    public int WrittenCount => _inner.WrittenCount;

    public ReadOnlySpan<byte> WrittenSpan => _inner.WrittenSpan;

    public void Advance(int count)
    {
        _inner.Advance(count);
        if (_inner.WrittenCount > maxBytes)
        {
            throw new FullException();
        }
    }

    public Memory<byte> GetMemory(int sizeHint = 0) => _inner.GetMemory(sizeHint);

    public Span<byte> GetSpan(int sizeHint = 0) => _inner.GetSpan(sizeHint);

    /// <summary>The cap was passed.</summary>
    internal sealed class FullException() : Exception("The value is larger than the cap.");
}
