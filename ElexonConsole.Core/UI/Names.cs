using ElexonConsole.Elexon;

namespace ElexonConsole.UI;

/// <summary>Plain-English names for Elexon codes, kept in one place.</summary>
public static class Names
{
    static readonly Dictionary<string, string> Fuels = new()
    {
        ["WIND"] = "Wind", ["CCGT"] = "Gas (CCGT)", ["NUCLEAR"] = "Nuclear", ["BIOMASS"] = "Biomass", ["NPSHYD"] = "Hydro",
        ["PS"] = "Pumped", ["OCGT"] = "Gas (OCGT)", ["COAL"] = "Coal", ["OIL"] = "Oil", ["OTHER"] = "Other",
    };
    static readonly Dictionary<string, string> Colours = new()
    {
        ["WIND"] = "green", ["CCGT"] = "orange1", ["NUCLEAR"] = "magenta", ["BIOMASS"] = "olive", ["NPSHYD"] = "deepskyblue1",
        ["PS"] = "blue", ["OCGT"] = "darkorange", ["COAL"] = "grey", ["OIL"] = "grey", ["OTHER"] = "silver",
    };
    static readonly Dictionary<string, string> Ics = new()
    {
        ["INTELEC"] = "ElecLink FR", ["INTEW"] = "East-West IE", ["INTFR"] = "IFA FR", ["INTGRNL"] = "Greenlink IE",
        ["INTIFA2"] = "IFA2 FR", ["INTIRL"] = "Moyle NI", ["INTNED"] = "BritNed NL", ["INTNEM"] = "Nemo BE",
        ["INTNSL"] = "NSL NO", ["INTVKL"] = "Viking DK",
    };
    public static string Fuel(string code) => Fuels.GetValueOrDefault(code, code);
    public static string FuelColour(string code) => Colours.GetValueOrDefault(code, "white");
    public static string Interconnector(string code) => Ics.GetValueOrDefault(code, code);

    /// <summary>A readable name for a BM unit: its reference name when that is a real name, otherwise "lead party fuel" (for example
    /// "Uniper UK Limited CCGT"), otherwise the lead party, otherwise the unit id. Some units carry their own id as their name.</summary>
    public static string Station(Bmu? b, string unitId)
    {
        string id = b?.ElexonBmUnit ?? unitId;
        string? name = b?.BmUnitName?.Trim();
        bool real = !string.IsNullOrEmpty(name) && !string.Equals(name, id, StringComparison.OrdinalIgnoreCase) && !string.Equals(name, b?.NationalGridBmUnit, StringComparison.OrdinalIgnoreCase);
        if (real) return name!;
        string? lead = b?.LeadPartyName?.Trim();
        if (string.IsNullOrEmpty(lead)) return unitId;
        return string.IsNullOrWhiteSpace(b?.FuelType) ? lead : $"{lead} {b!.FuelType}";
    }
}
