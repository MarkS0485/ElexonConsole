using ElexonConsole.UI.Screens;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace ElexonConsole.UI;

/// <summary>Screen 1: the main live dashboard (frequency dial, generation mix, balancing, ticker, notices).</summary>
public sealed class DashboardScreen : IScreen
{
    readonly Panels _panels;
    public DashboardScreen(Feeds feeds) => _panels = new Panels(feeds);

    public string Title => "Dashboard";
    public bool Capturing => false;
    public bool InDetail => false;
    public IEnumerable<Feed> Feeds => Array.Empty<Feed>();
    public void Key(ConsoleKeyInfo k) { }
    public Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;

    public IRenderable Render(int w, int h)
    {
        // Uses all the room it is given: taller dials and charts, more ticker rows, more warnings.
        int topH = h * 16 / 46 - 2, midH = h * 12 / 46 - 2, botH = h * 18 / 46 - 2;
        int bottomRows = Math.Max(3, botH - 5);
        var root = new Layout("root");
        root.SplitRows(
            new Layout("top").Ratio(16).SplitColumns(
                new Layout("freq", _panels.Frequency(w * 5 / 11 - 6, topH)).Ratio(5),
                new Layout("gen", _panels.Generation(w * 6 / 11 - 6, topH)).Ratio(6)),
            new Layout("mid").Ratio(12).SplitColumns(
                new Layout("bal", _panels.Balancing(w * 3 / 7 - 6, midH)).Ratio(3),
                new Layout("cur", _panels.Curtailment(w * 2 / 7 - 6, midH)).Ratio(2),
                new Layout("dem", _panels.DemandPrice(w * 2 / 7 - 6, midH)).Ratio(2)),
            new Layout("bottom").Ratio(18).SplitColumns(
                new Layout("tick", _panels.Ticker(bottomRows)).Ratio(6),
                new Layout("mar", _panels.Margin(w * 3 / 12 - 6, Math.Max(1, bottomRows / 4))).Ratio(3),
                new Layout("ine", _panels.Inertia(w * 3 / 12 - 6, botH)).Ratio(3)));
        return root;
    }
}
