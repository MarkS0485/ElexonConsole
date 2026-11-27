namespace ElexonConsole.Metrics;

/// <summary>
/// Audible code for a high-price acceptance: 2 beeps, a pause, then one beep for each <c>step</c> of price (floor(price / step),
/// at least one). The price is taken by size, so a bid at -£1,200 counts as 1,200. Nothing sounds below the threshold.
/// Defaults: threshold £500/MWh, step £500/MWh, so £499 is silent, £500-£999 is 2 + 1, £1699 is 2 + 3, £2500 is 2 + 5.
/// </summary>
public static class BeepCode
{
    public const int Prefix = 2;
    public const double DefaultThreshold = 500, DefaultStep = 500;

    /// <summary>Number of beeps after the pause, or null when the price is below the threshold.</summary>
    public static int? Count(double price, double threshold, double step)
    {
        if (!(step > 0)) step = DefaultStep;
        double a = Math.Abs(price);
        if (double.IsNaN(a) || a < threshold) return null;
        return Math.Max(1, (int)Math.Floor(a / step));
    }

    public static string Text(double price, double threshold, double step) =>
        Count(price, threshold, step) is { } n ? $"{Prefix} beeps, pause, {n} beep{(n == 1 ? "" : "s")}" : "no beeps (below threshold)";

    /// <summary>Checks the documented examples at the default threshold and step. Returns true when all match.</summary>
    public static bool SelfTest(out string report)
    {
        var cases = new (double Price, int? Expect)[] { (499, null), (500, 1), (999, 1), (1000, 2), (1699, 3), (2500, 5) };
        bool ok = true; var lines = new List<string>();
        foreach (var (p, e) in cases)
        {
            var got = Count(p, DefaultThreshold, DefaultStep); bool pass = got == e; ok &= pass;
            lines.Add($"{(pass ? "PASS" : "FAIL")}  £{p:0} -> {Text(p, DefaultThreshold, DefaultStep)}");
        }
        report = string.Join("\n", lines);
        return ok;
    }
}
