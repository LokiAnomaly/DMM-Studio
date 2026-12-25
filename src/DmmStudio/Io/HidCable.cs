using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DmmStudio.Io;

/// <summary>
/// The UNI-T USB cable with a HE2325U (04FA:2490) or WCH CH9325 (1A86:E008) chip. It is a HID device,
/// so no driver is needed. This replaces he2325u.dll; the report layout follows that DLL.
/// </summary>
public sealed class HidCable : IMeterPort
{
    private const int ReportLength = 9; // report id + 8 bytes

    private readonly SafeFileHandle _handle;
    private readonly FileStream _stream;
    private readonly byte[] _report = new byte[ReportLength];
    private readonly Queue<byte> _received = new();
    private Task<int>? _pending;

    public HidCable(string path, int baud)
    {
        _handle = Native.CreateFileW(path, Native.GenericRead | Native.GenericWrite, Native.ShareReadWrite, 0,
            Native.OpenExisting, Native.Overlapped, 0);
        if (_handle.IsInvalid) Native.Fail();

        // Feature report: id 0, baud rate as 32-bit little endian, then 3 (8 data bits).
        byte[] setup = [0, (byte)baud, (byte)(baud >> 8), (byte)(baud >> 16), (byte)(baud >> 24), 3];
        if (!HidD_SetFeature(_handle, setup, setup.Length))
        {
            var error = Marshal.GetLastWin32Error();
            _handle.Dispose();
            throw new IOException($"The USB cable rejected the baud rate (Windows error {error}).");
        }
        _stream = new FileStream(_handle, FileAccess.ReadWrite, 0, isAsync: true);
    }

    public int Read(byte[] buffer, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        // The chip reports about every 12 ms, also when it has no data.
        while (_received.Count == 0)
        {
            _pending ??= _stream.ReadAsync(_report, 0, ReportLength);
            var left = (int)Math.Max(0, deadline - Environment.TickCount64);
            try
            {
                if (!_pending.Wait(left)) return 0;
                var length = _pending.Result;
                _pending = null;
                if (length >= 2)
                {
                    var count = Math.Min(_report[1] & 0x07, length - 2);
                    for (var i = 0; i < count; i++) _received.Enqueue(_report[2 + i]);
                }
            }
            catch (AggregateException e)
            {
                throw new IOException("The USB cable stopped responding.", e.InnerException);
            }
            if (_received.Count == 0 && Environment.TickCount64 >= deadline) return 0;
        }
        var n = 0;
        while (n < buffer.Length && _received.Count > 0) buffer[n++] = _received.Dequeue();
        return n;
    }

    public void Write(byte[] data)
    {
        for (var offset = 0; offset < data.Length; offset += 7)
        {
            var count = Math.Min(7, data.Length - offset);
            var report = new byte[ReportLength];
            report[1] = (byte)(0xF0 | count);
            Array.Copy(data, offset, report, 2, count);
            _stream.Write(report, 0, report.Length);
        }
    }

    public void Dispose() => _stream.Dispose(); // closes the handle and cancels a pending read

    public static IReadOnlyList<string> Find()
    {
        HidD_GetHidGuid(out var hid);
        const uint Present = 0;
        if (CM_Get_Device_Interface_List_SizeW(out var size, ref hid, null, Present) != 0 || size <= 1) return [];
        var list = new char[size];
        if (CM_Get_Device_Interface_ListW(ref hid, null, list, size, Present) != 0) return [];
        return new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => p.Contains("vid_1a86&pid_e008", StringComparison.OrdinalIgnoreCase)
                     || p.Contains("vid_04fa&pid_2490", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid guid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_SetFeature(SafeFileHandle handle, byte[] report, int length);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid guid, string? id, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(ref Guid guid, string? id, [Out] char[] buffer, int length, uint flags);
}
