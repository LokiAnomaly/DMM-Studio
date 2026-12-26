using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Dmm.Core;

namespace DmmStudio;

public partial class MainWindow
{
    private readonly StableDetector _stable = new();
    private readonly List<(DateTime Time, double Value, string Unit, string Result)> _captures = [];

    private void Sort(Readout ro)
    {
        var result = "";
        if (double.IsFinite(ro.Value) && Tolerance.Parse(NominalBox.Text) is > 0 and var nominal
            && Tolerance.Parse(PercentBox.Text) is { } percent)
        {
            var off = Tolerance.Deviation(ro.Value, nominal);
            var pass = Math.Abs(off) <= percent;
            result = $"{(pass ? "PASS" : "FAIL")}  {off.ToString("+0.##;-0.##;0", Numbers)} %";
            Verdict.SetResourceReference(TextBlock.ForegroundProperty, pass ? "SystemFillColorSuccessBrush" : "SystemFillColorCriticalBrush");
        }
        Verdict.Text = result;
        Verdict.Visibility = result.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (CaptureBox.IsChecked != true) return;
        // Under 50 counts is taken as probes in the air.
        var open = !int.TryParse(new string(ro.Digits.Where(char.IsAsciiDigit).ToArray()), out var counts) || counts < 50;
        if (!_stable.Add(ro.Value, open)) return;
        _captures.Add((DateTime.Now, ro.Value, ro.BaseUnit, result));
        CaptureList.Items.Add($"{_captures.Count}.  {OnScreen(ro.Digits)} {ro.DisplayUnit}   {result}");
        CaptureList.ScrollIntoView(CaptureList.Items[^1]);
        System.Media.SystemSounds.Asterisk.Play();
    }

    private void OnClearCaptures(object sender, RoutedEventArgs e)
    {
        _captures.Clear();
        CaptureList.Items.Clear();
        _stable.Reset();
    }

    private void OnExportCaptures(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV data|*.csv", FileName = "captures" };
        if (dialog.ShowDialog(this) != true) return;
        var culture = _settings.LogDecimalPoint ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;
        var lines = _captures.Select(c => string.Join('\t', c.Time.ToString("s"), c.Value.ToString("G10", culture), c.Unit, c.Result)).Prepend("Time\tValue\tUnit\tResult");
        try { File.WriteAllLines(dialog.FileName, lines, System.Text.Encoding.UTF8); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Status.Text = $"Could not save: {x.Message}"; }
    }

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu!.PlacementTarget = button;
        button.ContextMenu.IsOpen = true;
    }

    // ---- global hotkey: Ctrl+Alt+M ----

    private const int HotkeyId = 1;
    private bool _hooked;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, KeyInput[] inputs, int size);

    [StructLayout(LayoutKind.Explicit, Size = 40)] // INPUT with a keyboard event, x64
    private struct KeyInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
    }

    private void ApplyHotkey()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == 0) return;
        if (!_hooked)
        {
            HwndSource.FromHwnd(handle).AddHook(OnWindowMessage);
            _hooked = true;
        }
        UnregisterHotKey(handle, HotkeyId);
        // Ctrl | Alt | no auto-repeat
        if (_settings.Hotkey && !RegisterHotKey(handle, HotkeyId, 0x2 | 0x1 | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(Key.M)))
            Status.Text = "Ctrl+Alt+M is already used by another program.";
    }

    private nint OnWindowMessage(nint window, int message, nint w, nint l, ref bool handled)
    {
        if (message == 0x312 && w == HotkeyId) { handled = true; SendReading(); }
        return 0;
    }

    /// <summary>Copies the number in the base unit, or types it followed by Enter.</summary>
    private async void SendReading()
    {
        if (_latest is not { Readouts.Count: > 0 } frame || !double.IsFinite(frame.Readouts[0].Value)) return;
        var text = frame.Readouts[0].Value.ToString("G10", CultureInfo.CurrentCulture);
        if (!_settings.HotkeyTypes)
        {
            try { Clipboard.SetText(text); }
            catch (COMException) { Status.Text = "Clipboard is busy. Try again."; }
            return;
        }
        // Held Ctrl or Alt would turn the typed text into shortcuts.
        while (GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0) await Task.Delay(30);
        var keys = new List<KeyInput>();
        foreach (var c in text)
        {
            keys.Add(new KeyInput { Type = 1, Scan = c, Flags = 4 });     // Unicode down
            keys.Add(new KeyInput { Type = 1, Scan = c, Flags = 4 | 2 }); // up
        }
        keys.Add(new KeyInput { Type = 1, Key = 0x0D });
        keys.Add(new KeyInput { Type = 1, Key = 0x0D, Flags = 2 });
        SendInput((uint)keys.Count, keys.ToArray(), Marshal.SizeOf<KeyInput>());
    }
}
