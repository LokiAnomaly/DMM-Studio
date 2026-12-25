namespace Dmm.Core;

/// <summary>
/// Turns the byte stream of one meter into frames. The caller reads chunks from the port (a chunk ends
/// at a pause in the data), passes them to <see cref="Receive"/> and calls <see cref="Timeout"/> when
/// nothing arrives for <see cref="ReadTimeoutMs"/>.
/// </summary>
public abstract class Driver
{
    private const int BufferLimit = 2048;
    private readonly List<byte> _buffer = [];

    public int Baud { get; protected init; } = 9600;
    public int ReadTimeoutMs { get; protected init; } = 3000;

    /// <summary>A pause this long ends a chunk.</summary>
    public int GapMs { get; protected init; } = 40;

    /// <summary>Set by the caller: writes a request to the meter.</summary>
    public Action<byte[]> Send { get; set; } = _ => { };

    /// <summary>Called right after the port was opened.</summary>
    public virtual void Open() { }

    public virtual IReadOnlyList<Frame> Timeout()
    {
        _buffer.Clear();
        return [];
    }

    public IReadOnlyList<Frame> Receive(ReadOnlySpan<byte> chunk)
    {
        _buffer.AddRange(chunk);
        var frames = new List<Frame>();
        Process(_buffer, frames);
        if (_buffer.Count > BufferLimit) _buffer.Clear();
        return frames;
    }

    protected abstract void Process(List<byte> buffer, List<Frame> frames);
}

/// <summary>
/// Meters that stream packets of a fixed size. A packet that fails validation is skipped byte by byte,
/// so the stream resynchronizes by itself.
/// </summary>
public abstract class PacketDriver : Driver
{
    protected int Size { get; init; }

    /// <summary>Returns null when the bytes are not a valid packet. May modify its copy.</summary>
    public abstract Frame? Decode(byte[] packet);

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        while (buffer.Count >= Size)
        {
            var frame = Decode(buffer.GetRange(0, Size).ToArray());
            if (frame is null)
            {
                buffer.RemoveAt(0);
                continue;
            }
            buffer.RemoveRange(0, Size);
            frames.Add(frame);
        }
    }
}
