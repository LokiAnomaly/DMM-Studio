namespace Dmm.Core;

public sealed record Meter(string Maker, string Model, MeterKind Kind, Func<Driver> Create)
{
    public string Name => $"{Maker} {Model}";
}

/// <summary>Every supported meter.</summary>
public static class Meters
{
    public static IReadOnlyList<Meter> All { get; } = Build();

    public static Meter? Find(string? model) =>
        All.FirstOrDefault(m => m.Model.Equals(model, StringComparison.OrdinalIgnoreCase));

    private static List<Meter> Build()
    {
        var list = new List<Meter>();
        void Add(string maker, string model, Func<Driver> create, MeterKind kind = MeterKind.Handheld) =>
            list.Add(new Meter(maker, model, kind, create));
        const string uniT = "UNI-T", voltcraft = "Voltcraft";

        Add(uniT, "UT60A", () => new Ut60A(3999));
        Add(uniT, "UT60E", () => new Ut60A(3999));
        Add(uniT, "UT60F", () => new Ut60G(4000));
        Add(uniT, "UT60G", () => new Ut60G(6000));
        Add(uniT, "UT61B", () => new Ut61B(4000));
        Add(uniT, "UT61C", () => new Ut61B(6000));
        Add(uniT, "UT61D", () => new Ut61B(6000));
        Add(uniT, "UT61E", () => new Ut61E(22000));
        Add(uniT, "UT70B", () => new Ut70B(4000));
        Add(uniT, "UT70D", () => new Ut70D(8000));
        Add(uniT, "UT71A", () => new Ut71B(20000));
        Add(uniT, "UT71B", () => new Ut71B(20000));
        Add(uniT, "UT71C", () => new Ut71B(40000));
        Add(uniT, "UT71D", () => new Ut71B(40000));
        Add(uniT, "UT71E", () => new Ut71B(40000));
        Add(uniT, "UT81A", () => new Ut81B(4000), MeterKind.Scope);
        Add(uniT, "UT81B", () => new Ut81B(4000), MeterKind.Scope);
        Add(uniT, "UT108", () => new Ut109(3999));
        Add(uniT, "UT109", () => new Ut109(3999));
        Add(uniT, "UT233", () => new Ut233(9999), MeterKind.ClampOn);
        Add(uniT, "UT325", () => new Ut325(9999));
        Add(uniT, "UT803", () => new Ut70B(6000), MeterKind.Bench);
        Add(uniT, "UT804", () => new Ut71B(40000), MeterKind.Bench);
        Add(voltcraft, "VC-820", () => new Ut60A(3999));
        Add(voltcraft, "VC-840", () => new Ut60A(3999));
        Add(voltcraft, "VC-920", () => new Ut71B(40000));
        Add(voltcraft, "VC-940", () => new Ut71B(40000));
        Add(voltcraft, "VC-960", () => new Ut71B(40000));
        Add(voltcraft, "VC-1008", () => new Ut81B(4000), MeterKind.Scope);
        Add("Vichy", "VC99", () => new Ut61B(6000));
        Add("Metex", "ME-22T", () => new Metex(false));
        Add("Metex", "M4650CR", () => new Metex(true));
        Add("TongHui", "TH1942", () => new TongHui(), MeterKind.Bench);
        Add("Fluke", "8808A", () => new Fluke8808A(), MeterKind.Bench);
        for (var n = 1; n <= 4; n++)
        {
            var count = n;
            Add("Demo", $"Demo{n}", () => new Demo(count), MeterKind.Bench);
        }
        return list;
    }
}
