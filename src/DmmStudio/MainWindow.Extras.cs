using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dmm.Core;

namespace DmmStudio;

public partial class MainWindow
{
    private Window? _mini;
    private double? _zero;
    private System.Media.SoundPlayer? _tone;
    private bool _beeping;

    private void OnMini(object sender, RoutedEventArgs e)
    {
        if (_mini != null) { _mini.Activate(); return; }
        TextBlock Mirror(TextBlock source)
        {
            var copy = new TextBlock { FontSize = 72, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 6, 0) };
            foreach (var property in new[] { TextBlock.TextProperty, TextBlock.FontFamilyProperty, TextBlock.ForegroundProperty })
                copy.SetBinding(property, new Binding(property.Name) { Source = source });
            return copy;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(Mirror(Big));
        row.Children.Add(Mirror(BigUnit));
        _mini = new Window
        {
            Title = "DMM", Width = 320, Height = 140, Topmost = true,
            Content = new Viewbox { Child = row, Margin = new Thickness(8) },
        };
        _mini.SetResourceReference(BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
        _mini.Closed += (_, _) => _mini = null;
        Closed += (_, _) => _mini?.Close();
        _mini.Show();
    }

    private void OnRelative(object sender, RoutedEventArgs e)
    {
        _zero = RelButton.IsChecked == true && _latest is { Readouts.Count: > 0 } f && double.IsFinite(f.Readouts[0].Value)
            ? f.Readouts[0].Value : null;
        RelButton.IsChecked = _zero != null;
        if (_latest != null && _zero != null) ShowRelative(_latest.Readouts[0]);
    }

    /// <summary>Only the large reading is relative; graph, log and DDE keep the measured values.</summary>
    private void ShowRelative(Readout ro)
    {
        if (_zero is not { } zero || !double.IsFinite(ro.Value)) return;
        var parts = Graph.Short(ro.Value - zero, ro.BaseUnit).Split(' ', 2);
        Big.Text = parts[0];
        BigUnit.Text = (parts.Length > 1 ? parts[1] : "") + " Δ";
    }

    private void ClearRelative()
    {
        _zero = null;
        RelButton.IsChecked = false;
    }

    private void LabelBeep()
    {
        OhmsText.Text = $"Below {_settings.BeepOhms} Ω";
        HzText.Text = $"Pitch {_settings.BeepHz} Hz";
        VolumeText.Text = $"Volume {_settings.BeepVolume} %";
    }

    private void OnBeepChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        _settings.BeepOhms = (int)OhmsSlider.Value;
        _settings.BeepHz = (int)HzSlider.Value;
        _settings.BeepVolume = (int)VolumeSlider.Value;
        _settings.Save();
        LabelBeep();
        // The next beep is made with the new sound.
        Beep(false);
        _tone?.Dispose();
        _tone = null;
    }

    private void OnTestBeep(object sender, RoutedEventArgs e)
    {
        Beep(false);
        (_tone ??= MakeTone()).Play();
    }

    private void Beep(bool on)
    {
        if (on == _beeping) return;
        _beeping = on;
        if (!on) { _tone?.Stop(); return; }
        (_tone ??= MakeTone()).PlayLooping();
    }

    /// <summary>One second of a sine wave; whole cycles, so it loops without a click.</summary>
    private System.Media.SoundPlayer MakeTone()
    {
        const int rate = 22050;
        var hz = Math.Clamp(_settings.BeepHz, 300, 4000);
        var level = 320 * Math.Clamp(_settings.BeepVolume, 5, 100);
        var wav = new MemoryStream();
        var w = new BinaryWriter(wav);
        w.Write("RIFF"u8); w.Write(36 + rate * 2); w.Write("WAVEfmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
        w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(rate * 2);
        for (var i = 0; i < rate; i++) w.Write((short)(level * Math.Sin(2 * Math.PI * hz * i / rate)));
        wav.Position = 0;
        return new System.Media.SoundPlayer(wav);
    }

    private void OnSaveGraph(object sender, RoutedEventArgs e)
    {
        var (unit, points) = Graph.Snapshot();
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV data|*.csv|PNG picture|*.png", FileName = "graph" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (dialog.FilterIndex == 2) SavePicture(dialog.FileName);
            else if (points.Count > 0)
            {
                var start = points[0].Time;
                var lines = new List<string> { start.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture), "Time\tval0", "s\t" + unit };
                lines.AddRange(points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{(p.Time - start).TotalSeconds:0.###}\t{p.Value:G10}")));
                File.WriteAllLines(dialog.FileName, lines);
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Status.Text = $"Could not save: {x.Message}"; }
    }

    private void SavePicture(string path)
    {
        var size = Graph.RenderSize;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush?)TryFindResource("SolidBackgroundFillColorBaseBrush") ?? Brushes.White, null, new Rect(size));
            dc.DrawRectangle(new VisualBrush(Graph), null, new Rect(size));
        }
        var bitmap = new RenderTargetBitmap((int)size.Width * 2, (int)size.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
    }

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (_session != null) { Status.Text = "Disconnect before opening a log."; return; }
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Logs|*.csv;*.txt;*.tsv|All files|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var log = LogReader.Read(File.ReadLines(dialog.FileName));
            if (log.Points.Count == 0) { Status.Text = "No readings found in that file."; return; }
            ResetGraph();
            Graph.Numbers = Numbers;
            Graph.Load(log);
            foreach (var p in log.Points) _stats.Add(p.Value);
            StatsText.Text = string.Create(CultureInfo.CurrentCulture, $"Min {_stats.Min:G5}   Max {_stats.Max:G5}   Average {_stats.Average:G5}   ({log.Unit})");
            Status.Text = $"Showing {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Status.Text = $"Could not open: {x.Message}"; }
    }
}
