namespace ElexonConsole.UI;

/// <summary>Where beeps go. The console and the desktop app each supply one; the beep queue and alert engine only use this.</summary>
public interface IBeepSink
{
    /// <summary>Sounds one beep of about this many milliseconds and returns when it has finished (it runs on the beep worker, never the UI thread).</summary>
    void Beep(int milliseconds);
    /// <summary>A single generic alert bell.</summary>
    void Bell();
}

/// <summary>Console.Beep on Windows, the BEL character elsewhere or when Console.Beep fails.</summary>
public sealed class ConsoleBeepSink : IBeepSink
{
    const int Hz = 880;
    bool _consoleBeepWorks = true;

    public void Beep(int milliseconds)
    {
        if (_consoleBeepWorks && OperatingSystem.IsWindows())
        {
            try { Console.Beep(Hz, milliseconds); return; }
            catch (Exception) { _consoleBeepWorks = false; }   // no sound device: fall back to BEL
        }
        try { Console.Write('\a'); } catch (IOException) { }
        Thread.Sleep(milliseconds);
    }

    public void Bell() { try { Console.Write('\a'); } catch (IOException) { } }
}
