using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Dmm.Core;

namespace DmmStudio;

/// <summary>
/// DDE server compatible with the original: =DMM|'UT61E@COM2'!value. Items: value, unit, min, max,
/// feature, trace, with an optional readout index. Must be created on a thread with a message loop.
/// </summary>
public sealed class DdeServer : IDisposable
{
    private const int CfText = 1, CfUnicode = 13;
    private const uint XtypConnect = 0x1062, XtypWildConnect = 0x20E2, XtypAdvStart = 0x1030,
        XtypAdvReq = 0x2022, XtypRequest = 0x20B0;
    private const uint DnsRegister = 1, DnsUnregister = 2;
    private const int CodePageUnicode = 1200;

    private readonly Callback _callback; // kept alive for the native side
    private uint _instance;
    private readonly nint _service;
    private nint _topic;
    private readonly uint _xlTable;
    private Frame? _frame;

    /// <summary>Text values use a decimal point instead of the Windows decimal sign.</summary>
    public bool DecimalPoint { get; set; }

    public DdeServer()
    {
        _callback = OnDde;
        if (DdeInitializeW(ref _instance, _callback, 0, 0) != 0) throw new InvalidOperationException("DDE is not available.");
        _xlTable = RegisterClipboardFormatW("XlTable");
        _service = Handle("DMM");
        DdeNameService(_instance, _service, 0, DnsRegister);
    }

    public void SetTopic(string topic)
    {
        if (_topic != 0) DdeFreeStringHandle(_instance, _topic);
        _topic = Handle(topic);
        _frame = null;
    }

    public void Publish(Frame frame)
    {
        _frame = frame;
        if (_instance != 0) DdePostAdvise(_instance, 0, 0);
    }

    private nint Handle(string text) => DdeCreateStringHandleW(_instance, text, CodePageUnicode);

    private nint Data(byte[] bytes, nint item, uint format) =>
        DdeCreateDataHandle(_instance, bytes, (uint)bytes.Length, 0, item, format, 0);

    private nint OnDde(uint type, uint format, nint conversation, nint first, nint second, nint data, nint d1, nint d2)
    {
        switch (type)
        {
            case XtypConnect:
                return _topic != 0 && DdeCmpStringHandles(first, _topic) == 0 && DdeCmpStringHandles(second, _service) == 0 ? 1 : 0;
            case XtypWildConnect:
            {
                if (_topic == 0) return 0;
                var pairs = new byte[IntPtr.Size * 4]; // {service, topic}, {0, 0}
                var values = new[] { _service, _topic };
                for (var i = 0; i < 2; i++)
                {
                    var b = IntPtr.Size == 8 ? BitConverter.GetBytes((long)values[i]) : BitConverter.GetBytes((int)values[i]);
                    b.CopyTo(pairs, i * IntPtr.Size);
                }
                return Data(pairs, 0, 0);
            }
            case XtypAdvStart:
                return format == CfText || format == CfUnicode || format == _xlTable ? 1 : 0;
            case XtypRequest:
            case XtypAdvReq:
                var name = new StringBuilder(64);
                DdeQueryStringW(_instance, second, name, (uint)name.Capacity, CodePageUnicode);
                return Item(name.ToString(), format, second);
            default:
                return 0;
        }
    }

    private nint Item(string text, uint format, nint item)
    {
        if (_frame is null) return 0;
        var letters = 0;
        while (letters < text.Length && char.IsLetter(text[letters])) letters++;
        var digitsAt = letters < text.Length && !char.IsLetterOrDigit(text[letters]) ? letters + 1 : letters;
        var index = 0;
        for (var i = digitsAt; i < text.Length && char.IsAsciiDigit(text[i]); i++) index = index * 10 + text[i] - '0';
        if (index >= _frame.Readouts.Count) return 0;
        var prefix = text[..letters];
        // Names may be abbreviated; an empty name means the value.
        var kind = new[] { "value", "unit", "trace", "min", "max", "feature" }
            .FirstOrDefault(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (kind is null) return 0;
        var ro = _frame.Readouts[index];

        double? number = kind switch { "value" => ro.Value, "min" => ro.Min, "max" => ro.Max, _ => null };
        var label = kind switch
        {
            "unit" => ro.BaseUnit,
            "feature" => _frame.Features.ToString(),
            "value" => $"{Format(ro.Value)} {ro.BaseUnit}".TrimEnd(),
            _ => number is { } n ? Format(n) : "",
        };

        if (format == _xlTable) return Data(Table(kind, number, label), item, format);
        if (format == CfText) return Data(Encoding.Latin1.GetBytes(label.Replace("Ω", "Ohm") + "\0"), item, format);
        if (format == CfUnicode) return Data(Encoding.Unicode.GetBytes(label + "\0"), item, format);
        return 0;
    }

    private string Format(double value) => double.IsNaN(value) ? "NaN"
        : value.ToString("G6", DecimalPoint ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture);

    /// <summary>Excel's XlTable clipboard format.</summary>
    private byte[] Table(string kind, double? number, string label)
    {
        var samples = kind == "trace" && _frame?.Scope is { } scope
            ? scope.Samples.Select(s => s * scope.SampleScale).ToArray()
            : null;
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write((ushort)0x10);                        // table header
        w.Write((ushort)4);
        w.Write((ushort)(samples?.Length ?? 1));      // rows
        w.Write((ushort)1);                           // columns
        if (samples is not null || number is { } v && !double.IsNaN(v))
        {
            var values = samples ?? [number!.Value];
            w.Write((ushort)1);                       // doubles
            w.Write((ushort)(8 * values.Length));
            foreach (var x in values) w.Write(x);
        }
        else if (number is null && kind != "trace")
        {
            var bytes = Encoding.Latin1.GetBytes(label.Replace("Ω", "Ohm"));
            w.Write((ushort)2);                       // string
            w.Write((ushort)(bytes.Length + 1));
            w.Write((byte)bytes.Length);
            w.Write(bytes);
        }
        else
        {
            w.Write((ushort)4);                       // #N/A
            w.Write((ushort)2);
            w.Write((ushort)42);
        }
        w.Flush();
        return stream.ToArray();
    }

    public void Dispose()
    {
        if (_instance == 0) return;
        DdeNameService(_instance, _service, 0, DnsUnregister);
        DdeUninitialize(_instance);
        _instance = 0;
    }

    private delegate nint Callback(uint type, uint format, nint conversation, nint first, nint second, nint data, nint d1, nint d2);

    [DllImport("user32.dll")] private static extern uint DdeInitializeW(ref uint instance, Callback callback, uint flags, uint reserved);
    [DllImport("user32.dll")] private static extern bool DdeUninitialize(uint instance);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint DdeCreateStringHandleW(uint instance, string text, int codePage);
    [DllImport("user32.dll")] private static extern bool DdeFreeStringHandle(uint instance, nint handle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint DdeQueryStringW(uint instance, nint handle, StringBuilder buffer, uint max, int codePage);
    [DllImport("user32.dll")] private static extern int DdeCmpStringHandles(nint a, nint b);
    [DllImport("user32.dll")] private static extern nint DdeNameService(uint instance, nint service, nint reserved, uint command);
    [DllImport("user32.dll")] private static extern nint DdeCreateDataHandle(uint instance, byte[] source, uint length, uint offset, nint item, uint format, uint command);
    [DllImport("user32.dll")] private static extern bool DdePostAdvise(uint instance, nint topic, nint item);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
}
