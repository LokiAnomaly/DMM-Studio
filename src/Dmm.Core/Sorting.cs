using System.Globalization;

namespace Dmm.Core;

/// <summary>Reports a value once when it has settled, and again only after it was left.</summary>
public sealed class StableDetector
{
    private const int Needed = 4;
    private double _first, _captured = double.NaN;
    private int _count;

    public void Reset() => (_count, _captured) = (0, double.NaN);

    /// <param name="open">Probes not on a part: overload, or next to nothing.</param>
    public bool Add(double value, bool open)
    {
        if (open || !double.IsFinite(value)) { Reset(); return false; }
        if (_count == 0 || Math.Abs(value - _first) > Math.Abs(_first) * 0.002) (_first, _count) = (value, 1);
        else _count++;
        if (_count < Needed || Math.Abs(value - _captured) <= Math.Abs(_captured) * 0.02) return false;
        _captured = value;
        return true;
    }
}

public static class Tolerance
{
    /// <summary>Reads "10k", "4,7 µF" or "100n". m is milli, M is mega.</summary>
    public static double? Parse(string text)
    {
        var s = text.Trim().Replace(',', '.').Replace(" ", "");
        var end = 0;
        while (end < s.Length && (char.IsAsciiDigit(s[end]) || s[end] == '.')) end++;
        if (!double.TryParse(s[..end], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return null;
        var scale = end == s.Length ? 1 : s[end] switch
        {
            'p' => 1e-12, 'n' => 1e-9, 'u' or 'µ' or 'μ' => 1e-6, 'm' => 1e-3, 'k' or 'K' => 1e3, 'M' => 1e6, 'G' => 1e9, _ => 1,
        };
        return v * scale;
    }

    /// <summary>Deviation from the nominal value in percent, ignoring the sign of the reading.</summary>
    public static double Deviation(double value, double nominal) => (Math.Abs(value) - nominal) / nominal * 100;
}
