namespace PlayerPo.Core;

/// <summary>
/// Seekable read-only view of a .protienpo payload. Each read jumps straight to
/// payloadOffset + position and un-scrambles only the bytes requested, in RAM.
/// This is what the libmpv protienpo:// stream callbacks will sit on in Phase 2.
/// </summary>
public sealed class ProtienpoPayloadStream : Stream
{
    private readonly Stream _inner;
    private readonly long _offset;
    private readonly long _length;
    private readonly ulong _key;
    private long _position;

    public ProtienpoPayloadStream(Stream inner, long offset, long length, ulong key)
    {
        _inner = inner;
        _offset = offset;
        _length = length;
        _key = key;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        long remaining = _length - _position;
        if (remaining <= 0 || buffer.IsEmpty) return 0;
        if (buffer.Length > remaining) buffer = buffer[..(int)remaining];

        long target = _offset + _position;
        if (_inner.Position != target) _inner.Position = target;

        int read = _inner.Read(buffer);
        SeekableCipher.Transform(_key, _position, buffer[..read]);
        _position += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        if (target < 0) throw new IOException("Cannot seek before the start of the payload.");
        _position = target;
        return target;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing) _inner.Dispose();
        base.Dispose(disposing);
    }
}
