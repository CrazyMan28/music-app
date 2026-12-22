namespace MusicApp.Core.Tests.Fakes;

/// <summary>Two connected in-memory streams, like the two ends of a socket. Disposing one end is a hang-up.</summary>
public static class InMemoryDuplex
{
    public static (Stream A, Stream B) CreatePair()
    {
        var aToB = new Buffer();
        var bToA = new Buffer();
        return (new End(bToA, aToB), new End(aToB, bToA));
    }

    private sealed class Buffer
    {
        private readonly Lock _gate = new();
        private readonly Queue<byte> _bytes = new();
        private readonly SemaphoreSlim _signal = new(0);
        private bool _closed;

        public void Write(ReadOnlySpan<byte> data)
        {
            lock (_gate)
            {
                if (_closed) throw new IOException("The other end hung up.");
                foreach (var b in data) _bytes.Enqueue(b);
            }
            _signal.Release();
        }

        public void Close()
        {
            lock (_gate) _closed = true;
            _signal.Release();
        }

        public async ValueTask<int> ReadAsync(Memory<byte> into, CancellationToken ct)
        {
            while (true)
            {
                lock (_gate)
                {
                    if (_bytes.Count > 0)
                    {
                        var n = Math.Min(into.Length, _bytes.Count);
                        var span = into.Span;
                        for (var i = 0; i < n; i++) span[i] = _bytes.Dequeue();
                        return n;
                    }
                    if (_closed) return 0;
                }
                await _signal.WaitAsync(ct).ConfigureAwait(false); // like a real socket: never resumes on the caller's context
            }
        }
    }

    private sealed class End(Buffer read, Buffer write) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken ct) => Task.CompletedTask;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => read.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer.AsSpan(offset, count));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { write.Write(buffer.Span); return ValueTask.CompletedTask; }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) { write.Write(buffer.AsSpan(offset, count)); return Task.CompletedTask; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                write.Close();
                read.Close();
            }
            base.Dispose(disposing);
        }
    }
}
