using ElexonConsole.Insights;

// Regenerates ElexonConsole.Core/Insights/ApiCatalog.json from spec/elexon_spec.json (see spec/README.md).
//   dotnet run --project ElexonConsole.CatalogGen -- [--spec <file>] [--out <file>] [--source-url <url>] [--retrieved <yyyy-MM-dd>] [--check]
// Without --source-url / --retrieved the values already in the catalog are kept. --check writes nothing and exits 1 if the catalog is out of date.
// --diff writes nothing and prints the operations, parameters and columns a regeneration would add, remove or change.
var opt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
for (int i = 0; i < args.Length; i++)
    if (args[i].StartsWith("--")) opt[args[i][2..]] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";

string repo = FindRepo();
string spec = opt.GetValueOrDefault("spec") ?? Path.Combine(repo, "spec", "elexon_spec.json");
string outFile = opt.GetValueOrDefault("out") ?? Path.Combine(repo, "ElexonConsole.Core", "Insights", "ApiCatalog.json");
if (!File.Exists(spec)) { Console.Error.WriteLine($"spec not found: {spec} (download it as spec/README.md says)"); return 2; }

CatalogSource? old = null;
if (File.Exists(outFile)) try { old = ApiCatalog.Parse(File.ReadAllText(outFile)).Source; } catch (Exception e) { Console.Error.WriteLine("note: existing catalog unreadable: " + e.Message); }
string url = opt.GetValueOrDefault("source-url") ?? old?.Url ?? "https://data.elexon.co.uk/swagger/v1/swagger.json";
string retrieved = opt.GetValueOrDefault("retrieved") ?? old?.Retrieved ?? DateTime.UtcNow.ToString("yyyy-MM-dd");

var doc = SpecCatalogGenerator.Generate(File.ReadAllBytes(spec), url, retrieved);
string text = ApiCatalog.Serialize(doc);
string current = File.Exists(outFile) ? File.ReadAllText(outFile).Replace("\r\n", "\n") : "";
if (opt.ContainsKey("diff"))   // what a regeneration would change, as the app's "API changes" page shows it; writes nothing
{
    if (current.Length == 0) { Console.Error.WriteLine($"no catalog to compare with: {outFile}"); return 2; }
    Console.Write(SpecDiff.Compare(ApiCatalog.Parse(current), doc).ToText());
    return 0;
}
if (opt.ContainsKey("check"))
{
    bool same = current == text;
    Console.WriteLine(same ? $"catalog up to date: {doc.OperationCount} operations" : $"catalog OUT OF DATE: regenerate {outFile}");
    return same ? 0 : 1;
}
File.WriteAllText(outFile, text);
Console.WriteLine($"wrote {outFile}: {doc.OperationCount} operations in {doc.Operations.Select(o => o.Tag).Distinct().Count()} tags, spec sha256 {doc.Source.Sha256}");
return 0;

static string FindRepo()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        if (File.Exists(Path.Combine(d.FullName, "ElexonConsole.slnx"))) return d.FullName;
    return Directory.GetCurrentDirectory();
}
