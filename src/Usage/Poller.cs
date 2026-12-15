namespace UsageBubbles;

/// <summary>Checks every account on one background thread and tells the window thread only when something looks different.</summary>
static class Poller
{
    const int StackSize = 256 * 1024;

    /// <summary>Garbage allowed to pile up before it is collected, in bytes.</summary>
    const long MaxGarbage = 512 * 1024;

    static readonly AutoResetEvent Wake = new(false);
    static volatile TrackerWindow[] _trackers = [];

    /// <summary>Starts the background thread.</summary>
    public static void Start() =>
        new Thread(Run, StackSize) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Usage" }.Start();

    /// <summary>Says which trackers to check from now on.</summary>
    public static void SetTrackers(IEnumerable<TrackerWindow> trackers)
    {
        _trackers = [.. trackers];
        Wake.Set();
    }

    /// <summary>Checks now instead of at the next interval.</summary>
    public static void CheckNow() => Wake.Set();

    static void Run()
    {
        long collectedAt = 0;
        TrackerWindow[] before = [];
        while (true)
        {
            var trackers = _trackers;
            foreach (var removed in before.Except(trackers)) removed.Source.Dispose();
            before = trackers;

            foreach (var t in trackers)
            {
                if (t.Closed) continue;
                t.Source.Tick(DateTimeOffset.UtcNow);
                var look = t.Source.Current.Look(DateTimeOffset.UtcNow);
                if (look == t.LastLook) continue;
                t.LastLook = look;
                Native.PostMessage(App.Window, App.UsageChanged, t.Hwnd, 0);
            }

            // .NET would let garbage pile up to the size of the CPU cache; a collection this small takes well under a millisecond
            if (GC.GetTotalAllocatedBytes() - collectedAt > MaxGarbage)
            {
                GC.Collect();
                collectedAt = GC.GetTotalAllocatedBytes();
            }
            Wake.WaitOne(App.Settings.UpdateSeconds * 1000);
        }
    }
}
