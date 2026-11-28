using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ElexonConsole.Gui.Controls;
using ElexonConsole.Insights;
using static ElexonConsole.Gui.W;

namespace ElexonConsole.Gui.Pages;

/// <summary>The "API changes" page of the Insights API group: compares the catalog this build was made from with a newer copy of Elexon's OpenAPI document
/// and lists the operations added and removed and, for the others, the parameters and response columns added, removed or changed. The live document is
/// downloaded only when CHECK FOR API CHANGES is pressed (never on its own); OPEN SPEC FILE compares a local copy instead. The catalog itself is only ever
/// refreshed by a maintainer with the generator (spec/README.md).</summary>
public sealed class ApiChangesPage
{
    readonly Action<CatalogOperation> _open;
    readonly StackPanel _lines = new() { Spacing = 2 };
    readonly TextBlock _status = W.T("", Ty.Caption, Pal.Muted), _summary = W.T("", Ty.Body, Pal.Text, true, true), _error = W.Note();
    readonly Button _check, _file, _save, _copy;
    byte[]? _spec; bool _busy;
    public Control View { get; }
    /// <summary>The last comparison shown (null before any).</summary>
    public ApiDiff? Diff { get; private set; }
    public bool Busy => _busy;

    public ApiChangesPage(Action<CatalogOperation> open)
    {
        _open = open; _error.Foreground = Pal.Red; _error.IsVisible = false;
        var src = ApiCatalog.Source;
        var title = W.T("API changes", Ty.Title, Pal.Accent, true);
        var about = W.Note("Compares this build's catalog of the Elexon Insights API with Elexon's current OpenAPI document: operations added or removed, and parameters and response columns added, removed or changed. Nothing is downloaded until you press CHECK FOR API CHANGES.");
        var cat = W.T($"Catalog: {src.Title} {src.Version} (OpenAPI {src.OpenApi}), retrieved {src.Retrieved}, {ApiCatalog.Operations.Count} operations, sha256 {src.Sha256[..12]}...", Ty.Caption, Pal.Muted);
        ToolTip.SetTip(cat, $"{src.Url}\nsha256 {src.Sha256}");
        _check = Kit.Btn("CHECK FOR API CHANGES", () => _ = CheckAsync(), $"Download {SpecCheck.LiveSpecUrl} (about 1.5 MB) and compare it with the catalog");
        _file = Kit.Btn("OPEN SPEC FILE", () => _ = OpenFileAsync(), "Compare a saved copy of the OpenAPI document instead");
        _save = Kit.Btn("SAVE SPEC", () => _ = SaveAsync(), "Save the downloaded document (for a maintainer: as spec/elexon_spec.json, then run the generator; see spec/README.md)");
        _copy = Kit.Btn("COPY REPORT", () => _ = CopyAsync(), "Copy the list of changes as plain text");
        var how = W.Note("The pages keep using this build's catalog. To refresh it, a maintainer saves the document as spec/elexon_spec.json and runs ElexonConsole.CatalogGen (spec/README.md).");
        var header = Kit.Frame(Kit.Stack((title, 0), (about, 0), (cat, 0), (Kit.Strip(_check, _file, _save, _copy), 0), (_status, 0), (_error, 0), (how, 0)));
        var list = Kit.Card("Changes", Kit.Stack((_summary, 0), (Kit.Scroll(_lines), 1)), "against the catalog in this build");
        View = Kit.Rows((header, 0), (list, 1));
        Paint(); Show(null);
    }

    void Paint() { _check.IsEnabled = !_busy; _file.IsEnabled = !_busy; _save.IsEnabled = !_busy && _spec != null; _copy.IsEnabled = Diff != null; }

    async Task CheckAsync()
    {
        if (_busy) return;
        _busy = true; _error.IsVisible = false; _status.Text = $"downloading {SpecCheck.LiveSpecUrl} ..."; Paint();
        try
        {
            var (bytes, diff) = await Task.Run(async () => { var b = await SpecCheck.DownloadAsync(SpecCheck.LiveSpecUrl, CancellationToken.None); return (b, SpecCheck.Compare(b, SpecCheck.LiveSpecUrl, DateTime.UtcNow)); });
            _spec = bytes; _status.Text = $"downloaded {bytes.Length:N0} bytes at {W.Hms(DateTime.UtcNow)} UK  ·  sha256 {diff.NewSource.Sha256[..12]}..."; Show(diff);
        }
        catch (Exception e) { Fail("could not check: " + e.Message); }
        finally { _busy = false; Paint(); }
    }

