using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Dmm.Core;
using DmmStudio.Io;
using Frame = Dmm.Core.Frame;

namespace DmmStudio;

public enum Severity { Success, Caution, Critical }

public partial class MainWindow : Window
{
    private static readonly PortChoice NoPort = new("none", "no interface needed");

    private readonly Settings _settings = Settings.Load();
    private readonly FontFamily _segments = new("avares://DMM-Studio/Fonts/dmm-segments.ttf#DMM Segments");
    private static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");
    private Session? _session;
    private DdeServer? _dde;
    private CsvLog? _log;
    private Frame? _latest;
    private string _topic = "";
    private bool _loading = true;
    private readonly Stats _stats = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };
    private long _lastFrame, _staleAfter;
    private string _unit = "";
    private bool _alarm;

    public MainWindow()
    {
        InitializeComponent();
        Closing += OnClosing;
        Activated += (_, _) => Classes.Set("inactive", false);
        Deactivated += (_, _) => Classes.Set("inactive", true);
        SizeChanged += (_, _) => FitNavigation();
        Scroller.SizeChanged += (_, _) => FitMeterPage();
        MeterPage.SizeChanged += (_, _) => FitMeterPage();
        Width = _settings.Width;
        Height = _settings.Height;
        SevenSegmentBox.IsChecked = _settings.SevenSegment;
        DdeBox.IsChecked = _settings.Dde;
        ReconnectBox.IsChecked = _settings.AutoReconnect;
        BeepBox.IsChecked = _settings.ContinuityBeep;
        OhmsSlider.Value = _settings.BeepOhms;
        HzSlider.Value = _settings.BeepHz;
        VolumeSlider.Value = _settings.BeepVolume;
        LabelBeep();
        HotkeyBox.IsChecked = _settings.Hotkey;
        TypeBox.IsChecked = _settings.HotkeyTypes;
        Opened += (_, _) => ApplyHotkey();
        FullRangeBox.IsChecked = Graph.FullRange = _settings.FullRange;
        HeaderBox.IsChecked = _settings.LogHeader;
        TimeBox.IsChecked = _settings.LogTime;
        PointBox.IsChecked = _settings.LogDecimalPoint;

        VersionText.Text = $"Version {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        MeterList.ItemsSource = Meters.All;
        _loading = false;
        WindowList.ItemsSource = new[] { "1 min", "10 min", "1 hour", "All" };
        WindowList.SelectedIndex = 3;
        _watch.Tick += (_, _) => CheckStale();
        _watch.Start();
        ApplyArguments();
        Nav.SelectedIndex = 0;
        ApplyDde();
        Update();
        LogStatus.Text = "Not logging.";
        // As before: start reading at once when meter and interface are known.
        Opened += (_, _) => { if (ConnectButton.IsEnabled) Connect(); };
    }

    /// <summary>Command line: meter@port, meter or @port, as in the original.</summary>
    private void ApplyArguments()
    {
        var argument = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault() ?? "";
        var at = argument.IndexOf('@');
        var meter = at < 0 ? argument : argument[..at];
        var port = at < 0 ? "" : argument[(at + 1)..];
        MeterList.SelectedItem = Meters.Find(meter.Length > 0 ? meter : _settings.Meter);
        RefreshPorts(port.Length > 0 ? port : _settings.Port);
    }

    private void RefreshPorts(string? preferred)
    {
        IReadOnlyList<PortChoice> ports;
        try { ports = Ports.All(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            ports = [];
        }
        var demo = MeterList.SelectedItem is Meter { Maker: "Demo" };
        PortList.ItemsSource = demo ? [NoPort] : ports;
        PortList.SelectedItem = demo ? NoPort
            : ports.FirstOrDefault(p => p.Name.Equals(preferred, StringComparison.OrdinalIgnoreCase))
              ?? (ports.Count == 1 ? ports[0] : null); // only choose when there is no doubt
        Status.Text = !demo && ports.Count == 0 ? "No USB cable or COM port found." : "Choose your multimeter and interface.";
        Update();
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => RefreshPorts((PortList.SelectedItem as PortChoice)?.Name);

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (sender == MeterList)
        {
            var port = (PortList.SelectedItem as PortChoice)?.Name;
            RefreshPorts(port == NoPort.Name ? _settings.Port : port);
        }
        Update();
    }

    private void Update()
    {
        var connected = _session != null;
        ConnectText.Text = connected ? "Dis_connect" : "_Connect";
        ConnectButton.IsEnabled = connected || MeterList.SelectedItem != null && PortList.SelectedItem != null;
        MeterList.IsEnabled = PortList.IsEnabled = RefreshButton.IsEnabled = !connected;
        LogButtonText.Text = _log == null ? "Start _logging…" : "Stop _logging";
        Recording.IsVisible = _log != null;
        if (_log == null) Recording.Text = "";
        else if (_log.Rows == 0) Recording.Text = "● REC  waiting for data";
    }

    // ---- layout ----

    /// <summary>A narrow window shows icons only, which leaves more room for the page.</summary>
    private void FitNavigation()
    {
        var narrow = Bounds.Width < 760;
        LayoutRoot.ColumnDefinitions[0].Width = new GridLength(narrow ? 60 : 160);
        foreach (var item in Nav.Items.OfType<ListBoxItem>())
        {
            if (item.Content is not StackPanel { Children.Count: > 1 } stack || stack.Children[1] is not TextBlock label)
                continue;
            label.IsVisible = !narrow;
            ToolTip.SetTip(item, narrow ? label.Text : null);
        }
    }

    /// <summary>The digits grow with the window and the graph takes the height that is left.</summary>
    private void FitMeterPage()
    {
        if (!MeterPage.IsVisible || Scroller.Bounds.Height <= 0) return;
        ReadingBox.Height = Math.Clamp(Scroller.Bounds.Height * 0.22, 100, 280);
        var height = Math.Max(160, Graph.Height + Scroller.Bounds.Height - MeterPage.DesiredSize.Height);
        if (Math.Abs(height - Graph.Height) > 1) Graph.Height = height;
    }

    // ---- reading ----

    private void OnConnect(object sender, RoutedEventArgs e)
    {
        InfoBar.IsVisible = false;
        if (_session == null) Connect();
        else Disconnect();
    }

    private void Connect()
    {
        if (MeterList.SelectedItem is not Meter meter || PortList.SelectedItem is not PortChoice port) return;
        var demo = port == NoPort;
        _topic = demo ? meter.Model : $"{meter.Model}@{port.Name}";
        _settings.Meter = meter.Model;
        if (!demo) _settings.Port = port.Name;
        _settings.Save();
        Title = $"{_topic} — DMM Studio";
        ClearReading();
        _dde?.SetTopic(_topic);

        // Twice the driver's own timeout, so meters that are polled don't flicker.
        _staleAfter = Math.Max(2 * meter.Create().ReadTimeoutMs, 5000);
        var session = new Session(meter, demo ? null : port.Name);
        // Late events from a session that was closed are ignored.
        session.FrameReceived += frame => Dispatcher.UIThread.Post(() => { if (_session == session) Show(frame); });
        session.StatusChanged += text => Dispatcher.UIThread.Post(() => { if (_session == session) Status.Text = text; });
        session.BytesReceived += bytes => Dispatcher.UIThread.Post(() => { if (_session == session) ShowBytes(bytes); });
        session.Reconnect = _settings.AutoReconnect;
        session.Lost += text => Dispatcher.UIThread.Post(() => { if (_session == session) { Disconnect(); Status.Text = text; } });
        _session = session;
        Update();
        session.Start();
    }

    private void Disconnect()
    {
        _session?.Dispose();
        _session = null;
        _dde?.SetTopic(_topic); // forget the last value
        ClearReading(); // never leave an old reading looking live
        Title = "DMM Studio";
        Status.Text = "Not connected.";
        Update();
    }

    private void ClearReading()
    {
        _latest = null;
        ClearRelative();
        _stable.Reset();
        Verdict.IsVisible = false;
        Beep(false);
        Big.Text = "—";
        Big.FontFamily = DisplayFont;
        BigUnit.Text = "";
        Symbols.Children.Clear();
        Extra.Children.Clear();
        ResetGraph();
        _alarm = false;
        Big.ClearValue(TextBlock.ForegroundProperty);
        _unit = LimitUnit.Text = "";
        Raw.Text = "";
    }

    private void ResetGraph()
    {
        Graph.Clear();
        _stats.Clear();
        StatsText.Text = "";
        PauseButton.IsChecked = false;
    }

    /// <summary>An old value must not look live.</summary>
    private void CheckStale()
    {
        if (_session == null || _latest == null || Environment.TickCount64 - _lastFrame < _staleAfter) return;
        _latest = null;
        _stable.Reset();
        Verdict.IsVisible = false;
        Beep(false);
        _alarm = false;
        Big.ClearValue(TextBlock.ForegroundProperty);
        Big.FontFamily = DisplayFont;
        Big.Text = "—";
        BigUnit.Text = "";
        Symbols.Children.Clear();
        Extra.Children.Clear();
        _dde?.SetTopic(_topic);
        Status.Text = "No current reading. Check the meter and cable.";
    }

    // The segment font shows a point, so everything on screen follows it in that mode.
    private NumberFormatInfo Numbers => _settings.SevenSegment
        ? NumberFormatInfo.InvariantInfo : CultureInfo.CurrentCulture.NumberFormat;

    private string OnScreen(string digits) => digits.Replace(".", Numbers.NumberDecimalSeparator);

    private static double? Limit(TextBox box) =>
        double.TryParse((box.Text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private void Track(Readout ro)
    {
        if (ro.BaseUnit != _unit)
        {
            // Limits and statistics of one quantity mean nothing for another.
            if (_unit.Length > 0) { LowBox.Text = ""; HighBox.Text = ""; }
            _stats.Clear();
            ClearRelative();
            _unit = LimitUnit.Text = ro.BaseUnit;
        }
        if (!Graph.Paused) _stats.Add(ro.Value);
        string F(double v) => v.ToString("G5", Numbers);
        StatsText.Text = _stats.Count == 0 ? "" :
            $"Min {F(_stats.Min)}   Max {F(_stats.Max)}   Average {F(_stats.Average)}   ({_unit})";

        var alarm = Alarm.IsTriggered(ro.Value, ro.BaseUnit, Limit(LowBox), Limit(HighBox), PolarityBox.IsChecked == true);
        if (alarm && !_alarm) System.Media.SystemSounds.Exclamation.Play();
        _alarm = alarm;
        if (alarm) Big.Foreground = ThemeBrush("CriticalFill");
        else Big.ClearValue(TextBlock.ForegroundProperty);
    }

    private void OnPause(object sender, RoutedEventArgs e) => Graph.Paused = PauseButton.IsChecked == true;

    private void OnWindowChanged(object sender, SelectionChangedEventArgs e)
    {
        Graph.Window = WindowList.SelectedIndex switch { 0 => 60_000, 1 => 600_000, 2 => 3_600_000, _ => 0 };
        Graph.InvalidateVisual();
    }

    private static string Localized(string digits) =>
        digits.Replace(".", CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator);

    private void Show(Frame frame)
    {
        _latest = frame;
        _lastFrame = Environment.TickCount64;
        Status.Text = "Receiving.";

        var first = frame.Readouts.Count > 0 ? frame.Readouts[0] : null;
        if (first != null)
        {
            // The segment font only knows digits and the letter L (stored at '@'); other text stays readable.
            var segments = _settings.SevenSegment && first.Digits.All(c => " .-0123456789L".Contains(c));
            Big.FontFamily = segments ? _segments : DisplayFont;
            Big.FontWeight = segments ? FontWeight.Normal : FontWeight.SemiBold;
            Big.Text = segments ? first.Digits.Replace('L', '@') : OnScreen(first.Digits);
            BigUnit.Text = first.DisplayUnit;
        }

        ShowSymbols(frame.Features);

        while (Extra.Children.Count > Math.Max(frame.Readouts.Count - 1, 0)) Extra.Children.RemoveAt(Extra.Children.Count - 1);
        for (var i = 1; i < frame.Readouts.Count; i++)
        {
            if (Extra.Children.Count < i)
                Extra.Children.Add(new TextBlock { FontSize = 24, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center });
            var ro = frame.Readouts[i];
            var description = ro.Description.Length > 0 ? ro.Description + "  " : "";
            ((TextBlock)Extra.Children[i - 1]).Text = $"{description}{OnScreen(ro.Digits)} {ro.DisplayUnit}".Trim();
        }

        Graph.Numbers = Numbers;
        if (first != null) { Track(first); Sort(first); ShowRelative(first); }
        // Below the chosen resistance, in the continuity mode.
        Beep(_settings.ContinuityBeep && (frame.Features & Features.Beep) != 0 && first != null && Math.Abs(first.Value) < _settings.BeepOhms);
        Graph.Add(frame);
        _dde?.Publish(frame);
        WriteLog(frame);
        // A minimized window shows the reading in the taskbar.
        Title = WindowState == WindowState.Minimized && first != null
            ? $"{Localized(first.Digits)} {first.DisplayUnit}" : $"{_topic} — DMM Studio";
    }

    private static readonly (Features Flag, string Text)[] SymbolNames =
    [
        (Features.Auto, "AUTO"), (Features.Hold, "HOLD"), (Features.Ac, "AC"), (Features.Dc, "DC"),
        (Features.Delta, "REL Δ"), (Features.Min, "MIN"), (Features.Max, "MAX"), (Features.Man, "MAN"),
        (Features.Diode, "Diode"), (Features.Beep, "Continuity"), (Features.LowBat, "Low battery"),
        (Features.Sigma, "Σ"), (Features.Beta, "β"), (Features.Hfe, "hFE"), (Features.Ef, "EF"),
        (Features.Phase1, "Ø1"), (Features.Phase2, "Ø2"), (Features.Phase3, "Ø3"),
        (Features.LeftRotation, "TSR"), (Features.RightRotation, "RST"), (Features.CosPhi, "cos φ"), (Features.Phi, "φ"),
    ];

    private Features _shown = (Features)uint.MaxValue;

    private void ShowSymbols(Features features)
    {
        if (features == _shown && Symbols.Children.Count > 0) return;
        _shown = features;
        Symbols.Children.Clear();
        foreach (var (flag, text) in SymbolNames)
        {
            if ((features & flag) == 0) continue;
            var border = new Border
            {
                Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(8, 2, 8, 2),
                CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold },
            };
            border.BorderBrush = ThemeBrush("CardStroke");
            border.Background = ThemeBrush("SubtleFill");
            Symbols.Children.Add(border);
        }
    }

    private void ShowBytes(byte[] bytes)
    {
        if (!Details.IsExpanded) return;
        var text = Raw.Text ?? "";
        if (text.Length > 8000) text = text[^4000..];
        Raw.Text = text + BitConverter.ToString(bytes).Replace('-', ' ') + Environment.NewLine;
        Raw.CaretIndex = Raw.Text.Length;
    }

    private void OnClearGraph(object sender, RoutedEventArgs e) => ResetGraph();

    private async void OnCopy(object sender, RoutedEventArgs e) => await CopyReading();

    private async Task CopyReading()
    {
        if (_latest is not { Readouts.Count: > 0 } frame) return;
        var ro = frame.Readouts[0];
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) { ShowInfo(Severity.Caution, "Clipboard unavailable", "Try again."); return; }
        try { await clipboard.SetTextAsync($"{Localized(ro.Digits)} {ro.DisplayUnit}".Trim()); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            ShowInfo(Severity.Caution, "Clipboard is busy", "Try again.");
        }
    }

    // ---- logging ----

    private async void OnToggleLog(object sender, RoutedEventArgs e)
    {
        if (_log != null) { StopLog("Not logging."); return; }

        DateTimeOffset? start = null;
        double? interval = null;
        var storedStart = StoredStart.Text ?? "";
        if (storedStart.Trim().Length > 0)
        {
            if (!DateTimeOffset.TryParse(storedStart, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out var s))
            {
                ShowInfo(Severity.Caution, "Start time not understood", "Use a form like 2026-12-25 14:30.");
                return;
            }
            start = s;
        }
        var storedInterval = StoredInterval.Text ?? "";
        if (storedInterval.Trim().Length > 0)
        {
            if (!double.TryParse(storedInterval.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var i) || !(i > 0))
            {
                ShowInfo(Severity.Caution, "Interval not understood", "Enter seconds, greater than zero.");
                return;
            }
            interval = i;
        }
        if (start != null && interval == null)
        {
            ShowInfo(Severity.Caution, "Interval missing", "With a start time the interval must be given.");
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Log meter readings",
            SuggestedFileName = $"dmm-{DateTime.Now:yyyy-MM-dd-HHmm}.csv",
            FileTypeChoices = [new FilePickerFileType("Log files") { Patterns = ["*.log", "*.tsv", "*.csv"] }],
        });
        if (file?.TryGetLocalPath() is not { } filePath) return;
        try
        {
            var csv = Path.GetExtension(filePath).Equals(".csv", StringComparison.OrdinalIgnoreCase);
            var appending = File.Exists(filePath) && new FileInfo(filePath).Length > 0;
            var writer = new StreamWriter(filePath, append: true, new UTF8Encoding(!appending));
            var separator = csv ? CultureInfo.CurrentCulture.TextInfo.ListSeparator : "\t";
            var options = new LogOptions
            {
                Header = _settings.LogHeader,
                TimeColumn = _settings.LogTime,
                DecimalPoint = _settings.LogDecimalPoint,
                Separator = separator,
                StoredStart = start,
                StoredInterval = interval,
            };
            _log = new CsvLog(writer, options, appending: appending);
            LogStatus.Text = $"Logging to {filePath}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowInfo(Severity.Critical, "Could not open the file", ex.Message);
        }
        Update();
    }

    private void WriteLog(Frame frame)
    {
        if (_log == null) return;
        try
        {
            _log.Write(frame);
            Recording.Text = $"● REC  {_log.Rows} rows";
        }
        catch (IOException e)
        {
            StopLog("Logging stopped.");
            ShowInfo(Severity.Critical, "Could not write the log", e.Message);
        }
    }

    private void StopLog(string status)
    {
        var log = _log;
        _log = null;
        try { log?.Dispose(); }
        catch (IOException e) { ShowInfo(Severity.Critical, "Could not finish the log", e.Message); }
        LogStatus.Text = status;
        Update();
    }

    // ---- settings, navigation, window ----

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        _settings.SevenSegment = SevenSegmentBox.IsChecked == true;
        _settings.Dde = DdeBox.IsChecked == true;

        _settings.AutoReconnect = ReconnectBox.IsChecked == true;
        _settings.ContinuityBeep = BeepBox.IsChecked == true;
        _settings.Hotkey = HotkeyBox.IsChecked == true;
        _settings.HotkeyTypes = TypeBox.IsChecked == true;
        ApplyHotkey();
        if (_session != null) _session.Reconnect = _settings.AutoReconnect;
        if (!_settings.ContinuityBeep) Beep(false);
        _settings.FullRange = Graph.FullRange = FullRangeBox.IsChecked == true;
        _settings.LogHeader = HeaderBox.IsChecked == true;
        _settings.LogTime = TimeBox.IsChecked == true;
        _settings.LogDecimalPoint = PointBox.IsChecked == true;
        _settings.Save();
        ApplyDde();
        if (_dde != null) _dde.DecimalPoint = _settings.LogDecimalPoint;
        Graph.InvalidateVisual();
    }

    private void ApplyDde()
    {
        if (_settings.Dde && _dde == null)
        {
            try
            {
                _dde = new DdeServer { DecimalPoint = _settings.LogDecimalPoint };
                if (_topic.Length > 0) _dde.SetTopic(_topic);
            }
            catch (InvalidOperationException e) { ShowInfo(Severity.Caution, "DDE unavailable", e.Message); }
        }
        else if (!_settings.Dde && _dde != null)
        {
            _dde.Dispose();
            _dde = null;
        }
    }

    private void OnNewWindow(object sender, RoutedEventArgs e)
    {
        if (Environment.ProcessPath is { } path) Process.Start(path);
    }

    private void OnOpenLink(object? sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/LokiAnomaly/DMM-Studio") { UseShellExecute = true }); }
        catch (Win32Exception ex) { ShowInfo(Severity.Caution, "Could not open the browser", ex.Message); }
    }

    private void OnNavigate(object sender, SelectionChangedEventArgs e)
    {
        Control[] pages = [MeterPage, LogPage, SettingsPage, AboutPage];
        for (var i = 0; i < pages.Length; i++)
            pages[i].IsVisible = i == Nav.SelectedIndex;
        Details.IsVisible = Nav.SelectedIndex == 0;
        InfoBar.IsVisible = false;
    }

    private void ShowInfo(Severity severity, string title, string message)
    {
        var (kind, glyph) = severity switch
        {
            Severity.Success => ("Success", "\uE73E"),
            Severity.Caution => ("Caution", "\uE7BA"),
            _ => ("Critical", "\uEA39"),
        };
        InfoBar.Background = ThemeBrush(kind == "Critical" ? "CriticalFill" : kind == "Success" ? "SuccessFill" : "AccentFill");
        InfoIcon.Foreground = InfoBar.Background;
        InfoIcon.Text = glyph;
        InfoTitle.Text = title;
        InfoMessage.Text = message;
        InfoBar.IsVisible = true;
    }

    private IBrush ThemeBrush(string key) =>
        ResourceNodeExtensions.FindResource(this, key) as IBrush
        ?? throw new InvalidOperationException($"Theme resource '{key}' is not a brush.");

    private void OnDismissInfo(object sender, RoutedEventArgs e) => InfoBar.IsVisible = false;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (e.Key == Key.F5 && _session == null)
        {
            RefreshPorts((PortList.SelectedItem as PortChoice)?.Name);
            e.Handled = true;
        }
        else if (e.Key == Key.F7)
        {
            Nav.SelectedIndex = 1;
            OnToggleLog(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (control && e.Key is Key.C or Key.Insert && e.Source is not TextBox)
        {
            _ = CopyReading();
            e.Handled = true;
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        _watch.Stop();
        _session?.Dispose();
        _session = null;
        StopLog("Not logging.");
        _dde?.Dispose();
        if (WindowState == WindowState.Normal) (_settings.Width, _settings.Height) = (Width, Height);
        _settings.Save();
    }
}
