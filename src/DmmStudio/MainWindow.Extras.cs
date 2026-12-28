using System.Globalization;
using System.IO;
using Avalonia.Data;
using Avalonia.Media.Imaging;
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
            var copy = new TextBlock { FontSize = 72, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom, Margin = new Thickness(6, 0, 6, 0) };
            copy.Bind(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = source });
            copy.Bind(TextBlock.FontFamilyProperty, new Binding(nameof(TextBlock.FontFamily)) { Source = source });
            copy.Bind(TextBlock.ForegroundProperty, new Binding(nameof(TextBlock.Foreground)) { Source = source });
            return copy;
        }
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal };
        row.Children.Add(Mirror(Big));
        row.Children.Add(Mirror(BigUnit));
        _mini = new Window
        {
            Title = "DMM",
            Width = 320,
            Height = 140,
            Topmost = true,
            [!BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("SolidBackgroundFillColorBaseBrush"),
            Content = new Viewbox { Child = row, Margin = new Thickness(8) },
        };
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

    private void OnBeepChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.BeepOhms = (int)OhmsSlider.Value;
        _settings.BeepHz = (int)HzSlider.Value;
        _settings.BeepVolume = (int)VolumeSlider.Value;
        _settings.Save();
        LabelBeep();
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

    private async void OnSaveGraph(object sender, RoutedEventArgs e)
    {
        var (unit, points) = Graph.Snapshot();
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save graph",
            SuggestedFileName = "graph.csv",
            FileTypeChoices =
            [
                new FilePickerFileType("CSV data") { Patterns = ["*.csv"] },
                new FilePickerFileType("PNG picture") { Patterns = ["*.png"] },
            ],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        try
        {
            if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase)) SavePicture(path);
            else if (points.Count > 0)
            {
                var start = points[0].Time;
                var lines = new List<string> { start.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture), "Time\tval0", "s\t" + unit };
                lines.AddRange(points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{(p.Time - start).TotalSeconds:0.###}\t{p.Value:G10}")));
                File.WriteAllLines(path, lines);
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Status.Text = $"Could not save: {x.Message}"; }
    }

    private void SavePicture(string path)
    {
        var size = new PixelSize(Math.Max(1, (int)Graph.Bounds.Width * 2), Math.Max(1, (int)Graph.Bounds.Height * 2));
        using var bitmap = new RenderTargetBitmap(size, new Vector(192, 192));
        // The graph itself is transparent; give the picture the window colour, as the WPF version did.
        Graph.Backdrop = ThemeBrush("SolidBackgroundFillColorBaseBrush") ?? Brushes.White;
        try { bitmap.Render(Graph); }
        finally { Graph.Backdrop = null; }
        using var file = File.Create(path);
        bitmap.Save(file, PngBitmapEncoderOptions.Default);
    }

    private async void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (_session != null) { Status.Text = "Disconnect before opening a log."; return; }
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open meter log",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Logs") { Patterns = ["*.csv", "*.txt", "*.tsv"] }],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
        try
        {
            var log = LogReader.Read(File.ReadLines(path));
            if (log.Points.Count == 0) { Status.Text = "No readings found in that file."; return; }
            ResetGraph();
            Graph.Numbers = Numbers;
            Graph.Load(log);
            foreach (var p in log.Points) _stats.Add(p.Value);
            StatsText.Text = $"Min {Graph.Short(_stats.Min, log.Unit)}   Max {Graph.Short(_stats.Max, log.Unit)}   Average {Graph.Short(_stats.Average, log.Unit)}";
            Status.Text = $"Showing {Path.GetFileName(path)}.";
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Status.Text = $"Could not open: {x.Message}"; }
    }
}
