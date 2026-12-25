using System.Globalization;
using System.Text;
using static Dmm.Core.Common;

namespace Dmm.Core;

/// <summary>Metex ME-22T and M4650CR (Metex.cpp).</summary>
public sealed class Metex : PacketDriver
{
    public Metex(bool m4650)
    {
        Size = 14;
        Baud = m4650 ? 1200 : 2400;
    }

    private void Request() => Send([0xC4]);

    public override void Open() => Request();

    public override IReadOnlyList<Frame> Timeout()
    {
        base.Timeout();
        Request();
        return [];
    }

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        var before = frames.Count;
        base.Process(buffer, frames);
        if (frames.Count > before) Request();
    }

    public override Frame? Decode(byte[] p)
    {
        for (var i = 0; i < Size; i++) p[i] &= 0x7F;
        if (p[13] != '\r') return null;
        var ro = new Readout { Digits = Ascii(p.AsSpan(2, 7)) };
        ro.Value = ParseNumber(ro.Digits, out _);
        for (var a = 9; a < 13; a++)
        {
            if (p[a] == ' ') continue;
            var prefix = "pnum KMG".IndexOf((char)p[a]);
            if (prefix >= 0)
            {
                ro.Prefix = (prefix - 4) * 3;
                ro.Value *= Math.Pow(10, ro.Prefix);
                a++;
            }
            var unit = " VOFHAC".IndexOf((char)p[a]);
            if (unit >= 0) ro.Unit = (UnitCode)unit;
            else ro.CustomUnit = Ascii(p.AsSpan(a, 13 - a)).Trim();
            break;
        }
        var f = Encoding.Latin1.GetString(p, 0, 2) switch
        {
            "AC" => Features.Ac, "DC" => Features.Dc, "HF" => Features.Hfe, "DI" => Features.Diode, _ => Features.None,
        };
        return new Frame(f, [ro]);
    }
}

/// <summary>TongHui TH1942 bench meter (th.cpp).</summary>
public sealed class TongHui : Driver
{
    private void Request() => Send(":FETCH?\r"u8.ToArray());

    public override void Open() => Request();

    public override IReadOnlyList<Frame> Timeout()
    {
        base.Timeout();
        Request();
        return [];
    }

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        // The reply starts with the echo of the 8-byte request.
        if (buffer.Count < 9 || buffer[^1] is not ((byte)'\r' or (byte)'\n')) return;
        var digits = Encoding.Latin1.GetString(buffer.ToArray(), 8, buffer.Count - 9).Trim();
        buffer.Clear();
        var value = ParseNumber(digits, out var length);
        if (length > 0) frames.Add(new Frame(Features.None, [new Readout { Digits = digits, Value = value }]));
        Request();
    }
}

/// <summary>Fluke 8808A bench meter (Fluke.cpp).</summary>
public sealed class Fluke8808A : Driver
{
    private void Measure() => Send("MEAS?\r"u8.ToArray());

    public override void Open() => Send("FORMAT 2\rVAL?\r"u8.ToArray());

    public override IReadOnlyList<Frame> Timeout()
    {
        base.Timeout();
        Measure();
        return [];
    }

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        int end;
        while ((end = buffer.IndexOf((byte)'\r')) >= 0)
        {
            var line = Encoding.Latin1.GetString(buffer.ToArray(), 0, end).Trim();
            buffer.RemoveRange(0, end + 1);
            if (Parse(line) is not { } frame) continue; // echo or prompt
            frames.Add(frame);
            Measure();
        }
    }

    public static Frame? Parse(string line)
    {
        var features = Features.None;
        var readouts = new List<Readout>();
        foreach (var part in line.Split(',').Take(4))
        {
            var ro = new Readout { Value = ParseNumber(part, out var length) };
            if (length == 0) return null;
            var digits = part[..length];
            var i = length;
            while (i < part.Length && part[i] == ' ') i++;
            char At(int n) => n < part.Length ? part[n] : '\0';
            ro.Unit = At(i) switch
            {
                'V' => UnitCode.Volt, 'A' => UnitCode.Ampere, 'O' => UnitCode.Ohm, 'H' => UnitCode.Hertz,
                _ => UnitCode.None,
            };
            if (ro.Unit != UnitCode.None)
            {
                while (At(++i) is 'A' or 'D')
                {
                    features |= At(i) == 'A' ? Features.Ac : Features.Dc;
                    i++; // the 'C'
                }
                var e = digits.IndexOf('E');
                if (e >= 0 && int.TryParse(digits[(e + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ex)
                    && ex % 3 == 0)
                {
                    ro.Prefix = ex;
                    digits = digits[..e];
                }
            }
            ro.Digits = digits.Trim();
            readouts.Add(ro);
        }
        return new Frame(features, readouts);
    }
}

/// <summary>Built-in simulator: noisy sine waves, no hardware needed (demo.cpp).</summary>
public sealed class Demo : Driver
{
    private readonly int _count;
    private readonly Random _random = new();
    private double _angle;
    private uint _features = (uint)(Features.Dc | Features.Ac) + 63;

    public Demo(int count)
    {
        _count = count;
        Baud = 0;
        ReadTimeoutMs = 250;
    }

    protected override void Process(List<byte> buffer, List<Frame> frames) => buffer.Clear();

    public override IReadOnlyList<Frame> Timeout()
    {
        var readouts = new List<Readout>();
        for (var i = 0; i < _count; i++)
        {
            var value = Math.Sin(_angle) * 10 + _random.Next(-100, 101) / 100.0;
            _angle += 0.1;
            readouts.Add(new Readout
            {
                Value = value,
                Digits = value.ToString(_count == 2 ? "+0.000;-0.000" : "0.000", CultureInfo.InvariantCulture),
                Unit = (UnitCode)(i + 1),
                Min = -11,
                Max = 11,
            });
        }
        var f = (Features)(_features-- & 0xFFC0);
        return [new Frame(f, readouts)];
    }
}
