namespace ElexonConsole.Metrics;

/// <summary>GB settlement calendar: UK local days, 30-minute periods (46/50 on clock-change days).</summary>
public static class SettlementTime
{
    static readonly TimeZoneInfo Uk = Find();
    static TimeZoneInfo Find()
    {
        foreach (var id in new[] { "Europe/London", "GMT Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { }
        return TimeZoneInfo.Utc;
    }

    static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);
    public static DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(Utc(utc), Uk);
    public static string ZoneAbbrev(DateTime utc) => Uk == TimeZoneInfo.Utc ? "UTC" : Uk.IsDaylightSavingTime(ToLocal(utc)) ? "BST" : "GMT";
    public static DateOnly LocalDate(DateTime utc) => DateOnly.FromDateTime(ToLocal(utc));
    public static DateTime MidnightUtc(DateOnly d) => TimeZoneInfo.ConvertTimeToUtc(d.ToDateTime(TimeOnly.MinValue), Uk);
    public static int PeriodsInDay(DateOnly d) => (int)((MidnightUtc(d.AddDays(1)) - MidnightUtc(d)).TotalMinutes / 30);
    public static DateTime PeriodStartUtc(DateOnly d, int p) => MidnightUtc(d).AddMinutes(30 * (p - 1));

    public static (DateOnly Date, int Period) At(DateTime utc)
    {
        var d = LocalDate(utc);
        return (d, 1 + (int)((Utc(utc) - MidnightUtc(d)).TotalMinutes / 30));
    }
}
