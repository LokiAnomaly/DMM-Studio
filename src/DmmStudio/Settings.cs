using System.IO;
using System.Text.Json;

namespace DmmStudio;

public sealed record Settings
{
    public string Meter { get; set; } = "";
    public string Port { get; set; } = "";
    public bool SevenSegment { get; set; }
    public bool Dde { get; set; } = true;
    public bool FullRange { get; set; }
    public bool AutoReconnect { get; set; }
    public bool ContinuityBeep { get; set; }
    public bool Hotkey { get; set; }
    public bool HotkeyTypes { get; set; }
    public int BeepOhms { get; set; } = 30;
    public int BeepHz { get; set; } = 2000;
    public int BeepVolume { get; set; } = 25;
    public bool LogHeader { get; set; } = true;
    public bool LogTime { get; set; } = true;
    /// <summary>Log and DDE numbers with a point instead of the Windows decimal sign (off, as before).</summary>
    public bool LogDecimalPoint { get; set; }
    public double Width { get; set; } = 960;
    public double Height { get; set; } = 720;

    private static readonly string File_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DmmStudio", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(File_)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File_)!);
            File.WriteAllText(File_, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
