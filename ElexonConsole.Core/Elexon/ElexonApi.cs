using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ElexonConsole.Elexon;

/// <summary>Minimal keyless Elexon Insights (BMRS) client: retry with exponential backoff, bare-array or {data:[]} parse.</summary>
public sealed class ElexonApi : IElexonApi
{
    public const string BaseUrl = "https://data.elexon.co.uk/bmrs/api/v1";
    const int MaxRetries = 5;
    public static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };
    readonly HttpClient _http = CreateHttp();
    public ApiStats Stats { get; } = new();

    static HttpClient CreateHttp()
    {
        var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(60) };
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "ElexonConsole/1.0");
        return h;
    }

    public static string T(DateTime utc) => utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
    static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    /// <summary>Endpoint paths, shared by the live dashboard and the export command.</summary>
    public static class Paths
    {
        public static string Frequency(DateTime f, DateTime t) => $"system/frequency?from={T(f)}&to={T(t)}&format=json";
        public static string Acceptances(DateTime f, DateTime t) => $"datasets/BOALF/stream?from={T(f)}&to={T(t)}";
        public static string Volumes(DateOnly d, int p, bool offers) => $"balancing/settlement/acceptance/volumes/all/{(offers ? "offer" : "bid")}/{D(d)}/{p}";
        public static string FuelInst(DateTime f, DateTime t) => $"datasets/FUELINST?publishDateTimeFrom={T(f)}&publishDateTimeTo={T(t)}&format=json";
        public static string Demand(DateOnly d, int? p) => $"demand/outturn?settlementDateFrom={D(d)}&settlementDateTo={D(d)}" + (p is null ? "" : $"&settlementPeriod={p}");
        public static string Prices(DateOnly d, int? p) => $"balancing/settlement/system-prices/{D(d)}" + (p is null ? "" : $"/{p}");
        public static string Warnings(DateTime f, DateTime t) => $"datasets/SYSWARN?publishDateTimeFrom={T(f)}&publishDateTimeTo={T(t)}&format=json";
        public static string LossOfLoad(DateTime f, DateTime t) => $"forecast/system/loss-of-load?from={T(f)}&to={T(t)}&format=json";
        public static string Physical(string u, DateTime f, DateTime t) => $"balancing/physical?bmUnit={Uri.EscapeDataString(u)}&from={T(f)}&to={T(t)}&dataset=PN&format=json";
        public static string PnStream(DateOnly d, IEnumerable<string> units) => $"datasets/PN/stream?from={D(d)}&to={D(d)}&settlementPeriodFrom=1&settlementPeriodTo=50&" + string.Join("&", units.Select(u => "bmUnit=" + Uri.EscapeDataString(u)));
        public static string PnAll(DateOnly d, int p) => $"balancing/physical/all?dataset=PN&settlementDate={D(d)}&settlementPeriod={p}&format=json";
        public static string Notifications(bool mels, DateTime f, DateTime t) => $"datasets/{(mels ? "MELS" : "MILS")}/stream?from={T(f)}&to={T(t)}";
        public static string NotificationsUnit(bool mels, string u, DateTime f, DateTime t) => $"datasets/{(mels ? "MELS" : "MILS")}?bmUnit={Uri.EscapeDataString(u)}&from={T(f)}&to={T(t)}&format=json";
        public static string Bod(string u, DateTime f, DateTime t) => $"balancing/bid-offer?bmUnit={Uri.EscapeDataString(u)}&from={T(f)}&to={T(t)}&format=json";
        public static string MarketIndex(DateTime f, DateTime t) => $"balancing/pricing/market-index?from={T(f)}&to={T(t)}&format=json";
        public static string Disbsad(DateTime f, DateTime t) => $"datasets/DISBSAD/stream?from={T(f)}&to={T(t)}";
        public static string Netbsad(DateTime f, DateTime t) => $"datasets/NETBSAD/stream?from={T(f)}&to={T(t)}";
        public static string RemitList(DateTime f, DateTime t) => $"remit/list/by-publish?from={T(f)}&to={T(t)}&latestRevisionOnly=true&format=json";
        public static string RemitMessages(IEnumerable<long> ids) => "remit?" + string.Join("&", ids.Select(i => $"messageId={i}")) + "&format=json";
        public static string Cashflows(DateOnly d, int p, bool offers) => $"balancing/settlement/indicative/cashflows/all/{(offers ? "offer" : "bid")}/{D(d)}/{p}";
        public static string WindSolarActual(DateTime f, DateTime t) => $"generation/actual/per-type/wind-and-solar?from={T(f)}&to={T(t)}&format=json";
        public static string WindSolarDayAhead(DateTime f, DateTime t) => $"forecast/generation/wind-and-solar/day-ahead?from={T(f)}&to={T(t)}&processType=day%20ahead&format=json";
        public const string WindForecast = "forecast/generation/wind?format=json";
        public static string DemandForecastEarliest(DateTime f, DateTime t) => $"forecast/demand/day-ahead/earliest?from={T(f)}&to={T(t)}&format=json";
        public static string DemandForecastLatest(DateTime f, DateTime t) => $"forecast/demand/day-ahead/latest?from={T(f)}&to={T(t)}&format=json";
        public static string Stack(DateOnly d, int p, bool offers) => $"balancing/settlement/stack/all/{(offers ? "offer" : "bid")}/{D(d)}/{p}?format=json";
        public static string AcceptanceByNumber(long n) => $"balancing/acceptances/{n}?format=json";
        public static string CashflowsUnit(DateOnly d, string u, bool offers) => $"balancing/settlement/indicative/cashflows/all/{(offers ? "offer" : "bid")}/{D(d)}?bmUnit={Uri.EscapeDataString(u)}&format=json";
        public const string IndicativePeaks = "demand/peak/indicative?data=operational&format=json";
        public const string TriadPeaks = "demand/peak/triad?data=operational&format=json";
        public const string DemandDayAhead = "forecast/demand/day-ahead?format=json";
        public const string DemandDaily = "forecast/demand/daily?format=json";
        public static string ServiceVolumes(DateTime f, DateTime t) => $"balancing/nonbm/volumes?from={T(f)}&to={T(t)}&format=json";
        public static string DynamicAll(DateOnly d, int p) => $"balancing/dynamic/all?settlementDate={D(d)}&settlementPeriod={p}&format=json";
        public static string RatesAll(DateOnly d, int p) => $"balancing/dynamic/rates/all?settlementDate={D(d)}&settlementPeriod={p}&format=json";
        public static string AcceptancePrices(DateOnly d, int p) => $"balancing/settlement/acceptances/all/{D(d)}/{p}?format=json";
        public static string CashflowsDay(DateOnly d, bool offers) => $"balancing/settlement/indicative/cashflows/all/{(offers ? "offer" : "bid")}/{D(d)}?format=json";
        public const string Interconnectors = "reference/interconnectors/all";
        public const string DailyMargin = "forecast/margin/daily";
        public const string BmUnits = "reference/bmunits/all";
    }

    public Task<IReadOnlyList<Rec<FreqPoint>>> FrequencyAsync(DateTime f, DateTime t, CancellationToken ct) => Get<FreqPoint>(Paths.Frequency(f, t), ct);
    public Task<IReadOnlyList<Rec<Boalf>>> AcceptancesAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Boalf>(Paths.Acceptances(f, t), ct);
    public Task<IReadOnlyList<Rec<Boav>>> AcceptanceVolumesAsync(DateOnly d, int p, bool offers, CancellationToken ct) => Get<Boav>(Paths.Volumes(d, p, offers), ct);
    public async Task<IReadOnlyList<Bmu>> BmUnitsAsync(CancellationToken ct) => (await Get<Bmu>(Paths.BmUnits, ct)).Select(r => r.V).ToList();
    public Task<IReadOnlyList<Rec<FuelInst>>> FuelInstAsync(DateTime f, DateTime t, CancellationToken ct) => Get<FuelInst>(Paths.FuelInst(f, t), ct);
    public Task<IReadOnlyList<Rec<DemandOutturn>>> DemandAsync(DateOnly d, int? p, CancellationToken ct) => Get<DemandOutturn>(Paths.Demand(d, p), ct);
    public Task<IReadOnlyList<Rec<SystemPrice>>> SystemPricesAsync(DateOnly d, int? p, CancellationToken ct) => Get<SystemPrice>(Paths.Prices(d, p), ct);
    public Task<IReadOnlyList<Rec<SysWarn>>> WarningsAsync(DateTime f, DateTime t, CancellationToken ct) => Get<SysWarn>(Paths.Warnings(f, t), ct);
    public Task<IReadOnlyList<Rec<Lolp>>> LossOfLoadAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Lolp>(Paths.LossOfLoad(f, t), ct);
    public Task<IReadOnlyList<Rec<DailyMargin>>> DailyMarginAsync(CancellationToken ct) => Get<DailyMargin>(Paths.DailyMargin, ct);

    public Task<IReadOnlyList<Rec<Physical>>> PhysicalAsync(string u, DateTime f, DateTime t, CancellationToken ct) => Get<Physical>(Paths.Physical(u, f, t), ct);
    public Task<IReadOnlyList<Rec<Physical>>> PnAllAsync(DateOnly d, int p, CancellationToken ct) => Get<Physical>(Paths.PnAll(d, p), ct);
    public Task<IReadOnlyList<Rec<Physical>>> PnDayAsync(DateOnly d, IReadOnlyList<string> units, CancellationToken ct) => Get<Physical>(Paths.PnStream(d, units), ct);
    public Task<IReadOnlyList<Rec<Notification>>> NotificationsAsync(bool m, DateTime f, DateTime t, CancellationToken ct) => Get<Notification>(Paths.Notifications(m, f, t), ct);
    public Task<IReadOnlyList<Rec<Notification>>> NotificationsForUnitAsync(bool m, string u, DateTime f, DateTime t, CancellationToken ct) => Get<Notification>(Paths.NotificationsUnit(m, u, f, t), ct);
    public Task<IReadOnlyList<Rec<Bod>>> BodAsync(string u, DateTime f, DateTime t, CancellationToken ct) => Get<Bod>(Paths.Bod(u, f, t), ct);
    public Task<IReadOnlyList<Rec<Mid>>> MarketIndexAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Mid>(Paths.MarketIndex(f, t), ct);
    public Task<IReadOnlyList<Rec<Disbsad>>> DisbsadAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Disbsad>(Paths.Disbsad(f, t), ct);
    public Task<IReadOnlyList<Rec<Netbsad>>> NetbsadAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Netbsad>(Paths.Netbsad(f, t), ct);
    public Task<IReadOnlyList<Rec<Cashflow>>> CashflowsAsync(DateOnly d, int p, bool offers, CancellationToken ct) => Get<Cashflow>(Paths.Cashflows(d, p, offers), ct);
    public Task<IReadOnlyList<Rec<RemitRef>>> RemitListAsync(DateTime f, DateTime t, CancellationToken ct) => Get<RemitRef>(Paths.RemitList(f, t), ct);
    public Task<IReadOnlyList<Rec<Remit>>> RemitMessagesAsync(IEnumerable<long> ids, CancellationToken ct) => Get<Remit>(Paths.RemitMessages(ids), ct);
    public Task<IReadOnlyList<Rec<WindSolar>>> WindSolarActualAsync(DateTime f, DateTime t, CancellationToken ct) => Get<WindSolar>(Paths.WindSolarActual(f, t), ct);
    public Task<IReadOnlyList<Rec<WindSolar>>> WindSolarDayAheadAsync(DateTime f, DateTime t, CancellationToken ct) => Get<WindSolar>(Paths.WindSolarDayAhead(f, t), ct);
    public Task<IReadOnlyList<Rec<WindFor>>> WindForecastAsync(CancellationToken ct) => Get<WindFor>(Paths.WindForecast, ct);
    public Task<IReadOnlyList<Rec<DemandForecast>>> DemandForecastAsync(bool earliest, DateTime f, DateTime t, CancellationToken ct) => Get<DemandForecast>(earliest ? Paths.DemandForecastEarliest(f, t) : Paths.DemandForecastLatest(f, t), ct);
    public Task<IReadOnlyList<Rec<StackRow>>> StackAsync(DateOnly d, int p, bool offers, CancellationToken ct) => Get<StackRow>(Paths.Stack(d, p, offers), ct);
    public Task<IReadOnlyList<Rec<Boalf>>> AcceptanceByNumberAsync(long n, CancellationToken ct) => Get<Boalf>(Paths.AcceptanceByNumber(n), ct);
    public Task<IReadOnlyList<Rec<Cashflow>>> CashflowsForUnitAsync(DateOnly d, string u, bool offers, CancellationToken ct) => Get<Cashflow>(Paths.CashflowsUnit(d, u, offers), ct);
    public Task<IReadOnlyList<Rec<DemandPeak>>> IndicativePeaksAsync(CancellationToken ct) => Get<DemandPeak>(Paths.IndicativePeaks, ct);
    public Task<IReadOnlyList<Rec<DemandPeak>>> TriadPeaksAsync(CancellationToken ct) => Get<DemandPeak>(Paths.TriadPeaks, ct);
    public Task<IReadOnlyList<Rec<DemandForecast>>> DemandDayAheadAsync(CancellationToken ct) => Get<DemandForecast>(Paths.DemandDayAhead, ct);
    public Task<IReadOnlyList<Rec<DailyDemandForecast>>> DemandDailyAsync(CancellationToken ct) => Get<DailyDemandForecast>(Paths.DemandDaily, ct);
    public Task<IReadOnlyList<Rec<ServiceVolume>>> ServiceVolumesAsync(DateTime f, DateTime t, CancellationToken ct) => Get<ServiceVolume>(Paths.ServiceVolumes(f, t), ct);
    public Task<IReadOnlyList<Rec<DynamicRow>>> DynamicAsync(DateOnly d, int p, CancellationToken ct) => Get<DynamicRow>(Paths.DynamicAll(d, p), ct);
    public Task<IReadOnlyList<Rec<RateRow>>> RatesAsync(DateOnly d, int p, CancellationToken ct) => Get<RateRow>(Paths.RatesAll(d, p), ct);
    public Task<IReadOnlyList<Rec<AcceptancePrice>>> AcceptancePricesAsync(DateOnly d, int p, CancellationToken ct) => Get<AcceptancePrice>(Paths.AcceptancePrices(d, p), ct);
    public Task<IReadOnlyList<Rec<Cashflow>>> CashflowsDayAsync(DateOnly d, bool offers, CancellationToken ct) => Get<Cashflow>(Paths.CashflowsDay(d, offers), ct);
    public async Task<IReadOnlyList<Interconnector>> InterconnectorsAsync(CancellationToken ct) => (await Get<Interconnector>(Paths.Interconnectors, ct)).Select(r => r.V).ToList();

    /// <summary>One GET of the health endpoint, no retries: 200 healthy, 429 too many requests, 503 unhealthy or degraded.</summary>
    public async Task<HealthResult> HealthAsync(CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var resp = await _http.GetAsync($"{BaseUrl}/health", ct);
            Stats.Record((int)resp.StatusCode, resp.Headers.RetryAfter?.Delta);
            return new HealthResult((int)resp.StatusCode, sw.ElapsedMilliseconds, null, DateTime.UtcNow);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Stats.Record(null);
            return new HealthResult(null, sw.ElapsedMilliseconds, e.Message, DateTime.UtcNow);
        }
    }

    public async Task<string> GetRawAsync(string path, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await GetWithRetries($"{BaseUrl}/{path}", ct));
        return Rows(doc.RootElement, path).GetRawText();
    }

    static JsonElement Rows(JsonElement root, string path)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d)) root = d;
        if (root.ValueKind != JsonValueKind.Array) throw new InvalidOperationException($"Unexpected response shape for {path}");
        return root;
    }

    async Task<IReadOnlyList<Rec<TRow>>> Get<TRow>(string path, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(await GetWithRetries($"{BaseUrl}/{path}", ct));
        var list = new List<Rec<TRow>>();
        foreach (var el in Rows(doc.RootElement, path).EnumerateArray())
            list.Add(new Rec<TRow>(el.Deserialize<TRow>(Opts)!, el.GetRawText()));
        return list;
    }

    async Task<string> GetWithRetries(string url, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(url, ct);
                Stats.Record((int)resp.StatusCode, resp.Headers.RetryAfter?.Delta);
                bool transient = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                if (transient && attempt < MaxRetries) { await Backoff(attempt, ct); continue; }
                if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return await resp.Content.ReadAsStringAsync(ct);
            }
            catch (Exception e) when (attempt < MaxRetries && !ct.IsCancellationRequested && (e is HttpRequestException || e is TaskCanceledException))
            {
                Stats.Record(null);
                await Backoff(attempt, ct);
            }
        }
    }

    /// <summary>One GET of a path under <see cref="BaseUrl"/> with the same retries, backoff and request counting as every other call, returning the response
    /// as published (status, content type, body text) instead of throwing on an HTTP error, for the generic Insights pages and a future archive.
    /// A network failure after the last retry comes back with a null status and the error text.</summary>
    public async Task<RawResponse> FetchRawAsync(string relative, CancellationToken ct)
    {
        string url = $"{BaseUrl}/{relative.TrimStart('/')}";
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(url, ct);
                Stats.Record((int)resp.StatusCode, resp.Headers.RetryAfter?.Delta);
                bool transient = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                if (transient && attempt < MaxRetries) { await Backoff(attempt, ct); continue; }
                string body = await resp.Content.ReadAsStringAsync(ct);
                return new RawResponse(url, (int)resp.StatusCode, resp.ReasonPhrase, resp.Content.Headers.ContentType?.ToString(), body, DateTime.UtcNow, null);
            }
            catch (Exception e) when (!ct.IsCancellationRequested && (e is HttpRequestException || e is TaskCanceledException))
            {
                Stats.Record(null);
                if (attempt >= MaxRetries) return new RawResponse(url, null, null, null, "", DateTime.UtcNow, e.Message);
                await Backoff(attempt, ct);
            }
        }
    }

    static Task Backoff(int attempt, CancellationToken ct) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Min(10_000, 400 * Math.Pow(2, attempt))), ct);
}
