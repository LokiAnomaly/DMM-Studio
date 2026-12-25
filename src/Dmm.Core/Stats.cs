namespace Dmm.Core;

/// <summary>Running minimum, maximum and average. Overload and empty readings are left out.</summary>
public sealed class Stats
{
    private double _sum;
    public long Count { get; private set; }
    public double Min { get; private set; }
    public double Max { get; private set; }
    public double Average => Count == 0 ? double.NaN : _sum / Count;

    public void Add(double value)
    {
        if (!double.IsFinite(value)) return;
        Min = Count == 0 ? value : Math.Min(Min, value);
        Max = Count == 0 ? value : Math.Max(Max, value);
        _sum += value;
        Count++;
    }

    public void Clear() => (_sum, Count, Min, Max) = (0, 0, 0, 0);
}

public static class Alarm
{
    /// <summary>
    /// True when a reading is at or beyond a limit. With <paramref name="eitherPolarity"/>, volts and amps are
    /// compared without their sign, so swapped probes still raise the alarm.
    /// </summary>
    public static bool IsTriggered(double value, string unit, double? low, double? high, bool eitherPolarity)
    {
        if (!double.IsFinite(value)) return false;
        if (eitherPolarity && unit is "V" or "A")
        {
            value = Math.Abs(value);
            if (low is { } l) low = Math.Abs(l);
            if (high is { } h) high = Math.Abs(h);
        }
        return value <= low || value >= high;
    }
}
