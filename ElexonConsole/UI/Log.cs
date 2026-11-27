using System.Diagnostics;

namespace ElexonConsole.UI;

/// <summary>Timestamped diagnostic log (ElexonConsole.log in the data folder). Every line is flushed immediately so a
/// hang can be diagnosed from the file. Never throws.</summary>
public static class Log
{
    static readonly object Gate = new();
    static StreamWriter? _w;
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static string? Path { get; private set; }

    public static void Init(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            Path = System.IO.Path.Combine(dir, "ElexonConsole.log");
            if (File.Exists(Path) && new FileInfo(Path).Length > 5_000_000) File.Delete(Path);
            _w = new StreamWriter(new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            Info($"---- start pid {Environment.ProcessId} args: {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
        }
        catch (Exception) { _w = null; }
    }

    public static void Info(string msg)
    {
        try
        {
            lock (Gate)
                _w?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} +{Clock.ElapsedMilliseconds,6}ms [T{Environment.CurrentManagedThreadId,2}] {msg}");
        }
        catch (Exception) { }
    }
}
