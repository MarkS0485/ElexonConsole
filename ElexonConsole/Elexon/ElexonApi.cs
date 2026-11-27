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
    public Task<IReadOnlyList<Rec<Notification>>> NotificationsAsync(bool m, DateTime f, DateTime t, CancellationToken ct) => Get<Notification>(Paths.Notifications(m, f, t), ct);
    public Task<IReadOnlyList<Rec<Notification>>> NotificationsForUnitAsync(bool m, string u, DateTime f, DateTime t, CancellationToken ct) => Get<Notification>(Paths.NotificationsUnit(m, u, f, t), ct);
    public Task<IReadOnlyList<Rec<Bod>>> BodAsync(string u, DateTime f, DateTime t, CancellationToken ct) => Get<Bod>(Paths.Bod(u, f, t), ct);
    public Task<IReadOnlyList<Rec<Mid>>> MarketIndexAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Mid>(Paths.MarketIndex(f, t), ct);
    public Task<IReadOnlyList<Rec<Disbsad>>> DisbsadAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Disbsad>(Paths.Disbsad(f, t), ct);
    public Task<IReadOnlyList<Rec<Netbsad>>> NetbsadAsync(DateTime f, DateTime t, CancellationToken ct) => Get<Netbsad>(Paths.Netbsad(f, t), ct);
    public Task<IReadOnlyList<Rec<Cashflow>>> CashflowsAsync(DateOnly d, int p, bool offers, CancellationToken ct) => Get<Cashflow>(Paths.Cashflows(d, p, offers), ct);
    public Task<IReadOnlyList<Rec<RemitRef>>> RemitListAsync(DateTime f, DateTime t, CancellationToken ct) => Get<RemitRef>(Paths.RemitList(f, t), ct);
    public Task<IReadOnlyList<Rec<Remit>>> RemitMessagesAsync(IEnumerable<long> ids, CancellationToken ct) => Get<Remit>(Paths.RemitMessages(ids), ct);
    public async Task<IReadOnlyList<Interconnector>> InterconnectorsAsync(CancellationToken ct) => (await Get<Interconnector>(Paths.Interconnectors, ct)).Select(r => r.V).ToList();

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
                bool transient = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                if (transient && attempt < MaxRetries) { await Backoff(attempt, ct); continue; }
                if (!resp.IsSuccessStatusCode) throw new InvalidOperationException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
                return await resp.Content.ReadAsStringAsync(ct);
            }
            catch (Exception e) when (attempt < MaxRetries && !ct.IsCancellationRequested && (e is HttpRequestException || e is TaskCanceledException))
            {
                await Backoff(attempt, ct);
            }
        }
    }

    static Task Backoff(int attempt, CancellationToken ct) =>
        Task.Delay(TimeSpan.FromMilliseconds(Math.Min(10_000, 400 * Math.Pow(2, attempt))), ct);
}
