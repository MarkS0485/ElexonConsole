using System.Globalization;
using ElexonConsole.Data;
using ElexonConsole.Elexon;
using ElexonConsole.UI;
using Spectre.Console;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;

// args: [export|tags] [--data dir] [--once] [--screen n] [--meters n] [--unit bmu] [--date d] [--period p] [--before min] [--after min] [--tag n|all] [--from iso] [--to iso] [--out dir]
string? cmd = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : null;
var opt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (int i = cmd == null ? 0 : 1; i < args.Length; i++)
    if (args[i].StartsWith("--")) opt[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
int Int(string k, int def) => opt.TryGetValue(k, out var v) && int.TryParse(v, out var n) ? n : def;
DateTime Utc(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

if (opt.ContainsKey("help") || cmd is "help")
{
    Console.WriteLine("""
        ElexonConsole                      live dashboard (q quit, r refresh, t tag)
        ElexonConsole --once               fetch once, print a static render of the dashboard, exit
        ElexonConsole --screen <1-6>       the same for one screen (--unit <bmu> on 2, --date yyyy-mm-dd --period <p> on 4, --meters <n> on 8)
        ElexonConsole tags                 list tags
        ElexonConsole export --tag <n|all> --out <dir>
        ElexonConsole export --from <utc iso> --to <utc iso> --out <dir>
        options: --data <dir> (default: local app-data/ElexonConsole)  --before <min> --after <min> (tag window, default 30/30)
        """);
    return 0;
}

Log.Init(Path.GetFullPath(opt.GetValueOrDefault("data") ?? Store.DefaultDir()));
Log.Info("args parsed");
var store = new Store(opt.GetValueOrDefault("data"));
Log.Info("store opened");
var api = new ElexonApi();

if (cmd == "tags")
{
    var tags = store.Tags;
    if (tags.Count == 0) Console.WriteLine($"no tags in {store.TagsPath}");
    foreach (var t in tags)
        Console.WriteLine($"#{t.N}  {t.LocalTime} local  {t.UtcTime}  {t.SettlementDate} P{t.Period}  window {t.WindowFromUtc} .. {t.WindowToUtc}  {t.Note}");
    return 0;
}

if (cmd == "export")
{
    if (!opt.TryGetValue("out", out var outDir)) { Console.Error.WriteLine("export needs --out <dir>"); return 2; }
    var windows = new List<(string, Tag?, DateTime, DateTime)>();
    if (opt.TryGetValue("tag", out var sel))
    {
        var tags = store.Tags.Where(t => sel == "all" || sel == "true" || sel == t.N.ToString()).ToList();
        if (tags.Count == 0) { Console.Error.WriteLine($"no matching tag in {store.TagsPath}"); return 2; }
        foreach (var t in tags) windows.Add(($"tag-{t.N}", t, Utc(t.WindowFromUtc), Utc(t.WindowToUtc)));
    }
    else if (opt.TryGetValue("from", out var f) && opt.TryGetValue("to", out var to))
        windows.Add(($"window-{Utc(f):yyyyMMddTHHmmss}", null, Utc(f), Utc(to)));
    else { Console.Error.WriteLine("export needs --tag <n|all> or --from/--to"); return 2; }
    foreach (var (label, tag, from, to) in windows)
    {
        Console.WriteLine($"exporting {label}: {from:u} .. {to:u}");
        await Exporter.ExportWindowAsync(api, store, Path.Combine(outDir, label), label, tag, from, to, CancellationToken.None);
    }
    Console.WriteLine($"done: {Path.GetFullPath(outDir)}");
    return 0;
}

var feeds = new Feeds(api, store);
Log.Info("api and feeds created");
AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Info("UNHANDLED: " + e.ExceptionObject);
var dash = new Host(api, store, feeds, new DashboardOptions(Int("before", 30), Int("after", 30)),
    opt.TryGetValue("meters", out var mtr) && double.TryParse(mtr, NumberStyles.Float, CultureInfo.InvariantCulture, out var mv) && mv > 0 ? mv : 27_000_000);
if (opt.TryGetValue("keys", out var keys)) dash.InjectKeys = keys;
if (opt.TryGetValue("unit", out var unit)) dash.Assets.OpenForOnce(unit);
if (opt.TryGetValue("date", out var dts)) dash.Settlement.Date = DateOnly.Parse(dts, CultureInfo.InvariantCulture);
if (opt.TryGetValue("period", out var per) && int.TryParse(per, out var pn)) dash.Settlement.Drill = pn;
if (opt.ContainsKey("once") || opt.ContainsKey("screen"))
{
    int sc = Int("screen", 1);
    if (sc < 1 || sc > dash.ScreenCount) { Console.Error.WriteLine($"--screen must be 1-{dash.ScreenCount}"); return 2; }
    int sw = 240, sh = 65;
    if (opt.TryGetValue("size", out var sz) && sz.Split('x') is [var a, var b] && int.TryParse(a, out var pa) && int.TryParse(b, out var pb)) { sw = pa; sh = pb; }
    return await dash.RunOnceAsync(sc - 1, sw, sh);
}
if (Console.IsOutputRedirected || Console.IsInputRedirected) { AnsiConsole.MarkupLine("[red]Interactive mode needs a terminal. Use --once for a static render.[/]"); return 2; }
Log.Info("starting live display");
await dash.RunLiveAsync();
return 0;
