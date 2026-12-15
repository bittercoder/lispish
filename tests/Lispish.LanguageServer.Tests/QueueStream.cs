namespace Lispish.LanguageServer.Tests;

/// <summary>A stream that one thread writes and another reads, blocking until bytes come or the writer is done.</summary>
internal sealed class QueueStream : Stream
{
    private readonly Queue<byte> _bytes = new();
    private bool _done;

    public void Complete()
    {
        lock (_bytes)
        {
            _done = true;
            Monitor.PulseAll(_bytes);
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (_bytes)
        {
            while (_bytes.Count == 0)
            {
                if (_done) return 0;
                Monitor.Wait(_bytes);
            }

            var n = Math.Min(count, _bytes.Count);
            for (var i = 0; i < n; i++) buffer[offset + i] = _bytes.Dequeue();
            return n;
        }
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        lock (_bytes)
        {
            for (var i = 0; i < count; i++) _bytes.Enqueue(buffer[offset + i]);
            Monitor.PulseAll(_bytes);
        }
    }

    public override void Flush() { }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
