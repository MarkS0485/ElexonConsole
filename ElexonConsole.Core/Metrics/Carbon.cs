namespace ElexonConsole.Metrics;

/// <summary>One fuel (or interconnector) row of a carbon-intensity estimate.</summary>
public sealed record CarbonPart(string Code, double Mw, double Factor, double SharePct, double Contribution);

/// <summary>An estimate for one FUELINST snapshot. <see cref="Intensity"/> is gCO2/kWh.</summary>
public sealed record CarbonResult(double Intensity, double TotalMw, IReadOnlyList<CarbonPart> Parts);

/// <summary>
/// Carbon intensity ESTIMATE from FUELINST using fixed per-fuel factors. It is not validated against any reference.
/// Factors (gCO2/kWh) are Table 1 of "Carbon Intensity Forecast Methodology" (Bruce, Ruff, Kelloway, MacMillan, Rogers;
/// National Grid ESO with the University of Oxford, January 2021; github.com/carbon-intensity/methodology):
/// biomass 120, coal 937, gas combined cycle 394, gas open cycle 651, hydro 0, nuclear 0, oil 935, other 300, solar 0,
/// wind 0, pumped storage 0, imports from France about 53, the Netherlands about 474, Belgium about 179, Ireland about 458.
/// Assumptions made here and not taken from that table: Norway (NSL) and Denmark (Viking) imports use the "other"
/// factor of 300 because the table lists no factor for them; Northern Ireland and Greenlink links use the Irish factor.
/// Method: intensity = sum(MW x factor) / sum(MW) over generation with MW above zero plus net imports (interconnector
/// MW above zero). Exports are left out. FUELINST holds transmission-metered generation only, so embedded wind and
/// solar are missing and the estimate reads high compared with a figure that includes them. No transmission-loss
/// correction is applied.
/// </summary>
public static class Carbon
{
    public const string Source = "Carbon Intensity Forecast Methodology (National Grid ESO / Univ. of Oxford, Jan 2021), Table 1";

    /// <summary>FUELINST code, label, gCO2/kWh, note.</summary>
    public static readonly (string Code, string Label, double Factor, string Note)[] Factors =
    {
        ("BIOMASS", "Biomass", 120, ""), ("COAL", "Coal", 937, ""), ("CCGT", "Gas (CCGT)", 394, ""), ("OCGT", "Gas (OCGT)", 651, ""),
        ("NPSHYD", "Hydro", 0, ""), ("NUCLEAR", "Nuclear", 0, ""), ("OIL", "Oil", 935, ""), ("OTHER", "Other", 300, ""),
        ("WIND", "Wind", 0, ""), ("PS", "Pumped storage", 0, ""),
        ("INTFR", "IFA (France)", 53, "French imports"), ("INTIFA2", "IFA2 (France)", 53, "French imports"), ("INTELEC", "ElecLink (France)", 53, "French imports"),
        ("INTNED", "BritNed (Netherlands)", 474, "Dutch imports"), ("INTNEM", "Nemo (Belgium)", 179, "Belgian imports"),
        ("INTIRL", "Moyle (N. Ireland)", 458, "Irish imports used (assumption)"), ("INTEW", "East-West (Ireland)", 458, "Irish imports"),
        ("INTGRNL", "Greenlink (Ireland)", 458, "Irish imports"),
        ("INTNSL", "NSL (Norway)", 300, "assumption: 'other' factor, no table entry"), ("INTVKL", "Viking (Denmark)", 300, "assumption: 'other' factor, no table entry"),
    };

    public static double? FactorOf(string code)
    {
        foreach (var f in Factors) if (f.Code == code) return f.Factor;
        return code.StartsWith("INT", StringComparison.Ordinal) ? 300 : null;
    }

    public static CarbonResult? Estimate(IEnumerable<(string Code, double Mw)> rows)
    {
        var parts = new List<(string Code, double Mw, double F)>();
        foreach (var (code, mw) in rows)
        {
            if (mw <= 0) continue;
            var f = FactorOf(code); if (f == null) continue;
            parts.Add((code, mw, f.Value));
        }
        double total = parts.Sum(p => p.Mw);
        if (total <= 0) return null;
        double sum = parts.Sum(p => p.Mw * p.F);
        var res = parts.OrderByDescending(p => p.Mw * p.F).ThenByDescending(p => p.Mw)
            .Select(p => new CarbonPart(p.Code, p.Mw, p.F, 100 * p.Mw / total, p.Mw * p.F / total)).ToList();
        return new CarbonResult(sum / total, total, res);
    }
}
