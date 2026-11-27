namespace ElexonConsole.Metrics;

/// <summary>
/// Transmission inertia ESTIMATE, ported from GridGlass (Models/FuelMix.cs):
/// constants and the PowerFactor at lines 22-27, the per-row clamp max(0, MW) at line 59, and the sum
/// <c>H * (MW / 0.9) / 1000</c> over spinning (synchronous) fuels at lines 73-74 (result in GVA·s).
/// Which fuels spin comes from GridGlass Models/Fuels.cs Classify (lines 22-48), applied here to the Elexon FUELINST codes:
/// NUCLEAR, COAL, CCGT, OCGT, BIOMASS, NPSHYD (hydro) and PS (pumped storage) are synchronous; wind, OIL, OTHER and the
/// interconnectors contribute nothing. This is a calculated estimate, not a published value.
/// </summary>
public static class Inertia
{
    /// <summary>MW to MVA proxy when only dispatched MW is known (GridGlass FuelMix.cs line 27).</summary>
    public const double PowerFactor = 0.9;

    /// <summary>Fuel-typical inertia constant H in seconds (GridGlass FuelMix.cs lines 22-26), by FUELINST code.</summary>
    public static readonly (string Code, string Label, double H)[] Constants =
    {
        ("NUCLEAR", "Nuclear", 4.5), ("COAL", "Coal", 4.0), ("CCGT", "Gas (CCGT)", 5.0), ("OCGT", "Gas (OCGT)", 3.0),
        ("BIOMASS", "Biomass", 4.0), ("NPSHYD", "Hydro", 3.0), ("PS", "Pumped storage", 3.0),
    };

    /// <summary>GVA·s from (FUELINST code, MW) rows.</summary>
    public static double Estimate(IEnumerable<(string Code, double Mw)> rows)
    {
        double total = 0;
        foreach (var (code, mwRaw) in rows)
        {
            double mw = Math.Max(0, mwRaw);
            foreach (var c in Constants) if (c.Code == code) total += c.H * (mw / PowerFactor) / 1000.0;
        }
        return total;
    }
}
