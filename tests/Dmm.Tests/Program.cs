// Plain console tests (no NuGet packages needed): dotnet run --project tests/Dmm.Tests
// golden.txt holds packets with the results the original C++ decoders produced for them.
using System.Globalization;
using System.Text;
using Dmm.Core;

if (args is ["decode", var file])
{
    foreach (var line in File.ReadLines(file))
    {
        var parts = line.Split(' ');
        Console.WriteLine(Text.Run(parts[0], Convert.FromHexString(parts[1])));
    }
    return 0;
}

var failures = 0;
var checks = 0;
void Check(bool ok, string name)
{
    checks++;
    if (ok) return;
    failures++;
    Console.WriteLine("FAIL " + name);
}

foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden.txt")))
{
    var parts = line.Split('\t');
    var input = parts[0].Split(' ');
    var actual = Text.Run(input[0], Convert.FromHexString(input[1]));
    Check(Text.Same(parts[1], actual), $"{parts[0]}: expected {parts[1]}, got {actual}");
}

// A real UT61E packet: resynchronizes after junk and copes with being split.
static byte[] Parity(string text) => Encoding.ASCII.GetBytes(text)
    .Select(b => (byte)(int.PopCount(b) % 2 == 1 ? b : b | 0x80)).ToArray();
var packet = Parity("112345;00080\r\n");
Check(packet.Length == 14, "test packet length");
var driver = Meters.Find("UT61E")!.Create();
Check(driver.Receive(new byte[] { 1, 2, 3 }.Concat(packet).ToArray()).Count == 1, "resync after junk");
Check(driver.Receive(packet.AsSpan(0, 5)).Count == 0 && driver.Receive(packet.AsSpan(5)).Count == 1, "split packet");
Check(driver.Receive(packet.Concat(packet).ToArray()).Count == 2, "two packets in one chunk");

// Every meter survives random input.
var random = new Random(1);
foreach (var meter in Meters.All)
{
    try
    {
        var d = meter.Create();
        d.Open();
        for (var i = 0; i < 3000; i++)
        {
            var junk = new byte[random.Next(1, 420)];
            random.NextBytes(junk);
            d.Receive(junk);
            if (i % 100 == 0) d.Timeout();
        }
        Check(true, meter.Model);
    }
    catch (Exception e) { Check(false, $"{meter.Model} threw {e.GetType().Name}: {e.Message}"); }
}

// Log layout
var writer = new StringWriter { NewLine = "\n" };
var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.FromHours(1));
var log = new CsvLog(writer, new LogOptions(), () => now);
var volt = new Frame(Features.Dc, [new Readout { Value = 1.5, Unit = UnitCode.Volt }]);
log.Write(volt);
now = now.AddSeconds(2);
log.Write(volt);
Check(writer.ToString() == "2026-12-25T12:00:00.000+01:00\nTime\tval0\ns\tV\n0\t1.5\n2\t1.5\n", "log layout");

Console.WriteLine($"{checks - failures} of {checks} checks passed");
return failures == 0 ? 0 : 1;

static class Text
{
    public static string Run(string model, byte[] data)
    {
        var driver = Meters.Find(model)!.Create();
        var frames = driver.Receive(data);
        if (frames.Count == 0) return "none";
        var f = frames[0];
        var s = new StringBuilder("F" + (uint)f.Features);
        string N(double v) => double.IsNaN(v) ? "nan" : v.ToString("R", CultureInfo.InvariantCulture);
        foreach (var r in f.Readouts)
            s.Append($"|{r.Digits};{N(r.Value)};{N(r.Min)};{N(r.Max)};{r.Prefix};{(int)r.Unit}");
        if (f.Scope is { } c)
        {
            long sum = 0;
            foreach (var x in c.Samples) sum = sum * 31 + x;
            s.Append($"|S{c.Timebase};{c.TriggerX};{c.TriggerY};{c.TriggerSource};{c.Deflection};{(int)c.Unit};{c.Offset};{sum}");
        }
        return s.ToString();
    }

    /// <summary>Text fields must match; numbers within rounding.</summary>
    public static bool Same(string expected, string actual)
    {
        string[] a = expected.Split(';', '|'), b = actual.Split(';', '|');
        return a.Length == b.Length && a.Zip(b).All(p =>
            p.First.Trim() == p.Second.Trim()
            || double.TryParse(p.First, CultureInfo.InvariantCulture, out var x)
               && double.TryParse(p.Second, CultureInfo.InvariantCulture, out var y)
               && Math.Abs(x - y) <= 1e-6 * Math.Max(Math.Abs(x), Math.Abs(y)));
    }
}
