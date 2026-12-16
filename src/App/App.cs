using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>Starts the app, runs its message loop and keeps the list of trackers.</summary>
static unsafe class App
{
    public const string Title = "Usage Bubbles";

    /// <summary>Posted to the hidden window when a tracker, given by its window handle, has a new reading to show.</summary>
    public const uint UsageChanged = WM_APP + 1;

    const nint SaveTimer = 1;
    const string HostClass = "UsageBubblesHost";

    public static Settings Settings = null!;

    /// <summary>All trackers. Those in a group stand in left-to-right order.</summary>
    public static readonly List<TrackerWindow> Trackers = [];

    /// <summary>A hidden window that receives timers and messages meant for the whole app.</summary>
    public static nint Window;

    public static nint Instance;

    /// <summary>Whether the dark theme is in use.</summary>
    public static bool Dark;

    /// <summary>Started with --demo: sample numbers, and nothing is saved.</summary>
    public static bool Demo;

    [STAThread]
    static int Main(string[] args)
    {
        Instance = GetModuleHandle(0);
        Renderer.Start();
#if DEBUG
        if (Testing.Run(args) is { } result) return result;
#endif
        Demo = args.Contains("--demo");
        using var once = new Mutex(true, Demo ? "UsageBubblesDemo" : "UsageBubbles", out bool first);
        if (!first) return 0;

        Settings = Demo ? new Settings() : Settings.Load();
        if (!Demo) Startup.FollowMove();
        Register(HostClass, &Proc);
        // a normal hidden window, because theme and display changes are not sent to message-only windows
        Window = CreateWindowEx(WS_EX_TOOLWINDOW, HostClass, Title, WS_POPUP, 0, 0, 0, 0, 0, 0, Instance, 0);
        Tip.Create();
        ApplyTheme();
        Motion.Start();

        AddTrackers();
        ArrangeAll();
        foreach (var t in Trackers) t.Show();
        Poller.SetTrackers(Trackers);
        Poller.Start();
#if DEBUG
        Testing.Started(args);
#endif
        RunMessages();
#if DEBUG
        Testing.Stopped(args);
#endif
        Save();
        return 0;
    }

    /// <summary>Handles messages until the app is told to quit, drawing frames in between.</summary>
    static void RunMessages()
    {
        MSG m;
        while (true)
        {
            if (PeekMessage(&m, 0, 0, 0, PM_REMOVE) == 0)
            {
                Motion.Wait();
                continue;
            }
            if (m.Message == WM_QUIT) return;
            if (!Dialog.Handle(&m))
            {
                TranslateMessage(&m);
                DispatchMessage(&m);
            }
            Motion.Keep();
        }
    }

    /// <summary>Tells Windows about a kind of window and the function that receives its messages.</summary>
    public static void Register(string name, delegate* unmanaged<nint, uint, nint, nint, nint> proc)
    {
        fixed (char* n = name)
        {
            var c = new WNDCLASSEX
            {
                Size = (uint)sizeof(WNDCLASSEX), Proc = proc, Instance = Instance, Cursor = LoadCursor(0, IDC_ARROW), Name = n
            };
            RegisterClassEx(&c);
        }
    }

