namespace ElexonConsole.UI;

/// <summary>Plays beep codes one after another on a background task, so the display and the polling loop never wait on
/// the speaker. At most <see cref="Capacity"/> codes wait; when more arrive the oldest waiting code is dropped.
/// Each beep is about 150 ms with 100 ms gaps, a 600 ms pause between the two-beep prefix and the count, and a one second
/// gap between codes. Console.Beep is used where it works; otherwise the BEL character is written.</summary>
public sealed class BeepQueue
{
    public const int Capacity = 12;
    public const int BeepMs = 150, GapMs = 100, PauseMs = 600, BetweenMs = 1000;
    readonly object _gate = new();
    readonly Queue<int> _q = new();
    bool _running;
    readonly IBeepSink _sink;
    public BeepQueue(IBeepSink? sink = null) => _sink = sink ?? new ConsoleBeepSink();
    public int Dropped { get; private set; }
    public int Played { get; private set; }

    /// <summary>Queues a code of 2 beeps, a pause, then <paramref name="count"/> beeps.</summary>
    public void Enqueue(int count)
    {
        lock (_gate)
        {
            while (_q.Count >= Capacity) { _q.Dequeue(); Dropped++; }
            _q.Enqueue(count);
            if (_running) return;
            _running = true;
        }
        _ = Task.Run(Work);
    }

    void Work()
    {
        while (true)
        {
            int count;
            lock (_gate) { if (_q.Count == 0) { _running = false; return; } count = _q.Dequeue(); }
            try
            {
                for (int i = 0; i < 2; i++) { Beep(); Thread.Sleep(GapMs); }
                Thread.Sleep(PauseMs);
                for (int i = 0; i < count; i++) { Beep(); Thread.Sleep(GapMs); }
                Played++;
            }
            catch (Exception e) { Log.Info("beep failed: " + e.Message); }
            Thread.Sleep(BetweenMs);
        }
    }

    void Beep() => _sink.Beep(BeepMs);
}
