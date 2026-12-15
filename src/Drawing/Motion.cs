using System.Diagnostics;
using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>
/// Decides when the liquid needs a new frame: about 60 a second while something swings, 15 a second for the resting waves,
/// and none at all while the screen is off.
/// </summary>
static unsafe class Motion
{
    public const nint RestTimer = 2;
    const int RestGap = 66;        // milliseconds
    const long FrameGap = 160_000; // 16 ms in 100 ns steps

    static bool _awake, _screenOff;
    static long _last;
    static nint _timer;

    /// <summary>Whether animations are turned off in Windows. The waves then hold still at rest.</summary>
    public static bool Still { get; private set; }

    /// <summary>Whether drops should fall. Nobody would see one while the screen is off.</summary>
    public static bool Drops => !Still && !_screenOff;

#if DEBUG
    /// <summary>When set, a line is added for every frame.</summary>
    public static List<string>? Log;
#endif

    /// <summary>Starts the resting waves and asks Windows to say when the screen turns off.</summary>
    public static void Start()
    {
        _timer = CreateWaitableTimerEx(0, 0, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        var display = GUID_CONSOLE_DISPLAY_STATE;
        RegisterPowerSettingNotification(App.Window, &display, 0);
        _last = Stopwatch.GetTimestamp();
        ReadWindowsSetting();
    }

    /// <summary>Looks up whether Windows should show animations.</summary>
    public static void ReadWindowsSetting()
    {
        int on = 1;
        SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, &on, 0);
        Still = on == 0;
        SetRestTimer();
    }

    /// <summary>Stops the waves while the screen is off.</summary>
    public static void ScreenChanged(bool off)
    {
        _screenOff = off;
        SetRestTimer();
    }

    static void SetRestTimer()
    {
        if (Still || _screenOff) KillTimer(App.Window, RestTimer);
        else SetTimer(App.Window, RestTimer, RestGap, 0);
    }

    /// <summary>Starts drawing at full speed. Call it when a tracker moved or a drop falls.</summary>
    public static void Wake()
    {
        if (_awake || _timer == 0) return;
        // after a pause, the first frame should not try to catch up with all the time that passed
        if (Stopwatch.GetElapsedTime(_last).TotalSeconds > .1) _last = Stopwatch.GetTimestamp() - Stopwatch.Frequency / 60;
        _awake = true;
        Arm();
    }

    static void Arm()
    {
        long due = -FrameGap; // negative means from now
        SetWaitableTimer(_timer, &due, 0, 0, 0, 0);
    }

    /// <summary>Sleeps until there is a message to handle, drawing frames on time while the liquid swings.</summary>
    public static void Wait()
    {
        if (!_awake)
        {
            WaitMessage();
            return;
        }
        nint timer = _timer;
        if (MsgWaitForMultipleObjectsEx(1, &timer, INFINITE, QS_ALLINPUT, MWMO_INPUTAVAILABLE) == WAIT_OBJECT_0) NextFrame();
    }

    /// <summary>Call after each message, so that a flood of mouse messages cannot hold frames back.</summary>
    public static void Keep()
    {
        if (_awake && Stopwatch.GetElapsedTime(_last).Ticks >= FrameGap) NextFrame();
    }

    /// <summary>The slow timer's frame. It also keeps things moving while a menu or a Windows dialog runs its own message loop.</summary>
    public static void Rest()
    {
        if (Stopwatch.GetElapsedTime(_last).TotalMilliseconds > RestGap / 2) Frame();
    }

    static void NextFrame()
    {
        Frame();
        if (_awake) Arm();
    }

    static void Frame()
    {
        long now = Stopwatch.GetTimestamp();
        float dt = Math.Clamp((float)Stopwatch.GetElapsedTime(_last, now).TotalSeconds, .001f, .1f);
        _last = now;
        bool busy = false;
        foreach (var t in App.Trackers) busy |= t.Flow(dt);
#if DEBUG
        if (App.Trackers.Count > 0) Log?.Add($"{now * 1000 / Stopwatch.Frequency} {dt * 1000:0} {App.Trackers[0].Lean}");
#endif
        _awake = busy;
    }
}
