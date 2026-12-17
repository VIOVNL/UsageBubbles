using System.Runtime.InteropServices;
using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>One circle on the desktop: a layered window, so only the circle itself is visible and Windows does the blending.</summary>
sealed unsafe class TrackerWindow
{
    public const int MinSize = 24, MaxSize = 180;
    const double SmallestRise = .05; // percent; smaller ones are rounding
    const int GroupPad = 5, GroupGap = 6; // around and between grouped trackers, at 100% scaling

    const string ClassName = "UsageBubbles";
    const int WheelStep = 120, SizeStep = 6; // one notch of the mouse wheel, and how much it resizes
    const nint HoverTimerId = 1;
    const uint HoverDelay = 450; // milliseconds before the hover card opens

    static readonly Dictionary<nint, TrackerWindow> All = [];
    static bool _registered;

    public readonly TrackerConfig Config;
    public readonly Source Source;
    public readonly nint Hwnd;

    /// <summary>The tracker was removed. The poller may still hold it for a moment.</summary>
    public volatile bool Closed;

    /// <summary>What the poller last told this window about. Used by the poller only.</summary>
    public Look LastLook;

    // dragging: where the mouse and the group's circles were at the start
    bool _dragging, _hovering;
    POINT _grab;
    POINT[] _from = [];
    int _wheel;

    // what the circle shows
    static readonly List<Rain.Drop> Landed = [];
    readonly Liquid _liquid = new();
    readonly Picture _picture = new();
    readonly Rain _rain = new();
    Reading _last, _shown; // the newest reading, and the one on show until the drops have landed
    float _x = float.NaN, _y; // where the circle was in the last frame

    // the picture Windows was last given
    nint _dc, _dib, _old;
    uint* _bits;
    int _w, _h;

    public TrackerWindow(TrackerConfig config, Source source)
    {
        Config = config;
        Source = source;
        _last = _shown = source.Current;
        if (!_registered)
        {
            App.Register(ClassName, &Proc);
            _registered = true;
        }
        const uint style = WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        Hwnd = CreateWindowEx(style, ClassName, config.FullName, WS_POPUP, config.X, config.Y, 1, 1, 0, 0, App.Instance, 0);
        All[Hwnd] = this;
    }

#if DEBUG
    /// <summary>What is on show, for the test log.</summary>
    public string State => $"{_shown.Week?.Level:0.0}/{_shown.Five?.Level:0.0} drops {_rain.Drops.Count} spray {_rain.Spray.Count}";

    /// <summary>Position and tilt, for the test log.</summary>
    public string Lean => $"{Config.X} {_liquid.Layers[0].Angle * 57.3f:0.0} {_liquid.Layers[1].Angle * 57.3f:0.0}";
#endif

    /// <summary>Finds the tracker that a window handle belongs to.</summary>
    public static TrackerWindow? From(nint h) => All.GetValueOrDefault(h);

    /// <summary>The scaling of the monitor this tracker is on.</summary>
    public float Scale => GetDpiForWindow(Hwnd) / 96f;

    /// <summary>The diameter in pixels.</summary>
    public int Pixels => (int)MathF.Round(Config.Size * Scale);

    /// <summary>This tracker, or everyone in its group from left to right.</summary>
    public List<TrackerWindow> Members => Config.Group == 0 ? [this] : App.Trackers.Where(t => t.Config.Group == Config.Group).ToList();

    /// <summary>Removes the window for good.</summary>
    public void Close()
    {
        Closed = true;
        HoverCard.HideFor(this);
        All.Remove(Hwnd);
        DestroyWindow(Hwnd);
        FreeCanvas();
    }

