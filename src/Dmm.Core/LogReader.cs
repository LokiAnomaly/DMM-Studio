using System.Globalization;

namespace Dmm.Core;

public sealed record LoadedLog(DateTime? Start, string Unit, List<(double Seconds, double Value)> Points);

/// <summary>Reads the first block of a log: the time column and the first value column.</summary>
public static class LogReader
{
    public static LoadedLog Read(IEnumerable<string> lines)
    {
        DateTime? start = null;
        var unit = "";
        var time = true;
        var points = new List<(double, double)>();
        foreach (var line in lines)
        {
            if (line.Length == 0) { if (points.Count > 0) break; continue; }
            if (points.Count == 0 && DateTimeOffset.TryParse(line, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && line.Contains('T'))
            { start = d.LocalDateTime; continue; }
            var cells = line.Split(line.Contains('\t') ? '\t' : line.Contains(';') ? ';' : ',');
            if (cells[0] == "Time" || cells[0].StartsWith("val")) { time = cells[0] == "Time"; continue; }
            if (cells[0] == "s" && time && cells.Length > 1) { unit = cells[1]; continue; }
            if (Number(cells[0]) is not { } first)
            {
                if (points.Count == 0 && cells[0].Length > 0) unit = cells[0]; // units line without a time column
                continue;
            }
            if (start is null && unit.Length == 0) time = cells.Length > 1;
            var value = time ? (cells.Length > 1 ? Number(cells[1]) : null) : first;
            if (value is { } v) points.Add((time ? first : points.Count, v));
        }
        return new LoadedLog(start, unit, points);
    }

    private static double? Number(string s) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;
}