    /// <summary>Receives the messages of the hidden window.</summary>
    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint msg, nint w, nint l)
    {
        switch (msg)
        {
            case UsageChanged:
                TrackerWindow.From(w)?.UsageChanged();
                return 0;
            case WM_TIMER:
                if (w == Motion.RestTimer) Motion.Rest();
                else Save();
                return 0;
            case WM_POWERBROADCAST:
                // the only setting asked for is the display's; its value follows a 16-byte id and a 4-byte length
                if (w == PBT_POWERSETTINGCHANGE) Motion.ScreenChanged(((int*)l)[5] == 0);
                return 1;
            case WM_SETTINGCHANGE:
                Motion.ReadWindowsSetting();
                if (Settings.Theme == ThemeChoice.MatchWindows && WindowsIsDark() != Dark) ThemeChanged();
                return 0;
            case WM_DISPLAYCHANGE:
                ArrangeAll();
                return 0;
        }
        return DefWindowProc(h, msg, w, l);
    }

    // ---- settings

    static bool WindowsIsDark()
    {
        const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        return Registry.GetValue(key, "AppsUseLightTheme", 1) is 0;
    }

    static void ApplyTheme()
    {
        Dark = Settings.Theme switch { ThemeChoice.Dark => true, ThemeChoice.Light => false, _ => WindowsIsDark() };
        SetMenuTheme(Dark);
        Tip.SetTheme(Dark);
    }

    /// <summary>Applies another theme everywhere.</summary>
    public static void ThemeChanged()
    {
        ApplyTheme();
        Dialog.ThemeChanged();
        LooksChanged();
    }

    /// <summary>Redraws the trackers after a setting about how they look has changed, and saves it.</summary>
    public static void LooksChanged()
    {
        foreach (var t in Trackers) t.Paint();
        SaveSoon();
    }

    /// <summary>Waits a moment so that dragging or scrolling writes the file once.</summary>
    public static void SaveSoon() => SetTimer(Window, SaveTimer, 1000, 0);

    static void Save()
    {
        KillTimer(Window, SaveTimer);
        if (!Demo) Settings.Save();
    }

    // ---- trackers

    static void AddTrackers()
    {
        if (Demo)
        {
            AddSamples();
            return;
        }
        if (Settings.Trackers.Count == 0) AddFoundAccounts();
        foreach (var t in Settings.Trackers) Trackers.Add(new(t, Source.For(t)));
    }

    /// <summary>Puts every tracker and group where the settings say, as far as that is on a screen.</summary>
    static void ArrangeAll()
    {
        foreach (var lone in Trackers.Where(t => t.Config.Group != 0 && t.Members.Count == 1)) lone.Config.Group = 0;
        foreach (var t in Trackers)
            if (t.Members is var m && m[0] == t) TrackerWindow.Arrange(m);
    }

    /// <summary>On the first start, adds a tracker for each account that is signed in on this PC.</summary>
    static void AddFoundAccounts()
    {
        var trackers = Settings.Trackers;
        foreach (var p in Enum.GetValues<Provider>())
        {
            var found = Accounts.Folders(p);
            if (found.Count == 0 && Accounts.Program(p) != null) found.Add(null);
            if (p == Provider.OpenCode && trackers.Count > 0) break; // most people use it without a Go plan, so it is only added when it is the only one
            foreach (var f in found) trackers.Add(new() { Provider = p, Folder = f, Name = FolderName(p, f) });
        }
        if (trackers.Count == 0) trackers.Add(new() { Provider = Provider.Claude, Name = "Claude" });
        for (int i = 0; i < trackers.Count; i++)
        {
            trackers[i].X = OnScreen(60 + i * 84);
            trackers[i].Y = OnScreen(60);
        }
    }

    static int OnScreen(int v) => (int)(v * GetDpiForSystem() / 96);

    /// <summary>A first name for an account, made from its folder: ".claude-work" becomes "Account work".</summary>
    public static string FolderName(Provider p, string? folder)
    {
        if (folder == null) return p.ToString();
        string name = Path.GetFileName(folder.TrimEnd('\\', '/')).TrimStart('.'), prefix = p + "-";
        return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? "Account " + name[prefix.Length..] : name;
    }

    /// <summary>Adds a tracker below another one.</summary>
    public static void Add(Provider p, string? folder, TrackerWindow beside)
    {
        var config = new TrackerConfig
        {
            Provider = p, Folder = folder, Name = FolderName(p, folder), Size = beside.Config.Size,
            X = beside.Config.X, Y = beside.Config.Y + beside.Pixels + 24
        };
        Settings.Trackers.Add(config);
        var t = new TrackerWindow(config, Source.For(config));
        Trackers.Add(t);
        TrackerWindow.Arrange([t]);
        t.Show();
        Poller.SetTrackers(Trackers);
        SaveSoon();
    }

    /// <summary>Adds a tracker for an account that is not signed in on this PC yet, and starts the sign-in.</summary>
    public static void AddAndSignIn(Provider p, TrackerWindow beside)
    {
        if (Accounts.Program(p) == null)
        {
            NotInstalled(p);
            return;
        }
        string folder = Accounts.NewFolder(p);
        Add(p, folder, beside);
        Accounts.SignIn(p, folder);
    }

    /// <summary>Opens the provider's sign-in for a tracker's account.</summary>
    public static void SignIn(TrackerWindow t)
    {
        if (!Accounts.SignIn(t.Config.Provider, t.Config.Folder)) NotInstalled(t.Config.Provider);
    }

    static void NotInstalled(Provider p) =>
        MessageBox(Window, $"{ProgramName(p)} isn't installed on this PC. Install it, then try again.", Title, MB_ICONINFORMATION);

    static string ProgramName(Provider p) => p == Provider.Claude ? "Claude Code" : p.ToString();

    /// <summary>Takes a tracker away. The account itself is left alone.</summary>
    public static void Remove(TrackerWindow t)
    {
        var group = t.Members;
        Settings.Trackers.Remove(t.Config);
        Trackers.Remove(t);
        Poller.SetTrackers(Trackers);
        t.Close();
        group.Remove(t);
        if (group.Count == 1) group[0].Config.Group = 0;
        if (group.Count > 0) TrackerWindow.Arrange(group);
        SaveSoon();
    }

    /// <summary>Joins two trackers, and the groups they are in, so that they move together.</summary>
    public static void Group(TrackerWindow a, TrackerWindow b)
    {
        List<TrackerWindow> all = [.. a.Members, .. b.Members];
        int id = Trackers.Max(t => t.Config.Group) + 1;
        foreach (var t in all) t.Config.Group = id;
        // list order is left-to-right order, so the group keeps its arrangement after a restart
        Trackers.RemoveAll(t => t != all[0] && all.Contains(t));
        Trackers.InsertRange(Trackers.IndexOf(all[0]) + 1, all.Skip(1));
        Settings.Trackers = Trackers.Select(t => t.Config).ToList();
        TrackerWindow.Arrange(all);
        SaveSoon();
    }

    /// <summary>Takes a group apart and moves its trackers slightly away from each other.</summary>
    public static void Ungroup(TrackerWindow t)
    {
        var members = t.Members;
        int step = (int)(14 * t.Scale);
        for (int i = 0; i < members.Count; i++)
        {
            members[i].Config.Group = 0;
            members[i].Config.X += i * step;
        }
        foreach (var m in members) TrackerWindow.Arrange([m]);
        SaveSoon();
    }

    /// <summary>The hover text of a tracker.</summary>
    public static string Describe(TrackerWindow t)
    {
        var r = t.Source.Current;
        var now = DateTimeOffset.UtcNow;
        var s = new StringBuilder(t.Config.FullName);
        string program = ProgramName(t.Config.Provider);
        if (r.Week == null && r.Five == null)
        {
            return s.Append('\n').Append(r.State switch
            {
                ReadState.Loading => "Reading usage...",
                ReadState.SignedOut => "Not signed in. Right-click and choose Sign in.",
                ReadState.NoPlan => "This account has no OpenCode Go plan, so there is no limit to show.",
                ReadState.NotInstalled => $"{program} isn't installed on this PC.",
                _ when t.Config.Provider == Provider.OpenCode => "Couldn't read usage from OpenCode. Trying again soon.\nIf this doesn't clear, update OpenCode.",
                _ => $"Couldn't read usage from {program}. Trying again soon.\nIf this doesn't clear, right-click and sign in again."
            }).ToString();
        }
        if (r.Month != null) Line("Monthly", r.Month, "");
        Line("Weekly", r.Week, "No weekly limit on this plan");
        Line("5-hour", r.Five, "No 5-hour limit on this plan");
        s.Append($"\nLast read {Renderer.Time(r.ReadAt)}");
        if (r.State != ReadState.Ok) s.Append(". The latest try failed; trying again soon.");
        return s.ToString();

        void Line(string name, Limit? limit, string none)
        {
            if (limit?.At(now) is not { } l)
            {
                s.Append('\n').Append(none);
                return;
            }
            s.Append($"\n{name}: {l.Shown}% used");
            if (l.Reset is not { } reset) return;
            var left = reset - now;
            string wait = left.Days > 0 ? $"{left.Days} d {left.Hours} h" : $"{left.Hours} h {left.Minutes} min";
            s.Append($", resets {Renderer.Day(reset)} {Renderer.Time(reset)} (in {wait})");
        }
    }

    /// <summary>Adds trackers with made-up numbers for --demo.</summary>
    static void AddSamples()
    {
        var now = DateTimeOffset.UtcNow;
        One(Provider.Claude, "Personal", 96, 80, 80, 42, 67, 84, 2.7);
        One(Provider.Claude, "Work", 72, 220, 92, 91, 50, 12, 2.2);
        One(Provider.Codex, "Codex", 56, 330, 100, 18, 109, null, 0);
        One(Provider.Claude, "Studio", 96, 80, 220, 100, 38.5, 60, 1.5);
        One(Provider.Claude, "Client", 88, 220, 224, 56, 90, 100, 3.4);

        void One(Provider p, string name, int size, int x, int y, double week, double weekHours, double? five, double fiveHours)
        {
            var config = new TrackerConfig { Provider = p, Name = name, Size = size, X = OnScreen(x), Y = OnScreen(y) };
            Limit? fiveHour = five is { } f ? new(f, now.AddHours(fiveHours)) : null;
#if DEBUG
            if (Testing.Place is { } place) (config.X, config.Y) = (config.X + place.X, config.Y + place.Y);
#endif
            Settings.Trackers.Add(config);
            Trackers.Add(new(config, new DemoSource(new(ReadState.Ok, new(week, now.AddHours(weekHours)), fiveHour, now))));
        }
    }
}
