using System.Globalization;
using System.Text;

namespace Dmm.Core;

/// <summary>Helpers ported from dmm.cpp and ut.cpp.</summary>
internal static class Common
{
    /// <summary>Bit addresses written in octal, as in the original tables; 377 means "not present".</summary>
    public static byte[] Bits(string octal) =>
        octal.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => Convert.ToByte(s, 8)).ToArray();

    public static Features CollectBits(byte[] packet, byte[] table)
    {
        uint result = 0;
        for (var i = 0; i < table.Length; i++)
        {
            int bit = table[i];
            if (bit != 255 && (bit >> 3) < packet.Length && (packet[bit >> 3] & (1 << (bit & 7))) != 0)
                result |= 1u << i;
        }
        return (Features)result;
    }

    public static double E10(bool negative, double value, int exponent) =>
        (negative ? -value : value) * Math.Pow(10, exponent);

    /// <summary>Position of the decimal point (digits before it) and unit prefix for a range code.</summary>
    public static int DecimalPoint(int scaleBase, int scaleAdd, out int prefix)
    {
        var position = 4;
        var unit = 5;
        if (scaleBase != 0)
        {
            var allowed = (scaleBase >> 5) & 3;
            var special = (scaleBase & 0x80) != 0;
            scaleBase &= 0x1F;
            var scale = scaleBase + scaleAdd;
            var unitBase = scaleBase / 3;
            unit = scale / 3;
            position = scale % 3 + 1;
            if (special && scaleAdd == 0)
            {
                unit++;
                position -= 3;
            }
            if (allowed != 0 && unit == unitBase + allowed)
            {
                unit--;
                position += 3;
            }
        }
        prefix = (unit - 5) * 3;
        return position;
    }

    public static void MinMax(Readout ro, Features features, int counts, int exponent)
    {
        ro.CustomUnit = "";
        ro.Min = 0;
        ro.Max = E10(false, counts, exponent);
        switch (ro.Unit)
        {
            case UnitCode.Volt:
                if (ro.Max > 1000) ro.Max = 1000;
                if ((features & Features.Ac) == 0) features |= Features.Delta;
                break;
            case UnitCode.Ampere:
                if (ro.Max > 10) ro.Max = 10;
                if ((features & Features.Ac) == 0) features |= Features.Delta;
                break;
            case UnitCode.Celsius: ro.Min = -40; ro.Max = 1000; break;
            case UnitCode.Fahrenheit: ro.Min = -80; ro.Max = 1832; break;
            case UnitCode.Percent: ro.Max = 100; break;
            case UnitCode.Degree: ro.Max = 360; break;
        }
        if ((features & Features.Delta) != 0)
        {
            ro.Min = -ro.Max;
            if (ro.Unit == UnitCode.Celsius) ro.Unit = UnitCode.Kelvin;
        }
    }

    public static string Ascii(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }

    /// <summary>Like C's strtod: parses the longest numeric prefix and returns its length (0 = none).</summary>
    public static double ParseNumber(string text, out int length)
    {
        var i = 0;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        var start = i;
        if (i < text.Length && text[i] is '+' or '-') i++;
        var digits = 0;
        while (i < text.Length && char.IsAsciiDigit(text[i])) { i++; digits++; }
        if (i < text.Length && text[i] == '.')
        {
            i++;
            while (i < text.Length && char.IsAsciiDigit(text[i])) { i++; digits++; }
        }
        if (digits == 0)
        {
            length = 0;
            return 0;
        }
        if (i < text.Length && text[i] is 'e' or 'E')
        {
            var j = i + 1;
            if (j < text.Length && text[j] is '+' or '-') j++;
            if (j < text.Length && char.IsAsciiDigit(text[j]))
            {
                i = j;
                while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
            }
        }
        length = i;
        return double.Parse(text[start..i], NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>Unsigned decimal prefix; <paramref name="end"/> is the first byte that is not a digit.</summary>
    public static long ParseDigits(byte[] bytes, int start, out int end)
    {
        long value = 0;
        end = start;
        while (end < bytes.Length && bytes[end] is >= (byte)'0' and <= (byte)'9')
            value = value * 10 + (bytes[end++] - '0');
        return value;
    }
}
