using static Dmm.Core.Common;
using U = Dmm.Core.UnitCode;

namespace Dmm.Core;

/// <summary>UNI-T and compatible protocols, ported from ut.cpp by Henrik Haftmann.</summary>
public abstract class UniTDriver : PacketDriver
{
    protected int Counts { get; }

    protected UniTDriver(int counts) => Counts = counts;

    protected static Features Collect(byte[] packet, byte[] table, bool beep = false, bool diode = false)
    {
        var f = CollectBits(packet, table);
        if (beep) f |= Features.Beep;
        if (diode) f |= Features.Diode;
        return f;
    }

    private static bool OddParity(byte b) => (System.Numerics.BitOperations.PopCount(b) & 1) != 0;

    /// <summary>Odd parity on every byte, 0x3x payload and CR LF; strips the parity bits.</summary>
    protected static bool CheckParity(byte[] p, bool twice = false)
    {
        var n = p.Length;
        if (twice && !p.AsSpan(0, n / 2).SequenceEqual(p.AsSpan(n / 2))) return false;
        // Each copy has its own CR LF. (The original demanded 0x3x at the first copy's CR, so no
        // doubled packet could ever pass.)
        var length = twice ? n / 2 : n;
        for (var i = 0; i < n; i++)
        {
            if (!OddParity(p[i])) return false;
            p[i] &= 0x7F;
            var at = i % length;
            if (at < length - 2 ? p[i] >> 4 != 3 : p[i] != (at == length - 2 ? 0x0D : 0x0A)) return false;
        }
        return true;
    }

    /// <summary>0x3x at the positions set in <paramref name="mask"/>, then CR LF.</summary>
    protected static bool CheckMask(byte[] p, uint mask)
    {
        for (var i = 0; mask != 0; mask >>= 1, i++)
            if ((mask & 1) != 0 && p[i] >> 4 != 3) return false;
        return p[^2] == 0x0D && p[^1] == 0x0A;
    }

    /// <summary>Digits with decimal point and suppressed leading zeroes.</summary>
    protected static string Number(ReadOnlySpan<byte> numbers, int count, int point, bool negative)
    {
        var text = negative ? "-" : "";
        var pass = false;
        for (var i = 0; i < count; i++)
        {
            if (i == point) text += '.';
            var c = (char)numbers[i];
            if (i >= point - 1 || c != '0') pass = true;
            if (pass) text += c;
        }
        return text;
    }

    protected static Frame Single(Features features, Readout ro) => new(features, [ro]);
}

/// <summary>UT60A, UT60E and Voltcraft VC-820/840: raw LCD segments.</summary>
public sealed class Ut60A : UniTDriver
{
    private static readonly byte[] Segments = [0x7D, 0x05, 0x5B, 0x1F, 0x27, 0x3E, 0x7E, 0x15, 0x7F, 0x3F];
    private static readonly byte[] Table = Bits("140 120 110 131 377 377 130 001 377 377 377 377 377 003 002");

    public Ut60A(int counts) : base(counts)
    {
        Size = 14;
        Baud = 2400;
        ReadTimeoutMs = 5000;
    }

    private static char Digit(int high, int low, ref long z)
    {
        var c = (byte)(((high << 4) + low) & 0x7F);
        switch (c)
        {
            case 0x68: z = -1; return 'L';
            case 0x67: z = -1; return 'H';
            case 0x00: return ' ';
            default:
                var i = Array.IndexOf(Segments, c);
                if (i < 0) return '?';
                z = z * 10 + i;
                return (char)('0' + i);
        }
    }

