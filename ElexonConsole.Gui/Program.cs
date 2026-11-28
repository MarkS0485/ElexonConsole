using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ElexonConsole.Gui;

public sealed class App : Application
{
    /// <summary>The shared model, set before the app starts.</summary>
    public static AppModel Model { get; set; } = null!;

    public override void Initialize()
    {
        var fluent = new FluentTheme(); fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#21C7E6"), RegionColor = Color.Parse("#0A0E13") };
        Styles.Add(fluent);
        RequestedThemeVariant = ThemeVariant.Dark;
        AppStyles.Apply(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
        {
            var w = new MainWindow(Model);
            d.MainWindow = w;
            d.ShutdownRequested += (_, _) => Model.Stop();
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public static class Program
{
    /// <summary>Options: --data &lt;dir&gt;, --offline, --smoke, plus the alert options of the console app (--alert-*, --high-price-*, --no-bell).</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var opt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
            if (args[i].StartsWith("--")) opt[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
        App.Model = new AppModel(opt);
        var builder = AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
        if (opt.ContainsKey("smoke")) { int rc = Smoke(builder, opt); Console.Out.Flush(); Environment.Exit(rc); return rc; }   // the shown (off-screen) window would keep the process alive
        App.Model.Start();
        return builder.StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Starts the toolkit, loads one poll of every feed, builds the window (shown off screen so styles and templates apply), updates every page twice with live data,
    /// fails on any background load or feed error, then lays the shell out at 1100x700, 1920x1080 and 3840x2160 and fails on any zero-sized card, chart, dial or table or any card whose content is clipped.
    /// With --shots &lt;dir&gt; it also renders every page of every tab at each size to PNG files. --pages marks | insights | insights:&lt;text&gt; limits the run to
    /// Mark's View, or to the generated pages (all, or those whose operation id or tag contains the text); the default is all. The window is shown off screen,
    /// not maximised, not activated, transparent and out of the taskbar, so nothing appears on the desktop.</summary>
    static int Smoke(AppBuilder builder, IReadOnlyDictionary<string, string> opt)
    {
        try
        {
            builder.SetupWithoutStarting();
            var pages = opt.TryGetValue("pages", out var pg) && pg != "true" ? pg : "all";
            bool marks = pages is "all" or "marks", insights = pages == "all" || pages.StartsWith("insights", StringComparison.Ordinal);
            string? only = pages.StartsWith("insights:", StringComparison.Ordinal) ? pages["insights:".Length..] : null;
            bool Want(ElexonConsole.Insights.CatalogOperation o) => insights && (only == null || o.Id.Contains(only, StringComparison.OrdinalIgnoreCase) || o.Tag.Contains(only, StringComparison.OrdinalIgnoreCase));
            if (!marks && !insights) { Console.WriteLine("SMOKE FAILED: --pages takes all, marks, insights or insights:<text>"); return 1; }
            bool liveApi = opt.ContainsKey("insights-live");   // manual check only: generated pages fetch from the API; CI never passes it
            if (!liveApi) App.Model.Insights = new ElexonConsole.Insights.OfflineInsightsSource();   // generated pages make no requests in the smoke test (their offline state is drawn)
            if (marks) Task.Run(() => App.Model.PollOnceAsync()).GetAwaiter().GetResult();   // off the UI thread: the toolkit installs a synchronization context
            // favourites held in memory only: the user's favourites.json is neither shown nor changed by the smoke test
            var favs = new ElexonConsole.Data.Favourites(); App.Model.Favs = favs;
            foreach (var k in new[] { "GET /datasets/FUELINST", "GET /datasets/FREQ", ElexonConsole.Data.Favourites.MarksKey("Generation", "Flows and carbon"), "GET /no/such/operation" }) favs.Set(k, true);
            var w = new MainWindow(App.Model);
            try
            {
                // shown so styles and templates apply, but never on the desktop: not maximised, transparent, off screen, not activated, not in the taskbar
                w.WindowState = WindowState.Normal; w.Width = 1100; w.Height = 700;   /* the window's minimum size: smaller makes LineChart's tick clamp throw */ w.ShowActivated = false; w.ShowInTaskbar = false; w.SystemDecorations = SystemDecorations.None;
                w.Opacity = 0; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Position = new PixelPoint(-30000, -30000); w.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }
            catch (Exception e) { Console.WriteLine("note: window not shown (" + e.Message + ")"); }
            if (marks)
            {
                w.SmokeOpenUnit("T_DINO-5");
                w.SmokeUpdateAll();
                Thread.Sleep(25000);   // let the on-demand pages finish their first load, then update them again with data
                w.SmokeUpdateAll(); Thread.Sleep(4000); w.SmokeUpdateAll();
            }
            var problems = App.Model.Od.Errors().Select(e => $"page load '{e.Key}': {e.Error}").Concat(App.Model.Feeds.All.Where(f => f.Error != null).Select(f => $"feed {f.Name}: {f.Error}")).ToList();
            var sizes = new[] { new Size(1100, 700), new Size(1920, 1080), new Size(3840, 2160) };
            foreach (var t in marks ? w.Tabs : Array.Empty<TabPage>())
                for (int i = 0; i < t.Subs.Count; i++)
                {
                    w.SelectTab(t.Title); t.Select(i); t.Update();
                    foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"{t.Title}/{t.Subs[i].Title}@{sz.Width:0}x{sz.Height:0}")); }
                }
            // Insights API: one generated page per spec tag (the tag's operation with the most parameters, so the widest parameter bar is checked), offline
            var sample = ElexonConsole.Insights.ApiCatalog.ByTag().Select(g => g.Ops.OrderByDescending(o => o.Parameters.Count).ThenBy(o => o.Path, StringComparer.Ordinal).First()).Where(Want).ToList();
            foreach (var op in sample)
            {
                var p = w.SmokeShowInsights(op, liveApi ? 30000 : 2000);
                var r = p.Result;
                if (liveApi) Console.WriteLine($"insights-live {op.Id}: {(r == null ? "no result" : $"HTTP {r.HttpStatus} {r.Rows.Count} rows {r.Error}")}{(p.Chart is { } lc ? $" -> chart {lc.Kind} {lc.Value} {(lc.Key != null ? "by " + lc.Key + " " : "")}{lc.Series.Count} series {lc.PointsDrawn} points{(lc.Reason != null ? " (" + lc.Reason + ")" : "")}; {lc.Note}" : "")}");
                else if (r?.Error == null || !r.Error.StartsWith("offline")) problems.Add($"Insights {op.Id}: expected the offline state, got {(r == null ? "no result" : r.Error ?? "data")}");
                foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"Insights/{op.Tag}/{op.Id}@{sz.Width:0}x{sz.Height:0}")); }
            }
            // Insights API with data: every operation with a recorded real response (ElexonConsole.Core.Tests/Fixtures), drawn with its automatic chart, no network
            var fxOps = new List<ElexonConsole.Insights.CatalogOperation>(); int charted = 0; ElexonConsole.Insights.CatalogOperation? helpShot = null;
            var fxDir = opt.TryGetValue("fixtures", out var fd) && fd != "true" ? fd : ElexonConsole.Insights.FixtureInsightsSource.FindDir(AppContext.BaseDirectory);
            if (fxDir == null && insights) problems.Add("Insights fixtures: folder not found (ElexonConsole.Core.Tests/Fixtures next to the build; or pass --fixtures <dir>)");
            else if (fxDir != null && insights)
            {
                var fx = new ElexonConsole.Insights.FixtureInsightsSource(fxDir); var before = App.Model.Insights; App.Model.Insights = fx;
                foreach (var op in fx.Fixtures.Select(f => f.Operation).Distinct().Select(id => ElexonConsole.Insights.ApiCatalog.Find(id)!).Where(Want))
                {
                    var p = w.SmokeRefetchInsights(op, 15000); var r = p.Result; var c = p.Chart; fxOps.Add(op);
                    if (r is not { Ok: true } || r.Source != fx.Name) { problems.Add($"Insights fixture {op.Id}: expected the recorded response, got {r?.Error ?? r?.Source ?? "no result"}"); continue; }
                    var expect = ElexonConsole.Insights.CuratedChart.Build(op, r);   // the curated chart where InsightsViews.json has one, else the automatic chart
                    if (c == null) problems.Add($"Insights fixture {op.Id}: no chart built");
                    else if (c.Kind != expect.Kind) problems.Add($"Insights fixture {op.Id}: chart {c.Kind}, expected {expect.Kind}");
                    else if (c.Kind != ElexonConsole.Insights.AutoChartKind.None && p.DrawnSeries != c.Series.Count + c.Series.Count(x => x.NegTop != null)) problems.Add($"Insights fixture {op.Id}: {p.DrawnSeries} series drawn of {c.Series.Count} (+ one below zero per stacked series with negative values)");
                    else if (c.Kind == ElexonConsole.Insights.AutoChartKind.None && p.NoChartText.Length == 0) problems.Add($"Insights fixture {op.Id}: no chart and no line saying why");
                    if (c is { Kind: not ElexonConsole.Insights.AutoChartKind.None }) charted++;
                    Console.WriteLine($"insights-fixture {op.Id}: {r.Rows.Count} rows -> {(c == null ? "none" : $"{c.Kind} {c.Value} {(c.Key != null ? "by " + c.Key + " " : "")}{c.Series.Count} series {c.PointsDrawn} points{(c.Reason != null ? " (" + c.Reason + ")" : "")}; {c.Note}")}");
                    foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"Insights fixture/{op.Id}@{sz.Width:0}x{sz.Height:0}")); }
                    // the help panel open (the spec's text for the operation, every parameter and column, the page's notes)
                    p.ShowHelp(true); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    if (!p.HelpShown) problems.Add($"Insights fixture {op.Id}: the help panel did not open");
                    foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"Insights fixture/{op.Id}+help@{sz.Width:0}x{sz.Height:0}")); }
                    if (helpShot == null) helpShot = op; else p.ShowHelp(false);
                }
                if (only == null && charted < 10) problems.Add($"Insights fixtures: only {charted} pages drew a chart");
                App.Model.Insights = before;
            }
            // favourites: three of the four keys name a page (the unknown operation is kept but not listed); starring and un-starring a page updates the list
            int favRows = w.SmokeFavouriteRows;
            if (favRows != 3) problems.Add($"Favourites: {favRows} listed, expected 3");
            if (insights)
            {
                var hp = w.SmokeShowInsights(ElexonConsole.Insights.ApiCatalog.Find("GET /health")!, 2000);
                favs.Toggle(hp.Operation.Id); int on = w.SmokeFavouriteRows; bool starred = hp.IsFavourite; favs.Toggle(hp.Operation.Id); int off = w.SmokeFavouriteRows;
                if (on != 4 || off != 3 || !starred) problems.Add($"Favourites: starring /health gave {on} then {off} rows (expected 4 then 3)");
            }
            // API changes page: its starting state, then the comparison of the two small test specs (ElexonConsole.Core.Tests/SpecFixtures); nothing is downloaded
            ElexonConsole.Insights.ApiDiff? changes = null;
            bool wantChanges = insights && (only == null || "api changes".Contains(only, StringComparison.OrdinalIgnoreCase));
            var specDir = fxDir != null ? Path.Combine(Path.GetDirectoryName(fxDir)!, "SpecFixtures") : null;
            if (wantChanges && (specDir == null || !File.Exists(Path.Combine(specDir, "spec-old.json")))) problems.Add("API changes: SpecFixtures folder not found");
            else if (wantChanges)
            {
                ElexonConsole.Insights.ApiCatalogDoc Gen(string f) => ElexonConsole.Insights.SpecCatalogGenerator.Generate(File.ReadAllBytes(Path.Combine(specDir!, f)), "file:" + f, "2026-11-28");
                var cp = w.SmokeShowChanges(null);
                foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"Insights/API changes (not checked)@{sz.Width:0}x{sz.Height:0}")); }
                changes = ElexonConsole.Insights.SpecDiff.Compare(Gen("spec-old.json"), Gen("spec-new.json"));
                cp = w.SmokeShowChanges(changes);
                if (cp.Diff != changes || cp.Busy) problems.Add("API changes: the comparison was not shown");
                foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"Insights/API changes (test specs)@{sz.Width:0}x{sz.Height:0}")); }
                Console.WriteLine("api-changes (test specs): " + changes.Summary);
            }
            if (opt.TryGetValue("shots", out var dir) && dir != "true")
            {
                Directory.CreateDirectory(dir);
                string Safe(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
                int n = 0;
                foreach (var t in marks ? w.Tabs : Array.Empty<TabPage>())
                    for (int i = 0; i < t.Subs.Count; i++, n++)
                        foreach (var sz in sizes) { w.SelectTab(t.Title); t.Select(i); t.Update(); w.LayoutAt(sz); w.SaveShot(sz, Path.Combine(dir, $"{n:00}_{Safe(t.Title)}_{Safe(t.Subs[i].Title)}_{sz.Width:0}x{sz.Height:0}.png")); }
                int k = 0;
                foreach (var op in sample)
                    foreach (var sz in sizes) { w.SmokeShowInsights(op, 0); w.LayoutAt(sz); w.SaveShot(sz, Path.Combine(dir, $"api{k++ / sizes.Length:00}_{Safe(op.Tag)}_{Safe(op.Path)}_{sz.Width:0}x{sz.Height:0}.png")); }
                int q = 0;
                foreach (var op in fxOps)
                    foreach (var sz in sizes) { w.SmokeShowInsights(op, 0); w.LayoutAt(sz); w.SaveShot(sz, Path.Combine(dir, $"fx{q++ / sizes.Length:00}_{Safe(op.Path)}{(op == helpShot ? "_help" : "")}_{sz.Width:0}x{sz.Height:0}.png")); }
                if (changes != null)
                    foreach (var sz in sizes) { w.SmokeShowChanges(changes); w.LayoutAt(sz); w.SaveShot(sz, Path.Combine(dir, $"changes_test_specs_{sz.Width:0}x{sz.Height:0}.png")); }
            }
            if (problems.Count > 0) { Console.WriteLine($"SMOKE FAILED ({problems.Count}): " + string.Join(" | ", problems.Take(25))); return 1; }
            if (marks) Console.WriteLine($"SMOKE OK: {w.PageCount} pages in {w.Tabs.Count} tabs updated with live data, no load errors, layout checked at 1100x700, 1920x1080 and 3840x2160 with no zero-sized or clipped card");
            if (insights) Console.WriteLine($"SMOKE OK: {sample.Count} generated Insights API pages (one per tag, {(liveApi ? "live" : "offline state")}) laid out at the same sizes with no zero-sized or clipped card and no text off the type scale");
            if (insights) Console.WriteLine($"SMOKE OK: {fxOps.Count} generated pages drawn from recorded responses (offline), {charted} with an automatic chart, the same layout and type-scale checks, with the help panel closed and open");
            Console.WriteLine($"SMOKE OK: {favRows} favourites listed (in memory, favourites.json untouched){(insights ? ", starring a page added and removed one" : "")}{(changes != null ? "; API changes page laid out before and after a comparison (test specs, no download)" : "")}");
            return 0;
        }
        catch (Exception e) { Console.WriteLine("SMOKE FAILED: " + e); return 1; }
    }
}
