using Avalonia;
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
    /// With --shots &lt;dir&gt; it also renders every page of every tab at each size to PNG files.</summary>
    static int Smoke(AppBuilder builder, IReadOnlyDictionary<string, string> opt)
    {
        try
        {
            builder.SetupWithoutStarting();
            bool liveApi = opt.ContainsKey("insights-live");   // manual check only: generated pages fetch from the API; CI never passes it
            if (!liveApi) App.Model.Insights = new ElexonConsole.Insights.OfflineInsightsSource();   // generated pages make no requests in the smoke test (their offline state is drawn)
            Task.Run(() => App.Model.PollOnceAsync()).GetAwaiter().GetResult();   // off the UI thread: the toolkit installs a synchronization context
            var w = new MainWindow(App.Model);
            try { w.ShowActivated = false; w.Position = new PixelPoint(-30000, -30000); w.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); } catch (Exception e) { Console.WriteLine("note: window not shown (" + e.Message + ")"); }
            w.SmokeOpenUnit("T_DINO-5");
            w.SmokeUpdateAll();
            Thread.Sleep(25000);   // let the on-demand pages finish their first load, then update them again with data
            w.SmokeUpdateAll(); Thread.Sleep(4000); w.SmokeUpdateAll();
            var problems = App.Model.Od.Errors().Select(e => $"page load '{e.Key}': {e.Error}").Concat(App.Model.Feeds.All.Where(f => f.Error != null).Select(f => $"feed {f.Name}: {f.Error}")).ToList();
            var sizes = new[] { new Size(1100, 700), new Size(1920, 1080), new Size(3840, 2160) };
            foreach (var t in w.Tabs)
                for (int i = 0; i < t.Subs.Count; i++)
                {
                    w.SelectTab(t.Title); t.Select(i); t.Update();
                    foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"{t.Title}/{t.Subs[i].Title}@{sz.Width:0}x{sz.Height:0}")); }
                }
            // Insights API: one generated page per spec tag (the tag's operation with the most parameters, so the widest parameter bar is checked), offline
            var sample = ElexonConsole.Insights.ApiCatalog.ByTag().Select(g => g.Ops.OrderByDescending(o => o.Parameters.Count).ThenBy(o => o.Path, StringComparer.Ordinal).First()).ToList();
            foreach (var op in sample)
            {
                var p = w.SmokeShowInsights(op, liveApi ? 30000 : 2000);
                var r = p.Result;
                if (liveApi) Console.WriteLine($"insights-live {op.Id}: {(r == null ? "no result" : $"HTTP {r.HttpStatus} {r.Rows.Count} rows {r.Error}")}");
                else if (r?.Error == null || !r.Error.StartsWith("offline")) problems.Add($"Insights {op.Id}: expected the offline state, got {(r == null ? "no result" : r.Error ?? "data")}");
                foreach (var sz in sizes) { w.LayoutAt(sz); problems.AddRange(w.CheckLayout($"Insights/{op.Tag}/{op.Id}@{sz.Width:0}x{sz.Height:0}")); }
            }
            if (opt.TryGetValue("shots", out var dir) && dir != "true")
            {
                Directory.CreateDirectory(dir);
                string Safe(string s) => new(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
                int n = 0;
                foreach (var t in w.Tabs)
                    for (int i = 0; i < t.Subs.Count; i++, n++)
                        foreach (var sz in sizes) { w.SelectTab(t.Title); t.Select(i); t.Update(); w.LayoutAt(sz); w.SaveShot(sz, Path.Combine(dir, $"{n:00}_{Safe(t.Title)}_{Safe(t.Subs[i].Title)}_{sz.Width:0}x{sz.Height:0}.png")); }
                int k = 0;
                foreach (var op in sample)
                    foreach (var sz in sizes) { w.SmokeShowInsights(op, 0); w.LayoutAt(sz); w.SaveShot(sz, Path.Combine(dir, $"api{k++ / sizes.Length:00}_{Safe(op.Tag)}_{Safe(op.Path)}_{sz.Width:0}x{sz.Height:0}.png")); }
            }
            if (problems.Count > 0) { Console.WriteLine($"SMOKE FAILED ({problems.Count}): " + string.Join(" | ", problems.Take(25))); return 1; }
            Console.WriteLine($"SMOKE OK: {w.PageCount} pages in {w.Tabs.Count} tabs updated with live data, no load errors, layout checked at 1100x700, 1920x1080 and 3840x2160 with no zero-sized or clipped card");
            Console.WriteLine($"SMOKE OK: {sample.Count} generated Insights API pages (one per tag, {(liveApi ? "live" : "offline state")}) laid out at the same sizes with no zero-sized or clipped card and no text off the type scale");
            return 0;
        }
        catch (Exception e) { Console.WriteLine("SMOKE FAILED: " + e); return 1; }
    }
}