    public override Frame? Decode(byte[] p)
    {
        for (var j = 0; j < Size; j++)
        {
            if (p[j] >> 4 != j + 1) return null;
            p[j] &= 0x0F;
        }
        var ro = new Readout();
        var negative = (p[1] & 8) != 0;
        var point = 4;
        long z = 0;
        var text = negative ? "-" : "";
        for (var i = 0; i < 4; i++)
        {
            var q = 1 + 2 * i;
            if (i != 0 && (p[q] & 8) != 0)
            {
                text += '.';
                point = i;
            }
            text += Digit(p[q], p[q + 1], ref z);
        }
        ro.Digits = text;

        if ((p[9] & 0x04) != 0) ro.Prefix = -9;
        else if ((p[9] & 0x08) != 0) ro.Prefix = -6;
        else if ((p[10] & 0x08) != 0) ro.Prefix = -3;
        else if ((p[9] & 0x02) != 0) ro.Prefix = 3;
        else if ((p[10] & 0x02) != 0) ro.Prefix = 6;

        if ((p[10] & 0x04) != 0) ro.Unit = U.Percent;
        else if ((p[13] & 0x01) != 0) ro.Unit = U.Celsius;
        else if ((p[11] & 0x08) != 0) ro.Unit = U.Farad;
        else if ((p[12] & 0x02) != 0) ro.Unit = U.Hertz;
        else if ((p[11] & 0x04) != 0) ro.Unit = U.Ohm;
        else if ((p[12] & 0x08) != 0) ro.Unit = U.Ampere;
        else if ((p[12] & 0x04) != 0) ro.Unit = U.Volt;

        var f = Collect(p, Table);
        var exponent = point + ro.Prefix - 4;
        ro.Value = z >= 0 ? E10(negative, z, exponent) : double.NaN;
        MinMax(ro, f, Counts, exponent);
        return Single(f, ro);
    }
}

/// <summary>UT60F and UT60G: each packet is sent twice.</summary>
public sealed class Ut60G : UniTDriver
{
    private static readonly byte[] Units = [0, 1, 4, 2, 6, 2, 3, 0, 0, 5, 0, 1, 0, 5, 0, 5];
    private static readonly byte[] Scales = [0, 0x0F, 0x12, 0x11, 0x00, 0x11, 0x06, 0, 0, 0x10, 0, 0x2F, 0, 0x2B, 0, 0x0D];
    private static readonly byte[] Table = Bits("061 377 377 377 377 377 073 101 377 377 377 377 377 102 103");

    public Ut60G(int counts) : base(counts)
    {
        Size = 22;
        Baud = 19200;
    }

    public override Frame? Decode(byte[] p)
    {
        if (!CheckParity(p, twice: true)) return null;
        var mode = p[5] &= 0x0F;
        var ro = new Readout { Unit = (U)Units[mode] };
        int scaleBase = Scales[mode];
        var scaleAdd = p[0] & 0x07;
        if (mode == 2 && scaleAdd == 0) scaleBase = 0;
        if (mode == 11 && scaleAdd == 4) scaleBase = 0x0E - 4;
        var point = DecimalPoint(scaleBase, scaleAdd, out var prefix);
        ro.Prefix = prefix;

        bool negative = (p[6] & 4) != 0, overload = (p[6] & 1) != 0;
        var numbers = overload ? " 0L  "u8.ToArray() : p[1..6];
        ro.Digits = Number(numbers, 4, point, negative);

        var f = Collect(p, Table, mode == 5, mode == 1);
        if (scaleBase != 0) scaleBase = (scaleBase & 0x1F) - 0x12;
        scaleBase += scaleAdd;
        ro.Value = overload ? double.NaN : E10(negative, ParseDigits(numbers, 0, out _), scaleBase);
        MinMax(ro, f, Counts, scaleBase);
        return Single(f, ro);
    }
}

/// <summary>UT61B, UT61C, UT61D and Vichy VC99.</summary>
public sealed class Ut61B : UniTDriver
{
    private static readonly byte[] Table = Bits("102 113 112 072 377 377 071 075 377 377 377 104 105 073 074");

    public Ut61B(int counts) : base(counts)
    {
        Size = 14;
        Baud = 2400;
    }

