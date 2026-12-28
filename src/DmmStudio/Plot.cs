using System.Globalization;
using Dmm.Core;

namespace DmmStudio;

/// <summary>Draws the trend of the first reading, or the trace of a scope meter.</summary>
public sealed class Plot : Control
{
    private const int Depth = 100_000;
    private const double Edge = 18; // room for the labels above and below the line
    private long? _pausedAt;
    private Point? _mouse;
    private readonly List<(long Tick, double Value)> _history = [];
    private ScopeData? _scope;
    private string _unit = "";
    private double _rangeMin, _rangeMax;
    public static readonly StyledProperty<IBrush> LineProperty = AvaloniaProperty.Register<Plot, IBrush>(nameof(Line), Brushes.SeaGreen);
    public static readonly StyledProperty<IBrush> GridLineProperty = AvaloniaProperty.Register<Plot, IBrush>(nameof(GridLine), Brushes.Gray);
    public static readonly StyledProperty<IBrush> LabelProperty = AvaloniaProperty.Register<Plot, IBrush>(nameof(Label), Brushes.Gray);

    public bool FullRange { get; set; }
    /// <summary>Painted behind the graph while it is saved as a picture.</summary>
    public IBrush? Backdrop { get; set; }
    public NumberFormatInfo Numbers { get; set; } = CultureInfo.CurrentCulture.NumberFormat;
    /// <summary>Time span shown, in milliseconds; 0 shows everything.</summary>
    public long Window { get; set; }
    private TimeSpan _shift; // moves hover times to when an opened log was recorded

    public (string Unit, List<(DateTime Time, double Value)> Points) Snapshot()
    {
        var now = DateTime.Now + _shift;
        var tick = Environment.TickCount64;
        return (_unit, _history.Select(p => (now.AddMilliseconds(p.Tick - tick), p.Value)).ToList());
    }

    public void Load(Dmm.Core.LoadedLog log)
    {
        Clear();
        var tick = Environment.TickCount64;
        var end = log.Points[^1].Seconds;
        _unit = log.Unit;
        _history.AddRange(log.Points.Select(p => (tick - (long)((end - p.Seconds) * 1000), p.Value)));
        _shift = log.Start is { } start ? start.AddSeconds(end) - DateTime.Now : TimeSpan.Zero;
        InvalidateVisual();
    }

    public bool Paused
    {
        get => _pausedAt != null;
        set { _pausedAt = value ? Environment.TickCount64 : null; InvalidateVisual(); }
    }

    public Plot()
    {
        PointerMoved += (_, e) => { _mouse = e.GetPosition(this); InvalidateVisual(); };
        PointerExited += (_, _) => { _mouse = null; InvalidateVisual(); };
    }

