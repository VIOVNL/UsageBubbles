#if DEBUG
using System.Diagnostics;
using System.Text;

namespace UsageBubbles;

/// <summary>Drags the first sample tracker with a pretend mouse. The real one is never touched.</summary>
static class FakeDrag
{
    const int Distance = 600; // pixels
    const double Seconds = .4;

    static long _x = long.MinValue;

    /// <summary>Where the pretend mouse is, or null when there is none.</summary>
    public static POINT? At => _x == long.MinValue ? null : new POINT { X = (int)_x };

    /// <summary>Drags to the right with a mouse that reports this many times a second, waits for the liquid to rest and quits.</summary>
    public static void Start(int rate) => new Thread(() =>
    {
        Thread.Sleep(1500);
        nint h = App.Trackers[0].Hwnd;
        _x = 0;
        Native.PostMessage(h, Native.WM_LBUTTONDOWN, 1, 0);
        Thread.Sleep(100);
        var clock = Stopwatch.StartNew();
        for (int i = 1; clock.Elapsed.TotalSeconds < Seconds + .02; i++)
        {
            double u = Math.Min(1, clock.Elapsed.TotalSeconds / Seconds);
            _x = (long)(Distance * u * u * u * (10 - 15 * u + 6 * u * u)); // speeds up and slows down like a hand
            Native.PostMessage(h, Native.WM_MOUSEMOVE, 1, 0);
            while (clock.Elapsed.TotalSeconds < (double)i / rate) Thread.SpinWait(50);
        }
        Native.PostMessage(h, Native.WM_LBUTTONUP, 0, 0);
        Thread.Sleep(2500);
        Native.PostMessage(App.Window, Native.WM_QUIT, 0, 0);
    }) { IsBackground = true }.Start();
}

/// <summary>Raises and resets the first sample account's usage step by step and logs what its circle shows.</summary>
static class FakeUse
{
    /// <summary>Plays the steps, writes the log and quits.</summary>
    public static void Start(string path) => new Thread(() =>
    {
        var tracker = App.Trackers[0];
        var source = (DemoSource)tracker.Source;
        var log = new StringBuilder();

        Thread.Sleep(1500);
        Use(42.1, 84, "week +0.1", 2500);
        Use(42.1, 85, "5-hour +1", 2500);
        Use(42.2, 85, "two quick rises, first", 150);
        Use(43, 85, "two quick rises, second", 2500);
        Use(43, 100, "5-hour full", 2500);
        Use(43.5, 100, "week rises", 100);
        Use(0, 0, "both reset while a drop falls", 2500);
        Use(.1, 0, "first tenth", 2500);
        File.WriteAllText(path, log.ToString());
        Native.PostMessage(App.Window, Native.WM_QUIT, 0, 0);

        void Use(double week, double five, string what, int watch)
        {
            log.AppendLine($"{what}: {week}/{five}");
            var r = source.Now;
            source.Now = r with
            {
                Week = r.Week!.Value with { Percent = Math.Ceiling(week), Exact = week },
                Five = r.Five!.Value with { Percent = Math.Ceiling(five), Exact = five }
            };
            Poller.CheckNow();

            string before = "";
            for (int ms = 0; ms < watch; ms += 20)
            {
                string state = tracker.State;
                if (state != before) log.AppendLine($"  {ms,5} ms  {state}");
                before = state;
                Thread.Sleep(20);
            }
        }
    }) { IsBackground = true }.Start();
}
#endif