    public override Frame? Decode(byte[] p)
    {
        if (!CheckMask(p, 0x5E)) return null;
        var point = p[6] & 0x0F;
        point = point switch { 4 => 3, 0 => 4, _ => point };

        var ro = new Readout();
        var text = p[0] == '-' ? "-" : "";
        for (var i = 0; i < 4; i++)
        {
            if (i == point) text += '.';
            text += (char)p[i + 1] switch { '?' => ' ', ':' => 'L', var c => c };
        }
        ro.Digits = text;

        if ((p[8] & 0x02) != 0) ro.Prefix = -9;
        else ro.Prefix = (p[9] >> 4) switch { 1 => 6, 2 => 3, 4 => -3, 8 => -6, _ => 0 };

        if ((p[9] & 0x02) != 0) ro.Unit = U.Percent;
        else ro.Unit = p[10] switch
        {
            0x01 => U.Fahrenheit, 0x02 => U.Celsius, 0x04 => U.Farad, 0x08 => U.Hertz,
            0x20 => U.Ohm, 0x40 => U.Ampere, 0x80 => U.Volt, _ => U.None,
        };

        var f = Collect(p, Table);
        var exponent = point + ro.Prefix - 4;
        // Same as strtol() on the packet: optional sign, then exactly four digits.
        var sign = p[0] is (byte)'+' or (byte)'-' ? 1 : 0;
        var z = ParseDigits(p, sign, out var end);
        ro.Value = end == 5 ? E10(false, p[0] == '-' ? -z : z, exponent) : double.NaN;
        MinMax(ro, f, Counts, exponent);
        return Single(f, ro);
    }
}

/// <summary>UT61E.</summary>
public sealed class Ut61E : UniTDriver
{
    private static readonly byte[] Units = [5, 1, 4, 2, 9, 2, 3, 0, 0, 0, 0, 1, 0, 5, 0, 5];
    private static readonly byte[] Scales = [0x10, 0x0F, 0x31, 0x11, 0x00, 0x11, 0x07, 0, 0, 0, 0, 0x4E, 0, 0x2B, 0, 0x0D];
    private static readonly byte[] Table = Bits("071 377 377 101 377 377 131 121 377 377 377 111 112 122 123");

    public Ut61E(int counts) : base(counts)
    {
        Size = 14;
        Baud = 19200;
    }

    public override Frame? Decode(byte[] p)
    {
        if (!CheckParity(p)) return null;
        var mode = p[6] &= 0x0F;
        if ((p[10] & 1) != 0) mode = 2;
        if ((p[7] & 8) != 0) mode = 4;
        var ro = new Readout { Unit = (U)Units[mode] };
        int scaleBase = Scales[mode];
        var scaleAdd = p[0] & 0x07;
        switch (mode)
        {
            case 2: if (scaleAdd >= 2) scaleBase = 0x10; break;
            case 4: scaleAdd = -1; break;
            case 0x0B: scaleAdd = scaleAdd == 4 ? 0 : scaleAdd + 1; break;
        }
        var point = DecimalPoint(scaleBase, scaleAdd, out var prefix);
        ro.Prefix = prefix;

        bool negative = (p[7] & 4) != 0, overload = (p[7] & 1) != 0;
        var numbers = p[1..7];
        if (overload) numbers = " 0L  "u8.ToArray();
        else if ((p[9] & 8) != 0)
        {
            numbers = " UL  "u8.ToArray();
            overload = true;
        }
        ro.Digits = Number(numbers, 5, point, negative);

        var f = Collect(p, Table, mode == 5, mode == 1);
        if (scaleBase != 0) scaleBase = (scaleBase & 0x1F) - 0x13;
        scaleBase += scaleAdd;
        ro.Value = overload ? double.NaN : E10(negative, ParseDigits(numbers, 0, out _), scaleBase);
        MinMax(ro, f, Counts, scaleBase);
        return Single(f, ro);
    }
}

/// <summary>UT70B and UT803.</summary>
public sealed class Ut70B : UniTDriver
{
    private static readonly byte[] Units = [0, 1, 4, 2, 7, 2, 3, 13, 6, 5, 0, 1, 0, 5, 0, 5];
    private static readonly byte[] Scales = [0, 0x0F, 0x12, 0x11, 0x00, 0x11, 0x06, 0x13, 0x00, 0x0D, 0, 0x0E, 0, 0x2B, 0, 0x10];
    private static readonly byte[] Table = Bits("061 377 377 377 377 377 073 101 377 377 377 071 072 102 103");