    public IBrush Line { get => GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public IBrush GridLine { get => GetValue(GridLineProperty); set => SetValue(GridLineProperty, value); }
    public IBrush Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LineProperty || change.Property == GridLineProperty || change.Property == LabelProperty)
            InvalidateVisual();
    }

    public void Add(Frame frame)
    {
        if (!Paused) _scope = frame.Scope;
        if (frame.Readouts.Count > 0)
        {
            var ro = frame.Readouts[0];
            if (ro.BaseUnit != _unit && Paused) return; // keep the frozen view
            if (ro.BaseUnit != _unit) _history.Clear();
            _unit = ro.BaseUnit;
            (_rangeMin, _rangeMax) = (ro.Min, ro.Max);
            if (double.IsFinite(ro.Value))
            {
                // While paused nothing is dropped, so the frozen view stays put.
                if (_history.Count >= Depth && !Paused) _history.RemoveRange(0, _history.Count - Depth + 1000);
                _history.Add((Environment.TickCount64, ro.Value));
            }
        }
        InvalidateVisual();
    }

    public void Clear()
    {
        _history.Clear();
        _shift = default;
        _scope = null;
        _pausedAt = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        var area = new Rect(Bounds.Size);
        dc.DrawRectangle(Backdrop ?? Brushes.Transparent, null, area); // lets the mouse be seen
        if (area.Width < 80 || area.Height < 40) return;
        if (_scope is { } scope) DrawScope(dc, area, scope);
        else DrawTrend(dc, area);
    }

    private void Text(DrawingContext dc, string text, Point at, bool right = false)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Label);
        dc.DrawText(formatted, right ? new Point(at.X - formatted.Width, at.Y) : at);
    }

    public string Short(double value, string unit)
    {
        string[] prefixes = ["p", "n", "µ", "m", "", "k", "M", "G"];
        var power = value == 0 || !double.IsFinite(value) ? 0 : (int)Math.Floor(Math.Log10(Math.Abs(value)) / 3);
        if (unit is "°C" or "°F" or "%" or "°" || unit.StartsWith("dB", StringComparison.Ordinal)) power = 0;
        power = Math.Clamp(power, -4, 3);
        return $"{(value / Math.Pow(1000, power)).ToString("0.###", Numbers)} {prefixes[power + 4]}{unit}";
    }

    private void DrawTrend(DrawingContext dc, Rect area)
    {
        var grid = new Pen(GridLine, 1);
        for (var i = 0; i <= 4; i++)
        {
            var y = Math.Round(Edge + (area.Height - 2 * Edge) * i / 4) + 0.5;
            dc.DrawLine(grid, new Point(0, y), new Point(area.Width, y));
        }
        var end = _pausedAt ?? (_history.Count > 0 ? _history[^1].Tick : 0);
        var shown = _history.Where(p => p.Tick <= end && (Window == 0 || p.Tick >= end - Window)).ToList();
        if (shown.Count == 0) return;

        var low = shown.Min(p => p.Value);
        var high = shown.Max(p => p.Value);
        if (FullRange && _rangeMax > _rangeMin)
        {
            low = Math.Min(low, _rangeMin);
            high = Math.Max(high, _rangeMax);
        }
        var pad = high > low ? (high - low) * 0.08 : high == 0 ? 0.001 : Math.Abs(high) * 0.01;
        low = low >= 0 && low - pad < 0 ? 0 : low - pad;
        high += pad;

        var last = shown[^1].Tick;
        var first = Math.Min(shown[0].Tick, last - 10_000); // at least ten seconds
        Point At((long Tick, double Value) p) => new(
            area.Width * (p.Tick - first) / (last - first),
            Edge + (area.Height - 2 * Edge) * (high - p.Value) / (high - low));

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            // One low and one high point per pixel column keeps long histories fast without losing spikes.
            var points = shown.Count <= 2 * area.Width ? shown : shown
                .GroupBy(p => (int)At(p).X)
                .SelectMany(c => new[] { c.MinBy(p => p.Value), c.MaxBy(p => p.Value) }.OrderBy(p => p.Tick))
                .ToList();
            g.BeginFigure(At(points[0]), false);
            foreach (var point in points.Skip(1).Select(At)) g.LineTo(point);
            g.EndFigure(false);
        }
        dc.DrawGeometry(null, new Pen(Line, 2), geometry);
        dc.DrawEllipse(Line, null, At(shown[^1]), 3, 3);
        if (_mouse is { } mouse)
        {
            var near = shown.MinBy(p => Math.Abs(At(p).X - mouse.X));
            var time = (DateTime.Now + _shift).AddMilliseconds(near.Tick - Environment.TickCount64);
            dc.DrawEllipse(Line, null, At(near), 5, 5);
            Text(dc, $"{Short(near.Value, _unit)}  at {time:HH:mm:ss}", new Point(area.Width - 4, 2), right: true);
        }

        Text(dc, Short(high, _unit), new Point(4, 2));
        Text(dc, Short(low, _unit), new Point(4, area.Height - 17));
        Text(dc, $"{(Paused ? "paused · " : "")}{(last - first) / 1000} s", new Point(area.Width - 4, area.Height - 17), right: true);
    }

    private void DrawScope(DrawingContext dc, Rect area, ScopeData scope)
    {
        var plot = new Rect(10, 4, area.Width - 14, area.Height - 26);
        var grid = new Pen(GridLine, 1);
        for (var i = 0; i <= scope.GridX; i++)
        {
            var x = plot.Left + plot.Width * i / scope.GridX;
            dc.DrawLine(grid, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        for (var i = 0; i <= scope.GridY; i++)
        {
            var y = plot.Top + plot.Height * i / scope.GridY;
            dc.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        var n = scope.Samples.Length;
        if (n < 2) return;
        Point At(int x, int y) => new(
            plot.Left + plot.Width * x / (n - 1),
            plot.Top + plot.Height / 2 - plot.Height * y / scope.FullScale);

        using (dc.PushClip(plot))
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(At(0, scope.Samples[0] + scope.Offset), false);
                foreach (var point in Enumerable.Range(1, n - 1).Select(i => At(i, scope.Samples[i] + scope.Offset)))
                    g.LineTo(point);
                g.EndFigure(false);
            }
            dc.DrawGeometry(null, new Pen(Line, 2), geometry);
            // Trigger cross
            var t = At(scope.TriggerX, scope.TriggerY);
            var mark = new Pen(Label, 1);
            dc.DrawLine(mark, new Point(t.X - 8, t.Y), new Point(t.X + 8, t.Y));
            dc.DrawLine(mark, new Point(t.X, t.Y - 8), new Point(t.X, t.Y + 8));
        }

        // Zero marker left of the grid
        var zero = At(0, scope.Offset).Y;
        dc.DrawLine(new Pen(Line, 3), new Point(1, zero), new Point(9, zero));
        Text(dc, $"{ScopeData.Step(scope.Deflection, scope.Unit)}/div{(scope.DeflectionAuto ? " (auto)" : "")}",
            new Point(plot.Left, plot.Bottom + 4));
        Text(dc, $"{ScopeData.Step(scope.Timebase, UnitCode.Second)}/div{(scope.TimebaseAuto ? " (auto)" : "")}",
            new Point(plot.Right, plot.Bottom + 4), right: true);
    }
}
