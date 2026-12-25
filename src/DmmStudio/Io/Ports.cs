using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace DmmStudio.Io;

public interface IMeterPort : IDisposable
{
    /// <summary>Returns as soon as some bytes arrive, or 0 after the timeout.</summary>
    int Read(byte[] buffer, int timeoutMs);
    void Write(byte[] data);
}

/// <summary>A selectable port: a COM port, a UNI-T USB cable ("USB1", ...) or none for the demo meters.</summary>
public sealed record PortChoice(string Name, string Description, string? HidPath = null)
{
    public override string ToString() => Description.Length == 0 ? Name : $"{Name}  —  {Description}";

    public IMeterPort Open(int baud) =>
        HidPath is null ? new ComPort(Name, baud) : new HidCable(HidPath, baud);
}

public static class Ports
{
    public static IReadOnlyList<PortChoice> All()
    {
        var list = new List<PortChoice>();
        var usb = 1;
        foreach (var path in HidCable.Find())
            list.Add(new PortChoice($"USB{usb++}", "UNI-T USB cable", path));

        using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        var coms = map?.GetValueNames().Select(n => map.GetValue(n) as string).OfType<string>() ?? [];
        foreach (var name in coms.Distinct().OrderBy(n => n.Length).ThenBy(n => n))
            list.Add(new PortChoice(name, ""));
        return list;
    }
}

/// <summary>
/// A COM port at 8N1. DTR is on and RTS off because the optical RS-232 cables are powered from them.
/// Adapted from OpenLCR Studio's SerialLine.
/// </summary>
public sealed class ComPort : IMeterPort
{
    private readonly SafeFileHandle _handle;

    public ComPort(string port, int baud)
    {
        _handle = Native.CreateFileW(@"\\.\" + port, Native.GenericRead | Native.GenericWrite, 0, 0, Native.OpenExisting, 0, 0);
        if (_handle.IsInvalid) Native.Fail();
        try
        {
            var dcb = new Dcb { Length = (uint)Marshal.SizeOf<Dcb>() };
            if (!GetCommState(_handle, ref dcb)) Native.Fail();
            dcb.BaudRate = (uint)baud;
            dcb.ByteSize = 8;
            dcb.Parity = 0;
            dcb.StopBits = 0;   // one stop bit
            dcb.Flags = 0x11;   // binary, DTR enabled, RTS disabled, no flow control
            if (!SetCommState(_handle, ref dcb)) Native.Fail();
            PurgeComm(_handle, 0x0F);
        }
        catch
        {
            _handle.Dispose();
            throw;
        }
    }

    public void Write(byte[] data)
    {
        SetTimeouts(0, 1000);
        if (!Native.WriteFile(_handle, data, data.Length, out var written, 0)) Native.Fail();
        if (written != data.Length) throw new IOException("The serial port did not accept the request.");
    }

    public int Read(byte[] buffer, int timeoutMs)
    {
        SetTimeouts(timeoutMs, 0);
        if (!Native.ReadFile(_handle, buffer, buffer.Length, out var count, 0)) Native.Fail();
        return count;
    }

    public void Dispose() => _handle.Dispose();

    private void SetTimeouts(int readMs, int writeMs)
    {
        var timeouts = new CommTimeouts
        {
            ReadInterval = uint.MaxValue,
            ReadMultiplier = readMs > 0 ? uint.MaxValue : 0,
            ReadConstant = (uint)readMs,
            WriteConstant = (uint)writeMs,
        };
        if (!SetCommTimeouts(_handle, ref timeouts)) Native.Fail();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Dcb
    {
        public uint Length, BaudRate, Flags;
        public ushort Reserved, XonLimit, XoffLimit;
        public byte ByteSize, Parity, StopBits, XonChar, XoffChar, ErrorChar, EofChar, EventChar;
        public ushort Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CommTimeouts
    {
        public uint ReadInterval, ReadMultiplier, ReadConstant, WriteMultiplier, WriteConstant;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetCommState(SafeFileHandle handle, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommState(SafeFileHandle handle, ref Dcb dcb);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetCommTimeouts(SafeFileHandle handle, ref CommTimeouts timeouts);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PurgeComm(SafeFileHandle handle, uint flags);
}

internal static class Native
{
    public const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, OpenExisting = 3;
    public const uint ShareReadWrite = 3, Overlapped = 0x40000000;

    public static void Fail()
    {
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        throw new IOException(error.Message, error);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ReadFile(SafeFileHandle handle, [Out] byte[] buffer, int size, out int count, nint overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool WriteFile(SafeFileHandle handle, byte[] buffer, int size, out int count, nint overlapped);
}