    public Ut70B(int counts) : base(counts)
    {
        Size = 22;
        Baud = counts > 4000 ? 19200 : 2400;
        ReadTimeoutMs = 6000;
    }

    private static bool Terminated(IReadOnlyList<byte> b, int at) => b[at] == 0x0D && b[at + 1] == 0x8A;

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        while (true)
        {
            // The UT803 cable sometimes swallows one byte of the doubled packet (21 instead of 22).
            if (buffer.Count == 21 && (Terminated(buffer, 9) || Terminated(buffer, 19)))
            {
                var copy = buffer.GetRange(Terminated(buffer, 9) ? 0 : 10, 11).ToArray();
                buffer.Clear();
                if (Decode(copy) is { } single) frames.Add(single);
                return;
            }
            if (buffer.Count < Size) return;
            if (Decode(buffer.GetRange(0, Size).ToArray()) is { } frame)
            {
                frames.Add(frame);
                buffer.RemoveRange(0, Size);
            }
            else buffer.RemoveAt(0);
        }
    }

    /// <summary>Takes a doubled packet (22 bytes) or a single repaired one (11 bytes).</summary>
    public override Frame? Decode(byte[] p)
    {
        if (!CheckParity(p, twice: p.Length == 22)) return null;
        var mode = p[5] &= 0x0F;
        if ((p[6] & 0x08) != 0)
            switch (mode)
            {
                case 2: if (Counts == 4000) mode = 7; break;
                case 4: mode = 8; break;
                case 9: if (Counts > 4000) mode = 15; break;
                case 15: if (Counts > 4000) mode = 9; break;
            }
        var ro = new Readout { Unit = (U)Units[mode] };
        int scaleBase = Scales[mode];
        var scaleAdd = p[0] & 0x07;
        if (ro.Unit == U.Percent) scaleBase = 0x0D;
        if (Counts > 4000)
        {
            if (mode == 11) scaleBase = scaleAdd == 4 ? 0x0A : 0x2F;
            if (mode == 2 && scaleAdd == 0) scaleBase = 0;
        }
        var point = DecimalPoint(scaleBase, scaleAdd, out var prefix);
        ro.Prefix = prefix;

        bool negative = (p[6] & 4) != 0, overload = (p[6] & 1) != 0;
        var numbers = overload ? " 0L  "u8.ToArray() : p[1..6];
        ro.Digits = Number(numbers, 4, point, negative);

        var f = Collect(p, Table, mode == 5, mode == 1);
        if (mode == 14) f |= Features.Beta;
        if (scaleBase != 0) scaleBase = (scaleBase & 0x1F) - 0x12;
        scaleBase += scaleAdd;
        ro.Value = overload ? double.NaN : E10(negative, ParseDigits(numbers, 0, out _), scaleBase);
        MinMax(ro, f, Counts, scaleBase);
        return Single(f, ro);
    }
}

/// <summary>UT70D: answers a request byte.</summary>
public sealed class Ut70D : UniTDriver
{
    private static readonly byte[] Units = [3, 9, 4, 0, 0, 5, 5, 0, 0, 0, 0, 1, 2, 1, 1, 1];
    private static readonly byte[] Scales = [0x06, 0x0F, 0x10, 0, 0, 0x0F, 0x0D, 0, 0, 0, 0, 0x0F, 0x11, 0x0D, 0x2F, 0x4E];
    private static readonly byte[] Table = Bits("377 032 377 377 377 377 040 026 377 377 377 377 377 377 377");

    public Ut70D(int counts) : base(counts)
    {
        Size = 12;
        GapMs = 200;
    }

    public override void Open() => Send([0x89]);

