namespace Dmm.Core;

/// <summary>Symbols a meter can show next to its reading (order as in the original dmm.h).</summary>
[Flags]
public enum Features : uint
{
    None = 0,
    LowBat = 1u << 0, Beep = 1u << 1, Diode = 1u << 2, Delta = 1u << 3, Sigma = 1u << 4, Beta = 1u << 5,
    Hold = 1u << 6, Auto = 1u << 7, Hfe = 1u << 8, Ef = 1u << 9, Man = 1u << 10, Min = 1u << 11,
    Max = 1u << 12, Ac = 1u << 13, Dc = 1u << 14, Phase1 = 1u << 15, Phase2 = 1u << 16, Phase3 = 1u << 17,
    LeftRotation = 1u << 18, RightRotation = 1u << 19, CosPhi = 1u << 20, Phi = 1u << 21,
}

/// <summary>Unit codes used by the decoders.</summary>
public enum UnitCode
{
    None, Volt, Ohm, Farad, Hertz, Ampere, Celsius, Fahrenheit, Watt, Percent, Siemens, Henry, Kelvin,
    Rpm, Second, VoltAmpere, Var, WattHour, VoltAmpereHour, VarHour, Degree,
}

public sealed record Readout
{
    /// <summary>In base units; NaN for overload or unknown.</summary>
    public double Value { get; set; } = double.NaN;

    /// <summary>Limits of the current range; both 0 when unknown.</summary>
    public double Min { get; set; }
    public double Max { get; set; }

    /// <summary>The text on the meter's display, without unit.</summary>
    public string Digits { get; set; } = "";

    /// <summary>Power of ten of the unit prefix on the display.</summary>
    public int Prefix { get; set; }

    public UnitCode Unit { get; set; }

    /// <summary>Free-form unit for meters that send an unknown one.</summary>
    public string CustomUnit { get; set; } = "";

    public string Description { get; set; } = "";

    private static readonly string[] UnitNames =
        ["", "V", "Ω", "F", "Hz", "A", "°C", "°F", "W", "%", "S", "H", "K", "1/min", "s", "VA", "var", "Wh", "VAh", "varh", "°"];

    public static string UnitName(UnitCode unit) =>
        (uint)unit < UnitNames.Length ? UnitNames[(int)unit] : "";

    public static string PrefixName(int power) => power switch
    {
        -2 => "c", -1 => "d", 2 => "h", 0 => "",
        _ => power is >= -18 and <= 18 ? "afpnµm kMGTPE"[(power + 18) / 3].ToString().Trim() : "",
    };

    /// <summary>Unit without prefix, matching <see cref="Value"/>.</summary>
    public string BaseUnit => Unit != UnitCode.None ? UnitName(Unit) : CustomUnit;

    /// <summary>Unit with prefix, matching <see cref="Digits"/>.</summary>
    public string DisplayUnit => PrefixName(Prefix) + BaseUnit;
}

/// <summary>One scope trace, as sent by the UT81A/B.</summary>
public sealed record ScopeData
{
    public int GridX { get; init; } = 8;
    public int GridY { get; init; } = 8;
    public int FullScale { get; init; } = 128;

    /// <summary>1-2-5 step: 0 = 1 s/div, 1 = 2 s, -1 = 500 ms, ...</summary>
    public int Timebase { get; init; }
    public bool TimebaseAuto { get; init; }

    /// <summary>1-2-5 step: 0 = 1 V/div, ...</summary>
    public int Deflection { get; init; }
    public bool DeflectionAuto { get; init; }
    public UnitCode Unit { get; init; } = UnitCode.Volt;

    public int TriggerX { get; init; }
    public int TriggerY { get; init; }
    public int TriggerSource { get; init; }
    public int Offset { get; init; }
    public sbyte[] Samples { get; init; } = [];

    /// <summary>Text such as "500 mV" for a 1-2-5 step code.</summary>
    public static string Step(int code, UnitCode unit)
    {
        code += 6 * 9;
        var prefix = code / 9;
        code %= 9;
        var text = "125"[code % 3] + new string('0', code / 3);
        var letter = prefix < 13 ? "afpnµm kMGTPE"[prefix].ToString().Trim() : "";
        return $"{text} {letter}{Readout.UnitName(unit)}";
    }

    /// <summary>Volts (or amperes) per raw sample count, as the original DDE trace export used it.</summary>
    public double SampleScale
    {
        get
        {
            var quot = (Deflection + 81) / 3 - 27;
            var rem = (Deflection + 81) % 3;
            return new[] { 1, 2, 5 }[rem] * Math.Pow(10, quot) / 64;
        }
    }
}

public sealed record Frame(Features Features, IReadOnlyList<Readout> Readouts, ScopeData? Scope = null);

public enum MeterKind { Handheld, Scope, Bench, ClampOn }