    /// <summary>The window's size and the circle's place in it. In a group there is room for the shared background.</summary>
    View Frame()
    {
        int px = Pixels;
        if (Config.Group == 0) return new(px, px, 0, 0, px, Config.Size, Slice.Alone);
        var m = Members;
        int i = m.IndexOf(this), pad = (int)MathF.Round(GroupPad * Scale), half = (int)MathF.Round(GroupGap * Scale / 2);
        bool first = i == 0, last = i == m.Count - 1;
        int left = first ? pad : half;
        var slice = first ? Slice.First : last ? Slice.Last : Slice.Middle;
        return new(left + px + (last ? pad : half), px + 2 * pad, left, pad, px, Config.Size, slice);
    }

    /// <summary>Draws everything again. Needed when the usage, size, theme or group changes; moving liquid only needs Flow.</summary>
    public void Paint()
    {
        var view = Frame();
        if ((view.W != _w || view.H != _h) && !MakeCanvas(view.W, view.H)) return;
        _picture.Draw(view, new(Config.Provider, _shown, Config.Name, App.Settings, App.Dark, DateTimeOffset.UtcNow));
        _picture.Fill(_bits, _liquid, _rain);
        POINT at = new() { X = Config.X - view.Left, Y = Config.Y - view.Top };
        Present(&at);
    }

    /// <summary>Hands the picture to Windows. Without a position the window stays where it is.</summary>
    void Present(POINT* at)
    {
        POINT zero = default;
        SIZE size = new() { W = _w, H = _h };
        var blend = new BLENDFUNCTION { Alpha = 255, Format = AC_SRC_ALPHA };
        UpdateLayeredWindow(Hwnd, 0, at, &size, _dc, &zero, 0, &blend, ULW_ALPHA);
    }

    /// <summary>Takes over a new reading. A limit that rose shows its new value when the drop lands; anything else shows at once.</summary>
    public void UsageChanged()
    {
        var next = Source.Current;
        var now = DateTimeOffset.UtcNow;
        bool weekFalls = Falls(false, _last.Week, next.Week), fiveFalls = Falls(true, _last.Five, next.Five);
        _shown = next with
        {
            Week = weekFalls ? _shown.Week : next.Week,
            Five = fiveFalls ? _shown.Five : next.Five
        };
        _last = next;
        Paint();
        HoverCard.RefreshIfVisible();
        if (_rain.Busy) Motion.Wake();

        // whether the limit has a drop in the air that will bring its new value
        bool Falls(bool five, Limit? before, Limit? after)
        {
            double rise = before is { } b && after is { } a ? a.At(now).Level - b.At(now).Level : 0;
            bool waiting = _rain.Drops.Exists(d => d.Five == five);
            if (Math.Abs(rise) < SmallestRise && waiting && after != null) // same usage, perhaps a slightly different reset time
            {
                foreach (var d in _rain.Drops)
                    if (d.Five == five) d.To = after.Value;
                return true;
            }
            bool swap = App.Settings.SwapLimits && App.Settings.ShowFiveHour && _shown.Week != null && _shown.Five != null;
            int bowl = swap ? (five ? 0 : 1) : five && _shown.Week != null ? 1 : 0;
            if (rise < SmallestRise || !Motion.Drops || (bowl == 0 ? _picture.Main : _picture.Inner).R == 0)
            {
                _rain.Drops.RemoveAll(d => d.Five == five); // they would bring back an old value
                return false;
            }
            _rain.Add(bowl, five, after!.Value, rise, _picture.Main, _picture.Inner);
            return true;
        }
    }