    public override IReadOnlyList<Frame> Timeout()
    {
        base.Timeout();
        Send([0x89]);
        return [];
    }

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        if (buffer.Count < Size) return;
        var frame = buffer.Count == Size ? Decode(buffer.ToArray()) : null;
        if (frame is not null) frames.Add(frame);
        buffer.Clear();
        Send([0x89]);
    }

    public override Frame? Decode(byte[] p)
    {
        if (p[11] != 0x0A) return null;
        for (var j = 0; j < 11; j++)
            if ((p[j] & 0xF0) == 0) return null;

        var mode = p[1] & 0x7F;
        if (mode == 0x61) mode = 0;
        mode >>= 3;
        switch (p[2] & 0x07)
        {
            case 4: mode = 2; break;
            case 5: mode = 1; break;
        }
        var ro = new Readout { Unit = (U)Units[mode] };
        int scaleBase = Scales[mode];
        var scaleAdd = p[2] >> 3 & 0x07;
        if (ro.Unit == U.Ohm && scaleAdd == 6)
        {
            ro.Unit = U.Siemens;
            scaleBase = 1;
        }
        var point = DecimalPoint(scaleBase, scaleAdd, out var prefix);
        ro.Prefix = prefix;

        var negative = (p[4] & 0x10) != 0;
        var start = 5;
        var digits = 5;
        if (p[start] == 0x3F) { start++; digits--; }
        var text = negative ? "-" : "";
        for (var i = 0; i < digits; i++)
        {
            if (i == point) text += '.';
            text += p[start + i] switch { 0x3F => ' ', 0x3E => 'L', var c => (char)c };
        }
        ro.Digits = text;

        var f = Collect(p, Table, diode: mode == 11);
        f ^= Features.Auto;
        if (p[1] is 0xF8 or 0xA9 or 0xB1) f |= Features.Ac;
        else if (p[1] is 0xF0 or 0xA8 or 0xB0) f |= Features.Dc;

        if (scaleBase != 0) scaleBase = (scaleBase & 0x1F) - 0x12;
        scaleBase += scaleAdd;
        p[10] = 0;
        var z = ParseDigits(p, start, out var end);
        ro.Value = p[end] != 0 ? double.NaN : E10(negative, z, scaleBase);
        MinMax(ro, f, Counts, scaleBase);
        return Single(f, ro);
    }
}

/// <summary>UT71A-E, UT804 and Voltcraft VC-920/940/960.</summary>
public sealed class Ut71B : UniTDriver
{
    private static readonly byte[] Units = [1, 1, 1, 1, 2, 3, 6, 5, 5, 5, 2, 1, 4, 7, 8, 9];
    private static readonly byte[] Scales = [0x4E, 0x4E, 0x4E, 0x4E, 0x10, 0x06, 0x00, 0x2B, 0x0D, 0x0F, 0x11, 0x0F, 0x10, 0x00, 0x00, 0x11];
    private static readonly byte[] Table = Bits("377 377 377 377 377 377 377 100 377 377 377 377 377 070 071");

    public Ut71B(int counts) : base(counts)
    {
        Size = 11;
        Baud = 2400;
    }

    public override Frame? Decode(byte[] p)
    {
        if (!CheckParity(p)) return null;
        var mode = p[6] & 0x0F;
        var ro = new Readout { Unit = (U)Units[mode] };
        int scaleBase = Scales[mode];
        var scaleAdd = p[5] & 0x07;
        if (mode == 12 && (p[8] & 4) != 0)
        {
            ro.Unit = U.Percent;
            scaleBase = 0x11;
        }
        var point = DecimalPoint(scaleBase, scaleAdd, out var prefix);
        ro.Prefix = prefix;

        var negative = mode != 12 && (p[8] & 4) != 0;
        var text = negative ? "-" : "";
        var letter = false;
        for (var i = 0; i < 5; i++)
        {
            if (i == point) text += '.';
            var z = (char)p[i];
            if (z == ':')
            {
                if (i == 4) { p[4] = (byte)'0'; break; } // four-digit mode
                z = ' ';
            }
            else if (z == ';') z = '-';
            else if (z == '<') { z = 'L'; letter = true; }
            else if (z == '?') { z = 'H'; letter = true; }
            else if (z == '0' && letter) z = 'O';
            else if (z == '1' && letter) z = 'I';
            text += z;
        }
        ro.Digits = text;

        var f = Collect(p, Table, mode == 10, mode == 11);
        if (ro.Unit == U.Percent) f &= ~Features.Auto;
        if (mode is 1 or 3 or 7 or 8 or 9 && (f & Features.Ac) == 0) f |= Features.Dc;

        if (scaleBase != 0) scaleBase = (scaleBase & 0x1F) - 0x12;
        scaleBase += scaleAdd - 1;
        p[5] = 0;
        var value = ParseDigits(p, 0, out var end);
        ro.Value = p[end] != 0 ? double.NaN : E10(negative, value, scaleBase);
        MinMax(ro, f, Counts, scaleBase);
        return Single(f, ro);
    }
}

