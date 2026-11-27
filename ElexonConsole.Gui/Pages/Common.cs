using Avalonia.Controls;
using Avalonia.Media;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Metrics;
using ElexonConsole.UI;

namespace ElexonConsole.Gui.Pages;

/// <summary>Axis ticks and small helpers shared by the pages.</summary>
public static class Ticks
{
    /// <summary>X is minutes since <paramref name="from"/>; labels are UK local HH:mm.</summary>
    public static List<(double, string)> Time(DateTime from, DateTime to)
    {
        double mins = (to - from).TotalMinutes; int[] steps = { 5, 10, 15, 30, 60, 120, 180, 360, 720 };
        int step = steps.FirstOrDefault(s => mins / s <= 9, steps[^1]);
        var res = new List<(double, string)>();
        for (var t = new DateTime(from.Year, from.Month, from.Day, 0, 0, 0, DateTimeKind.Utc); t <= to; t = t.AddMinutes(step))
            if (t >= from) res.Add(((t - from).TotalMinutes, SettlementTime.ToLocal(t).ToString("HH:mm")));
        return res;
    }

    /// <summary>X is the settlement period (1..n); labels are the period's local start time, every four periods.</summary>
    public static List<(double, string)> Period(DateOnly date, int periods)
    {
        var res = new List<(double, string)>();
        for (int p = 1; p <= periods; p += 4) res.Add((p, SettlementTime.ToLocal(SettlementTime.PeriodStartUtc(date, p)).ToString("HH:mm")));
        return res;
    }

    public static IBrush FuelBrush(string code) => code switch
    {
        "WIND" => Pal.Green, "CCGT" => Pal.Orange, "NUCLEAR" => Pal.Magenta, "BIOMASS" => Pal.Amber, "NPSHYD" => Pal.Accent, "PS" => new SolidColorBrush(Color.Parse("#4F7CFF")),
        "OCGT" => new SolidColorBrush(Color.Parse("#E07B39")), _ => Pal.Muted,
    };
}

/// <summary>Small helpers shared by the pages.</summary>
public static class PageUtil
{
    /// <summary>A chart that takes the height its card row gives it.</summary>
    public static LineChart Chart() => new();

    /// <summary>Today's money datasets, shared by the Per meter page and the Financials day-totals panel (one cache entry, one load, the same figures).</summary>
    public static (ElexonConsole.Metrics.CashDay? Data, bool Loading, string? Error) CashDay(AppModel m) =>
        m.Od.Get("cashday", ct => ElexonConsole.Metrics.DayMoney.LoadTodayAsync(m.Api, m.Store, ct), TimeSpan.FromMinutes(3));
}
