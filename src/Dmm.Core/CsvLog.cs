using System.Globalization;

namespace Dmm.Core;

public sealed record LogOptions
{
    public bool Header { get; init; } = true;
    public bool TimeColumn { get; init; } = true;
    public string Separator { get; init; } = "\t";
    public bool DecimalPoint { get; init; } = true;

    /// <summary>
    /// For data replayed from the meter's memory: when the recording started and its sample interval.
    /// With both null the log uses the PC clock.
    /// </summary>
    public DateTimeOffset? StoredStart { get; init; }
    public double? StoredInterval { get; init; }
}

/// <summary>Writes readings in the layout of the original program: three header lines, then one row per reading.</summary>
public sealed class CsvLog : IDisposable
{
    private readonly TextWriter _out;
    private readonly LogOptions _options;
    private readonly Func<DateTimeOffset> _clock;
    private readonly CultureInfo _culture;
    private string _layout = "";
    private DateTimeOffset _start;
    private long _row;
    private bool _written;

    public CsvLog(TextWriter output, LogOptions options, Func<DateTimeOffset>? clock = null, bool appending = false)
    {
        _out = output;
        _options = options;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _written = appending;
        _culture = options.DecimalPoint ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;
    }

    public long Rows { get; private set; }

    private string Number(double value) => double.IsNaN(value) ? "" : value.ToString("G10", _culture);

    public void Write(Frame frame)
    {
        if (frame.Readouts.Count == 0) return;
        var now = _clock();
        var ac = (frame.Features & Features.Ac) != 0;
        // A new block starts whenever the number of columns, a unit or AC/DC changes.
        var layout = ac + "|" + string.Join('|', frame.Readouts.Select(r => r.BaseUnit));
        if (layout != _layout)
        {
            _layout = layout;
            if (_written) _out.WriteLine();
            _start = _options.StoredStart ?? now;
            _row = 0;
            if (_options.Header) WriteHeader(frame, ac);
        }
        var cells = new List<string>();
        if (_options.TimeColumn)
            cells.Add(Number(Math.Round(_options.StoredInterval is { } step ? _row * step : (now - _start).TotalSeconds, 3)));
        cells.AddRange(frame.Readouts.Select(r => Number(r.Value)));
        _out.WriteLine(string.Join(_options.Separator, cells));
        _out.Flush();
        _written = true;
        _row++;
        Rows++;
    }

    private void WriteHeader(Frame frame, bool ac)
    {
        _out.WriteLine(_start.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture));
        var names = new List<string>();
        var units = new List<string>();
        if (_options.TimeColumn) { names.Add("Time"); units.Add("s"); }
        for (var i = 0; i < frame.Readouts.Count; i++)
        {
            names.Add($"val{(ac ? "~" : "")}{i}");
            units.Add(frame.Readouts[i].BaseUnit);
        }
        _out.WriteLine(string.Join(_options.Separator, names));
        _out.WriteLine(string.Join(_options.Separator, units));
    }

    public void Dispose() => _out.Dispose();
}