/// <summary>UT81A/B scope meter and Voltcraft VC-1008: answers "Z".</summary>
public sealed class Ut81B : UniTDriver
{
    private const int ReadingLength = 41;
    private const int ScopeLength = ReadingLength + 320;
    private static readonly byte[] Table = Bits("377 377 377 240 377 377 070 230 377 377 377 377 377 120 377");

    public Ut81B(int counts) : base(counts)
    {
        ReadTimeoutMs = 5000;
        GapMs = 100;
    }

    private void Request() => Send([(byte)'Z', 0]);

    public override void Open() => Request();

    public override IReadOnlyList<Frame> Timeout()
    {
        base.Timeout();
        Request();
        return [];
    }

    protected override void Process(List<byte> buffer, List<Frame> frames)
    {
        if (buffer.Count < ReadingLength) return;
        var scope = (buffer[6] & 0x80) != 0;
        if (scope && buffer[0] == 0x5A && buffer.Count < ScopeLength) return;
        if (Decode(buffer.ToArray()) is { } frame) frames.Add(frame);
        buffer.Clear();
        Request();
    }

    private Readout Value(byte[] p, int start, Features f)
    {
        var src = Ascii(p.AsSpan(start, 10));
        var ro = new Readout { Value = ParseNumber(src, out _) };
        var i = 0;
        char Next() => i < src.Length ? src[i++] : '\0';
        while (i < src.Length && src[i] == ' ') i++;
        var text = "";
        var point = 0;
        char c;
        for (var n = 0; ; n++)
        {
            c = Next();
            if (c == '.') point = n;
            else if (c == 'L') ro.Value = double.NaN;
            else if (c != '-' && c is < '0' or > '9') break;
            text += c;
        }
        while (c == ' ') c = Next();
        ro.Digits = text;
        if (c != '\0')
        {
            var prefix = "num kM".IndexOf(c);
            if (prefix >= 0)
            {
                ro.Prefix = prefix * 3 - 9;
                c = i < src.Length ? src[i] : '\0';
            }
            var unit = c == '\0' ? -1 : "V?FHAVVV/V".IndexOf(c);
            if (unit >= 0) ro.Unit = (U)(unit + 1);
        }
        ro.Value *= E10(false, 1, ro.Prefix);
        int expo;
        switch (ro.Unit)
        {
            case U.Volt: expo = (sbyte)p[11] / 3 - 4; break;
            case U.Ohm: expo = (sbyte)p[18] - 1; break;
            case U.Ampere: expo = (sbyte)p[11] / 3 - 7; break;
            default:
                expo = ro.Prefix + point - 3;
                char first = text.Length > 0 ? text[0] : '\0', second = text.Length > 1 ? text[1] : '\0';
                if (first == '-' && second < '4' || first < '4') expo--;
                break;
        }
        MinMax(ro, f, Counts, expo);
        return ro;
    }

