using System.IO;
using Dmm.Core;

namespace DmmStudio.Io;

/// <summary>Reads one meter on a background thread. Reopens the port when it disappears.</summary>
public sealed class Session : IDisposable
{
    private readonly Meter _meter;
    private readonly string? _portName;
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _thread;

    public event Action<Frame>? FrameReceived;
    public event Action<string>? StatusChanged;
    public event Action<byte[]>? BytesReceived;
    public event Action<string>? Lost;
    /// <summary>Keep trying when the interface disappears.</summary>
    public volatile bool Reconnect;

    public Session(Meter meter, string? portName)
    {
        _meter = meter;
        _portName = portName;
        _thread = new Thread(Run) { IsBackground = true, Name = "Meter reader" };
    }

    public void Start() => _thread.Start();

    private void Run()
    {
        var stop = _stop.Token;
        while (!stop.IsCancellationRequested)
        {
            IMeterPort? port = null;
            try
            {
                var driver = _meter.Create();
                if (driver.Baud != 0)
                {
                    // Looked up on each attempt: a replugged cable gets a new device path.
                    var choice = Ports.All().FirstOrDefault(p => p.Name.Equals(_portName, StringComparison.OrdinalIgnoreCase))
                                 ?? throw new IOException($"{_portName} is not there.");
                    port = choice.Open(driver.Baud);
                    driver.Send = port.Write;
                }
                StatusChanged?.Invoke("Waiting for data…");
                driver.Open();
                Loop(driver, port, stop);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                if (!Reconnect) { Lost?.Invoke($"Interface unavailable: {e.Message}"); return; }
                StatusChanged?.Invoke($"Interface unavailable, retrying: {e.Message}");
                stop.WaitHandle.WaitOne(2000);
            }
            catch (Exception e) // a decoder fault must not take the application down
            {
                StatusChanged?.Invoke($"Internal error: {e.Message}");
                stop.WaitHandle.WaitOne(2000);
            }
            finally
            {
                port?.Dispose();
            }
        }
    }

    private void Loop(Driver driver, IMeterPort? port, CancellationToken stop)
    {
        var buffer = new byte[1024];
        var chunk = new List<byte>();
        var lastData = Environment.TickCount64;
        var lastByte = lastData;
        var everDecoded = false;
        while (!stop.IsCancellationRequested)
        {
            var count = 0;
            if (port is null) stop.WaitHandle.WaitOne(driver.ReadTimeoutMs);
            else count = port.Read(buffer, chunk.Count > 0 ? driver.GapMs : 100);

            var now = Environment.TickCount64;
            if (count > 0)
            {
                chunk.AddRange(buffer.AsSpan(0, count));
                lastData = lastByte = now;
                if (chunk.Count < 512) continue; // gather until the meter pauses
            }
            if (chunk.Count > 0 && (now - lastByte >= driver.GapMs || chunk.Count >= 512))
            {
                var bytes = chunk.ToArray();
                chunk.Clear();
                BytesReceived?.Invoke(bytes);
                var frames = driver.Receive(bytes);
                foreach (var frame in frames) FrameReceived?.Invoke(frame);
                if (frames.Count > 0) everDecoded = true;
                else if (!everDecoded) StatusChanged?.Invoke("Data arriving, but not decodable yet. Check the meter type.");
            }
            else if (chunk.Count == 0 && now - lastData >= driver.ReadTimeoutMs || port is null)
            {
                lastData = now;
                var frames = driver.Timeout();
                foreach (var frame in frames) FrameReceived?.Invoke(frame);
                if (port is not null)
                {
                    everDecoded = false;
                    StatusChanged?.Invoke("No data. Is data output switched on at the meter?");
                }
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_thread.IsAlive) _thread.Join(3000);
    }
}