    async Task OpenFileAsync()
    {
        var top = TopLevel.GetTopLevel(View); if (top == null || _busy) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Open an OpenAPI document (swagger.json)", AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } } });
        if (files.Count == 0) return;
        _busy = true; _error.IsVisible = false; _status.Text = $"reading {files[0].Name} ..."; Paint();
        try
        {
            byte[] bytes; await using (var s = await files[0].OpenReadAsync()) { using var ms = new MemoryStream(); await s.CopyToAsync(ms); bytes = ms.ToArray(); }
            var name = files[0].Name; var diff = await Task.Run(() => SpecCheck.Compare(bytes, "file:" + name, DateTime.UtcNow));
            _spec = bytes; _status.Text = $"read {name}, {bytes.Length:N0} bytes"; Show(diff);
        }
        catch (Exception e) { Fail($"could not read {files[0].Name} as an OpenAPI document: {e.Message}"); }
        finally { _busy = false; Paint(); }
    }

    async Task SaveAsync()
    {
        var top = TopLevel.GetTopLevel(View); if (top == null || _spec == null) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Save the OpenAPI document", SuggestedFileName = "elexon_spec.json", DefaultExtension = "json", FileTypeChoices = new[] { new FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } } });
        if (file == null) return;
        await using var s = await file.OpenWriteAsync(); s.SetLength(0); await s.WriteAsync(_spec);
        _status.Text = $"saved {file.Name}";
    }

    async Task CopyAsync()
    {
        var top = TopLevel.GetTopLevel(View); if (top?.Clipboard == null || Diff == null) return;
        await top.Clipboard.SetTextAsync(Diff.ToText()); _status.Text = "report copied";
    }

    void Fail(string msg) { _error.Text = msg; _error.IsVisible = true; _status.Text = ""; }

    /// <summary>Shows a comparison (null: the starting state). Public for the smoke, which shows the diff of two small test specs.</summary>
    public void Show(ApiDiff? d)
    {
        Diff = d; _lines.Children.Clear(); Paint();
        if (d == null) { _summary.Text = "Not checked yet."; _lines.Children.Add(W.Note("Press CHECK FOR API CHANGES to download Elexon's current OpenAPI document and compare it, or OPEN SPEC FILE to compare a saved copy.")); return; }
        _summary.Text = d.Summary;
        void Section(string text) { var t = W.T(text, Ty.Header, Pal.Accent, true); t.Margin = new Thickness(0, 8, 0, 2); _lines.Children.Add(t); }
        void Op(string sign, CatalogOperation op, IBrush brush, bool link)
        {
            var id = W.T($"{sign} {op.Id}", Ty.Mono, brush, true); id.FontFamily = Pal.MonoFont;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { id, W.T($"{op.Tag}  ·  {op.Summary}", Ty.Caption, Pal.Muted) } };
            if (link && ApiCatalog.Find(op.Id) is { } mine)
            {
                var b = new Border { Child = row, Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent, Padding = new Thickness(0, 1) };
                ToolTip.SetTip(b, "Open this endpoint's page (as this build's catalog has it)"); b.PointerPressed += (_, _) => _open(mine);
                _lines.Children.Add(b);
            }
            else _lines.Children.Add(row);
        }
        if (d.Added.Count > 0) { Section($"ADDED  ({d.Added.Count})"); foreach (var o in d.Added) Op("+", o, Pal.Green, false); }
        if (d.Removed.Count > 0) { Section($"REMOVED  ({d.Removed.Count})"); foreach (var o in d.Removed) Op("-", o, Pal.Orange, true); }
        if (d.Changed.Count > 0)
        {
            Section($"CHANGED  ({d.Changed.Count})");
            foreach (var c in d.Changed.OrderByDescending(c => c.Structural))
            {
                Op("*", c.New, Pal.Text, true);
                foreach (var ch in c.Changes)
                {
                    var t = W.T("      " + SpecDiff.Line(ch), Ty.Caption, ch.Kind == ChangeKind.Added ? Pal.Green : ch.Kind == ChangeKind.Removed ? Pal.Orange : Pal.Muted, false, true); t.FontFamily = Pal.MonoFont;
                    _lines.Children.Add(t);
                }
            }
        }
        if (d.Same) _lines.Children.Add(W.Note("The catalog matches: every page in this build describes the API as Elexon publishes it now."));
    }
}