    public override Frame? Decode(byte[] p)
    {
        if (p.Length < ReadingLength || p[0] != 0x5A || p[1] != 0 || p[30] != 0 || p[39] != 0) return null;
        var scopeMode = (p[6] & 0x80) != 0;
        if (scopeMode ? p.Length < ScopeLength : p.Length != ReadingLength) return null;

        var mode = p[6] & 0x7F;
        var f = Collect(p, Table, mode == 5, mode == 6);
        f ^= Features.Hold;
        if (mode is 0 or 1 && (f & Features.Ac) == 0) f |= Features.Dc;

        List<Readout> readouts = [Value(p, 21, f)];
        if (p[33] != '-') readouts.Add(Value(p, 31, f));

        ScopeData? scope = null;
        if (scopeMode)
        {
            // Every second of the 320 samples; the trigger edge selects which.
            var start = ReadingLength + (p[15] == 0 ? 1 : 0);
            var samples = new sbyte[160];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = start + 2 * i < p.Length ? (sbyte)p[start + 2 * i] : (sbyte)0;
            scope = new ScopeData
            {
                Timebase = (sbyte)p[13] - 27,
                TimebaseAuto = p[9] != 0,
                TriggerX = (sbyte)p[14] + 80,
                TriggerY = (sbyte)p[16],
                TriggerSource = (byte)(p[15] << 7 | p[17] << 4),
                Deflection = (sbyte)p[11] - (mode != 0 ? 14 : 5),
                DeflectionAuto = p[8] != 0,
                Unit = mode == 1 ? U.Ampere : U.Volt,
                Offset = (sbyte)p[12],
                Samples = samples,
            };
        }
        return new Frame(f, readouts, scope);
    }
}

/// <summary>UT108 and UT109 automotive meters.</summary>
public sealed class Ut109 : UniTDriver
{
    private static readonly byte[] Units = [1, 1, 2, 1, 5, 5, 5, 13, 4];
    private static readonly byte[] Scales = [0x2F, 0x2D, 0x11, 0x2F, 0x2D, 0x2B, 0x2F, 0x00, 0x10];
    private static readonly byte[] Table = Bits("101 377 377 377 377 377 113 110 377 377 377 111 112 377 377");

    public Ut109(int counts) : base(counts) => Size = 13;

    public override Frame? Decode(byte[] p)
    {
        if (!CheckMask(p, 0x7FF)) return null;
        var mode = p[0] & 0x0F;
        if (mode > 8) return null;
        var shift = p[1] & 0x0F; // blue shift key
        if (shift > 2) return null;
        var ac = false;
        var ro = new Readout { Unit = (U)Units[mode] };
        int scaleBase = Scales[mode];
        var scaleAdd = p[2] & 0x07;
        if (mode == 1) scaleAdd ^= 1;
        if (mode == 7) scaleAdd = 0;

        if (shift != 0)
            switch (mode)
            {
                case 1: scaleAdd = 0; scaleBase = 0; ro.Unit = (U)(shift + 5); break;
                case 2:
                    scaleBase = 0x0C;
                    if (shift == 2) { ro.Unit = U.Farad; scaleBase = 0x07; }
                    break;
                case 7: scaleBase = 0x11; ro.Unit = U.Percent; break;
                default: ac = true; break;
            }

        var point = DecimalPoint(scaleBase, scaleAdd, out var prefix);
        ro.Prefix = prefix;

        var text = (p[8] & 4) != 0 ? "-" : "";
        for (var i = 0; i < 4; i++)
        {
            if (i == point) text += '.';
            text += (p[8] & 1) != 0 ? " OL "[i] : (char)p[i + 3];
        }
        if (mode == 7 && shift == 0) text += '0';
        ro.Digits = text;

        var f = Collect(p, Table, diode: mode == 3);
        if (mode == 2 && shift == 1) f |= Features.Beep;
        if (mode is 0 or 1 or 4 or 5 or 6) f |= ac ? Features.Ac : Features.Dc;

        if (scaleBase != 0) scaleBase = (scaleBase & 0x1F) - 0x12;
        scaleBase += scaleAdd;
        p[7] = 0;
        var z = ParseDigits(p, 3, out var end);
        if (mode == 7 && shift == 1) z *= 10;
        ro.Value = p[end] != 0 || (p[8] & 1) != 0 ? double.NaN : E10((p[8] & 4) != 0, z, scaleBase);
        MinMax(ro, f, Counts, scaleBase);
        return Single(f, ro);
    }
}

