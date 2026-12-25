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
