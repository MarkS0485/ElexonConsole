using System.Text.Json;

namespace ElexonConsole.Data;

/// <summary>The user's starred pages, kept in favourites.json in the data folder (next to alerts.json). Each entry is a page key: an Insights API operation id
/// ("GET /datasets/FUELINST") or a Mark's View page ("marks:Generation/Flows and carbon", see <see cref="MarksKey"/>). Order is the order they were starred.
/// A missing file is an empty list; an unreadable one is also read as empty, copied aside to favourites.json.bad (so nothing is lost) and reported in
/// <see cref="LoadProblem"/>. Entries for pages that no longer exist are kept in the file and simply not shown.</summary>
public sealed class Favourites
{
    public const string FileName = "favourites.json", MarksPrefix = "marks:";
    readonly List<string> _keys = new(); readonly string? _dir;
    readonly object _gate = new();

    sealed record FileDoc(int Version, List<string> Pages);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>A list held in memory only (nothing is written).</summary>
    public Favourites() { }
    Favourites(string dir) { _dir = dir; }

    /// <summary>Why the file could not be read (null when it was read or did not exist).</summary>
    public string? LoadProblem { get; private set; }
    /// <summary>Why the last save failed (null when it worked).</summary>
    public string? SaveProblem { get; private set; }
    /// <summary>Raised after a change (on the thread that made it).</summary>
    public event Action? Changed;

    public string Path => System.IO.Path.Combine(_dir ?? "", FileName);

    public IReadOnlyList<string> Keys { get { lock (_gate) return _keys.ToList(); } }
    public bool Contains(string key) { lock (_gate) return _keys.Contains(key); }

    /// <summary>The key of a Mark's View page: its tab and section titles.</summary>
    public static string MarksKey(string tab, string page) => tab == page ? $"{MarksPrefix}{tab}" : $"{MarksPrefix}{tab}/{page}";
    public static bool IsMarks(string key) => key.StartsWith(MarksPrefix, StringComparison.Ordinal);

    public static Favourites Load(string dataDir)
    {
        var f = new Favourites(dataDir);
        var path = f.Path;
        if (!File.Exists(path)) return f;
        try
        {
            var doc = JsonSerializer.Deserialize<FileDoc>(File.ReadAllText(path), Json) ?? throw new JsonException("the file is empty");
            foreach (var k in doc.Pages ?? new List<string>()) if (!string.IsNullOrWhiteSpace(k) && !f._keys.Contains(k)) f._keys.Add(k);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            f._keys.Clear(); f.LoadProblem = $"{FileName} could not be read ({e.Message}); starting with no favourites";
            try { File.Copy(path, path + ".bad", overwrite: true); f.LoadProblem += $"; the old file was copied to {FileName}.bad"; } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
        }
        return f;
    }

    /// <summary>Stars or un-stars a page and saves at once. Returns whether it is now a favourite.</summary>
    public bool Toggle(string key)
    {
        bool on;
        lock (_gate) { on = !_keys.Remove(key); if (on) _keys.Add(key); }
        Save(); Changed?.Invoke(); return on;
    }

    public void Set(string key, bool on) { if (Contains(key) != on) Toggle(key); }

    /// <summary>Writes favourites.json (to a temporary file first, then moved into place). Returns false and sets <see cref="SaveProblem"/> on failure.</summary>
    public bool Save()
    {
        if (_dir == null) return true;
        try
        {
            Directory.CreateDirectory(_dir);
            var tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new FileDoc(1, Keys.ToList()), Json));
            File.Move(tmp, Path, overwrite: true);
            SaveProblem = null; return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveProblem = $"{FileName} could not be saved: {e.Message}"; return false; }
    }
}