/// <summary>UT233 three-phase power clamp meter.</summary>
public sealed class Ut233 : UniTDriver
{
    private static readonly byte[] Table =
        Bits("240 377 377 377 270 377 260 377 377 377 377 253 252 377 377 273 272 271");

    public Ut233(int counts) : base(counts)
    {
        Size = 26;
        Baud = 2400;
    }

    private static Readout Value(byte[] p, int start, bool negative, int unit)
    {
        var point = p[start + 4] & 7;
        var text = negative ? "-" : "";
        var src = start;
        for (var i = 4; ;)
        {
            text += (char)p[src++];
            if (--i == 0) break;
            if (i == point) text += '.';
            if (i == 2 && point == 4) text += ':';
        }
        var ro = new Readout
        {
            Digits = text,
            Prefix = unit == 8 || unit is >= 15 and < 20 ? 3 : 0,
            // Volt stands in for Ampere so the range is not limited to 10 A.
            Unit = (U)(unit == 5 ? 1 : unit),
        };
        ro.Value = ParseNumber(text, out _) * E10(false, 1, ro.Prefix);
        MinMax(ro, Features.Ac, 9999, ro.Prefix - point);
        ro.Unit = (U)unit;
        return ro;
    }

    public override Frame? Decode(byte[] p)
    {
        if (!CheckMask(p, 0xFFFFFF)) return null;
        var mode = p[0] & 7;
        int[] units = [8, 15, 16, 0, 20, 4, 0, 0];
        List<Readout> readouts =
        [
            Value(p, 3, (p[20] & 4) != 0, units[mode]),
            Value(p, 8, false, 1),
            Value(p, 13, false, 5),
        ];
        var f = CollectBits(p, Table);
        if (mode == 3) f |= Features.CosPhi;
        if (mode == 4) f |= Features.Phi;
        return new Frame(f, readouts);
    }
}

/// <summary>UT325 dual thermometer.</summary>
public sealed class Ut325 : UniTDriver
{
    public Ut325(int counts) : base(counts)
    {
        Size = 19;
        Baud = 2400;
    }

    public override Frame? Decode(byte[] p)
    {
        if (!CheckMask(p, 0x13FFF)) return null;

        var text = "";
        for (var i = 1; i < 5; i++)
        {
            text += p[i] switch { 0x3A => ' ', 0x3B => '-', var c => (char)c };
            if (i == 3 && (p[0] & 2) != 0) text += '.';
        }
        var value = ParseNumber(text, out var length);
        var first = new Readout
        {
            Digits = text,
            Unit = (p[5] & 3) switch { 1 => U.Celsius, 2 => U.Fahrenheit, 3 => U.Kelvin, _ => U.None },
            Description = new[] { "T1", "T2", "T1-T2", "T1-T2" }[p[13] & 3],
            Min = -200,
            Max = 1600,
            Value = length > 0 && length == text.Length ? value : double.NaN,
        };

        var memory = Ascii([p[6], p[7]]);
        var second = new Readout { Digits = memory, Value = (long)ParseNumber(memory, out _) };

        var time = Ascii([p[11], p[12], (byte)':', p[9], p[10]]);
        var third = new Readout
        {
            Digits = time,
            Unit = U.Second,
            Value = (long)ParseNumber(time, out _) * 60
                    + (long)ParseNumber(time.Length > 3 ? time[3..] : "", out _),
        };

        var fourth = new Readout
        {
            Min = -200,
            Max = 1600,
            Description = "T" + (char)('2' - ((p[13] ^ p[13] >> 1) & 1)),
        };
        if (p[15] != 0)
        {
            int t = (short)(p[14] | p[15] << 8);
            t = t >= 0 ? t - 15697 : -(t + 16942);
            fourth.Value = t * 0.05;
            fourth.Digits = fourth.Value.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            fourth.Unit = U.Celsius;
        }
        return new Frame(Features.None, [first, second, third, fourth]);
    }
}