    /// <summary>Makes the bitmap that is handed to Windows. Returns false when there is no memory for it.</summary>
    bool MakeCanvas(int w, int h)
    {
        FreeCanvas();
        var info = new BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 }; // a negative height starts at the top
        void* bits;
        _dc = CreateCompatibleDC(0);
        _dib = CreateDIBSection(_dc, &info, 0, &bits, 0, 0);
        if (_dib == 0)
        {
            FreeCanvas();
            return false;
        }
        _old = SelectObject(_dc, _dib);
        _bits = (uint*)bits;
        (_w, _h) = (w, h);
        return true;
    }

    void FreeCanvas()
    {
        if (_dib != 0)
        {
            SelectObject(_dc, _old);
            DeleteObject(_dib);
        }
        if (_dc != 0) DeleteDC(_dc);
        _dc = _dib = 0;
        _bits = null;
        _w = _h = 0;
    }

    /// <summary>Moves the liquid on and shows it. Returns whether it is still swinging.</summary>
    public bool Flow(float dt)
    {
        float scale = Scale, x = Config.X + Pixels / 2f, y = Config.Y + Pixels / 2f;
        if (float.IsNaN(_x)) (_x, _y) = (x, y);
        _liquid.Flow((x - _x) / scale, (y - _y) / scale, Config.Size, dt);
        (_x, _y) = (x, y);
        if (_bits == null) return false;
        if (_rain.Busy)
        {
            _rain.Step(dt, _liquid, _picture.Main, _picture.Inner, Landed);
            if (Landed.Count > 0)
            {
                foreach (var d in Landed)
                    _shown = d.Five ? _shown with { Five = d.To } : _shown with { Week = d.To };
                Landed.Clear();
                Paint();
                return true;
            }
        }
        if (!_picture.Moves && !_rain.Busy) return false; // an empty or full circle has no surface
        _picture.Pour(_bits, _liquid, _rain);
        Present(null);
        return _liquid.Busy || _rain.Busy;
    }

    /// <summary>Shows the circle without taking the focus.</summary>
    public void Show()
    {
        Paint();
        ShowWindow(Hwnd, SW_SHOWNOACTIVATE);
    }

    /// <summary>Lines a group up in one row starting at its first tracker, keeps it on screen and redraws it.</summary>
    public static void Arrange(List<TrackerWindow> m)
    {
        if (m.Count > 1)
        {
            int half = (int)MathF.Round(GroupGap * m[0].Scale / 2), x = m[0].Config.X;
            foreach (var t in m)
            {
                t.Config.Size = m[0].Config.Size;
                t.Config.X = x;
                t.Config.Y = m[0].Config.Y;
                x += m[0].Pixels + 2 * half;
            }
        }
        KeepOnScreen(m);
        foreach (var t in m) t.Paint();
        Motion.Wake();
    }

    /// <summary>Moves circles that would lie outside the monitor back onto it.</summary>
    static void KeepOnScreen(List<TrackerWindow> m)
    {
        int pad = m.Count > 1 ? (int)MathF.Round(GroupPad * m[0].Scale) : 0;
        RECT r = new()
        {
            L = m.Min(t => t.Config.X) - pad, T = m.Min(t => t.Config.Y) - pad,
            R = m.Max(t => t.Config.X + t.Pixels) + pad, B = m.Max(t => t.Config.Y + t.Pixels) + pad
        };
        var info = new MONITORINFO { Size = (uint)sizeof(MONITORINFO) };
        GetMonitorInfo(MonitorFromRect(&r, MONITOR_DEFAULTTONEAREST), &info);
        var s = info.Monitor;
        int dx = r.L < s.L ? s.L - r.L : r.R > s.R ? Math.Max(s.R - r.R, s.L - r.L) : 0;
        int dy = r.T < s.T ? s.T - r.T : r.B > s.B ? s.B - r.B : 0;
        foreach (var t in m)
        {
            t.Config.X += dx;
            t.Config.Y += dy;
        }
    }

    /// <summary>Changes the size of this tracker and its group.</summary>
    public void Resize(int size)
    {
        size = Math.Clamp(size, MinSize, MaxSize);
        if (size == Config.Size) return;
        var m = Members;
        int before = Pixels;
        foreach (var t in m) t.Config.Size = size;
        if (m.Count == 1)
        {
            int d = (before - Pixels) / 2; // grow from the centre
            Config.X += d;
            Config.Y += d;
        }
        Arrange(m);
        App.SaveSoon();
    }

    /// <summary>Where the mouse is.</summary>
    static POINT Pointer()
    {
#if DEBUG
        if (FakeDrag.At is { } fake) return fake;
#endif
        POINT p;
        GetCursorPos(&p);
        return p;
    }

    /// <summary>Moves the whole group along with the mouse, all windows at the same moment.</summary>
    void Drag()
    {
        POINT p = Pointer();
        var m = Members;
        if (m.Count != _from.Length) return;
        int dx = p.X - _grab.X, dy = p.Y - _grab.Y;
        nint d = BeginDeferWindowPos(m.Count);
        for (int i = 0; i < m.Count; i++)
        {
            var t = m[i];
            t.Config.X = _from[i].X + dx;
            t.Config.Y = _from[i].Y + dy;
            var f = t.Frame();
            const uint onlyMove = SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE;
            d = DeferWindowPos(d, t.Hwnd, 0, t.Config.X - f.Left, t.Config.Y - f.Top, 0, 0, onlyMove);
        }
        EndDeferWindowPos(d);
        Motion.Wake();
    }

    void StartDrag()
    {
        _grab = Pointer();
        _from = Members.Select(m => new POINT { X = m.Config.X, Y = m.Config.Y }).ToArray();
        _dragging = true;
#if DEBUG
        if (FakeDrag.At != null) return; // a pretend drag leaves the real mouse alone
#endif
        SetCapture(Hwnd);
    }

    void EndDrag()
    {
        if (!_dragging) return;
        _dragging = false;
        Arrange(Members);
        App.SaveSoon();
    }

    /// <summary>Starts the short wait before the hover card opens.</summary>
    void StartHover()
    {
        if (_hovering || Closed) return;
        _hovering = true;
        var track = new TRACKMOUSEEVENT { Size = (uint)sizeof(TRACKMOUSEEVENT), Flags = TME_LEAVE, Hwnd = Hwnd };
        TrackMouseEvent(&track);
        SetTimer(Hwnd, HoverTimerId, HoverDelay, 0);
    }

    /// <summary>Stops the wait and takes the hover card away.</summary>
    void EndHover()
    {
        if (!_hovering) return;
        _hovering = false;
        KillTimer(Hwnd, HoverTimerId);
        HoverCard.HideFor(this);
    }

    /// <summary>Resizes by whole notches. Fine touchpad scrolling adds up until it makes one.</summary>
    void Scroll(int amount)
    {
        _wheel += amount;
        int steps = _wheel / WheelStep;
        _wheel -= steps * WheelStep;
        if (steps != 0) Resize(Config.Size + steps * SizeStep);
    }

    /// <summary>Receives the window messages of every tracker.</summary>
    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint msg, nint w, nint l)
    {
        if (!All.TryGetValue(h, out var t)) return DefWindowProc(h, msg, w, l);
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE; // never takes focus from the app being used
            case WM_LBUTTONDOWN:
                t.EndHover();
                t.StartDrag();
                return 0;
            case WM_MOUSEMOVE:
                if (t._dragging) t.Drag();
                else t.StartHover();
                return 0;
            case WM_MOUSELEAVE:
                t.EndHover();
                return 0;
            case WM_TIMER:
                if (w == HoverTimerId)
                {
                    KillTimer(h, HoverTimerId);
                    if (!t._dragging && !t.Closed) HoverCard.Show(t);
                }
                return 0;
            case WM_LBUTTONUP:
#if DEBUG
                if (FakeDrag.At != null) t.EndDrag();
#endif
                ReleaseCapture();
                return 0;
            case WM_CAPTURECHANGED:
                t.EndDrag();
                return 0;
            case WM_MOUSEWHEEL:
                t.EndHover();
                t.Scroll((short)(w >> 16));
                return 0;
            case WM_RBUTTONUP:
                t.EndHover();
                TrackerMenu.Open(t);
                return 0;
            case WM_DPICHANGED:
                if (t._dragging) t.Paint();
                else Arrange(t.Members);
                HoverCard.RefreshIfVisible();
                return 0;
        }
        return DefWindowProc(h, msg, w, l);
    }
}
