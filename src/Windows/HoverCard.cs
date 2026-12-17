using System.Runtime.InteropServices;
using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>
/// The square "Orbit" hover card for one tracker, 272 × 272 logical px. Rounded, centered and themed with the app's own
/// palette: header with provider logo and name; a large ticking dial balanced against the coloured percentage, label and
/// progress rail; the bold reset date/time and the time left in plain words centered below. A second limit gets its own
/// compact centered row with a mini clock, percentage, reset time and countdown. Only limits the account actually has are
/// shown; never takes focus.
/// </summary>
static unsafe class HoverCard
{
    const string ClassName = "UsageBubblesHoverCard";
    const float W = 272f, H = 272f, Pad = 16f, Cx = W / 2f;
    const nint TickTimer = 1;
    static bool _registered, _shown;
    static nint _hwnd, _layerDc, _layerDib, _layerOld;
    static TrackerWindow? _anchor;
    static float _scale = 1f;
    static int _w, _h, _x, _y, _layerW, _layerH, _maskW, _maskH;
    static float _maskScale;
    static uint* _layerBits;
    static byte[] _mask = [];
    static readonly Painter P = new();

    /// <summary>Whether the card is on screen.</summary>
    public static bool Visible => _shown && _anchor != null;

    /// <summary>Shows the card for a tracker, above its circle unless there is no room there.</summary>
    public static void Show(TrackerWindow tracker)
    {
        if (tracker.Closed) return;
        Ensure();
        if (_hwnd == 0) return;
        _anchor = tracker;
        SetWindowPos(_hwnd, (nint)(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        PlaceAndPaint();
        ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
        _shown = true;
        SetTimer(_hwnd, TickTimer, 200, 0); // keeps the little clock and the remaining time ticking
    }

    /// <summary>Takes the card away if it belongs to this tracker.</summary>
    public static void HideFor(TrackerWindow tracker)
    {
        if (_anchor == tracker) Hide();
    }

    /// <summary>Takes the card away now, for example because a menu opens.</summary>
    public static void Hide()
    {
        if (_hwnd != 0) KillTimer(_hwnd, TickTimer);
        _anchor = null;
        _shown = false;
        if (_hwnd != 0) ShowWindow(_hwnd, 0);
    }

    /// <summary>Rebuilds and repositions the card when a reading, setting, theme or screen arrangement changed.</summary>
    public static void RefreshIfVisible()
    {
        if (!Visible) return;
        if (_anchor!.Closed) { Hide(); return; }
        PlaceAndPaint();
    }

    static void Ensure()
    {
        if (_hwnd != 0) return;
        if (!_registered)
        {
            App.Register(ClassName, &Proc);
            _registered = true;
        }
        const uint ex = WS_EX_LAYERED | WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        _hwnd = CreateWindowEx(ex, ClassName, "Usage Bubbles", WS_POPUP, 0, 0, 1, 1, 0, 0, App.Instance, 0);
    }

    static void PlaceAndPaint()
    {
        if (_anchor is not { } t || _hwnd == 0) return;
        _scale = Math.Max(0.5f, GetDpiForWindow(t.Hwnd) / 96f);
        _w = (int)MathF.Round(W * _scale);
        _h = (int)MathF.Round(H * _scale);
        int px = t.Pixels;
        var bubble = new RECT { L = t.Config.X, T = t.Config.Y, R = t.Config.X + px, B = t.Config.Y + px };
        var info = new MONITORINFO { Size = (uint)sizeof(MONITORINFO) };
        GetMonitorInfo(MonitorFromRect(&bubble, MONITOR_DEFAULTTONEAREST), &info);
        var work = info.Work;
        int gap = (int)MathF.Round(8f * _scale);
        _x = bubble.L + (px - _w) / 2;
        _x = Math.Clamp(_x, work.L + gap, Math.Max(work.L + gap, work.R - _w - gap));
        _y = bubble.T - _h - gap;
        if (_y < work.T + 4) _y = bubble.B + gap;
        _y = Math.Clamp(_y, work.T + 4, Math.Max(work.T + 4, work.B - _h - 4));
        P.Resize(_w, _h, _scale);
        Present();
    }

    /// <summary>Makes the layered picture the size of the card, if it is not already.</summary>
    static void EnsureLayer()
    {
        if (_layerDc != 0 && _layerW == _w && _layerH == _h) return;
        FreeLayer();
        var info = new BITMAPINFO { Size = 40, Width = _w, Height = -_h, Planes = 1, Bits = 32 };
        void* bits;
        _layerDc = CreateCompatibleDC(0);
        _layerDib = CreateDIBSection(_layerDc, &info, 0, &bits, 0, 0);
        if (_layerDib == 0) { FreeLayer(); return; }
        _layerOld = SelectObject(_layerDc, _layerDib);
        _layerBits = (uint*)bits;
        (_layerW, _layerH) = (_w, _h);
    }

    static void FreeLayer()
    {
        if (_layerDib != 0)
        {
            SelectObject(_layerDc, _layerOld);
            DeleteObject(_layerDib);
        }
        if (_layerDc != 0) DeleteDC(_layerDc);
        _layerDc = _layerDib = _layerOld = 0;
        _layerBits = null;
        _layerW = _layerH = 0;
    }

    /// <summary>
    /// The coverage of the card's rounded rectangle, one value per pixel. Multiplying the picture by this mask gives the
    /// silhouette a smooth anti-aliased edge instead of a hard, pixelated window region.
    /// </summary>
    static void EnsureMask()
    {
        if (_maskW == _w && _maskH == _h && _maskScale == _scale && _mask.Length == _w * _h) return;
        _mask = new byte[_w * _h];
        (_maskW, _maskH, _maskScale) = (_w, _h, _scale);
        float r = 24f * _scale, hw = _w / 2f, hh = _h / 2f, ix = hw - r, iy = hh - r;
        for (int y = 0; y < _h; y++)
        {
            float ay = MathF.Abs(y + 0.5f - hh) - iy, oy = MathF.Max(ay, 0f);
            for (int x = 0; x < _w; x++)
            {
                float ax = MathF.Abs(x + 0.5f - hw) - ix, ox = MathF.Max(ax, 0f);
                float dist = MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(ax, ay), 0f) - r;
                float cover = Math.Clamp(0.5f - dist, 0f, 1f);
                _mask[y * _w + x] = (byte)(cover * 255f + 0.5f);
            }
        }
    }

    // ---------------------------------------------------------------- content

    static string ProviderName(Provider p) => p switch { Provider.Claude => "Claude", Provider.Codex => "Codex", _ => "OpenCode" };

    static (string Title, string Hint) Status(Reading r, TrackerConfig cfg) => r.State switch
    {
        ReadState.Loading => ("Reading usage…", "One moment"),
        ReadState.SignedOut => ("Not signed in", "Right-click and choose Sign in"),
        ReadState.NoPlan => ("No OpenCode Go plan", "There is no limit to show"),
        ReadState.NotInstalled => ($"{App.ProgramName(cfg.Provider)} isn't installed", "Install it, then try again"),
        _ => ("Couldn't read usage", "Trying again soon")
    };

    /// <summary>"3 days 2 hours 5 minutes remaining", omitting zero parts.</summary>
    public static string Remaining(TimeSpan left, out bool resetsNow)
    {
        resetsNow = left <= TimeSpan.Zero;
        if (resetsNow) return "resetting now";
        var parts = RemainingParts(left);
        return parts.Count == 0 ? "less than a minute remaining" : string.Join(" ", parts.Select(p => $"{p.Value} {p.Unit}")) + " remaining";
    }

    static List<(int Value, string Unit)> RemainingParts(TimeSpan left)
    {
        var parts = new List<(int, string)>(3);
        if (left.Days > 0) parts.Add((left.Days, left.Days == 1 ? "day" : "days"));
        if (left.Hours > 0) parts.Add((left.Hours, left.Hours == 1 ? "hour" : "hours"));
        if (left.Minutes > 0) parts.Add((left.Minutes, left.Minutes == 1 ? "minute" : "minutes"));
        return parts;
    }

    static double WindowSeconds(string label) => label switch
    {
        "Weekly" => 7 * 86400.0,
        "5-hour" => 5 * 3600.0,
        "Monthly" => 30 * 86400.0,
        _ => 86400.0
    };

    static uint Mix(uint a, uint b, float t)
    {
        uint Ch(int shift)
        {
            float x = (a >> shift) & 0xFF, y = (b >> shift) & 0xFF;
            return (uint)Math.Clamp((int)(x + (y - x) * t + 0.5f), 0, 255);
        }
        return Ch(16) << 16 | Ch(8) << 8 | Ch(0);
    }

    /// <summary>Opaque colours for the card, derived from the app's palette and the level colours of the bubbles.</summary>
    readonly record struct CardColors(uint Card, uint Well, uint Ink, uint Ink2, uint Soft, uint Faint, uint Line, uint Track, uint DialRing);

    static CardColors Colors(Palette c, bool dark)
    {
        uint card = c.Card;
        return new CardColors(
            Card: card,
            Well: c.Well,
            Ink: c.Ink,
            Ink2: Mix(c.Soft, c.Ink, 0.56f),
            Soft: c.Soft,
            Faint: Mix(c.Soft, card, 0.32f),
            Line: c.Line,
            Track: Mix(card, c.Ink, dark ? 0.10f : 0.08f),
            DialRing: Mix(c.Well, c.Soft, dark ? 0.45f : 0.40f));
    }

    static uint Level(int percent)
    {
        var s = App.Settings;
        uint col = Renderer.LevelColor(s, percent >= s.RedFrom ? 2 : percent >= s.OrangeFrom ? 1 : 0, App.Dark);
        return App.Dark ? Renderer.Lighter(col) : col;
    }

    // ---------------------------------------------------------------- painting

    /// <summary>Draws the card, masks its rounded silhouette and hands it to Windows with per-pixel alpha.</summary>
    static void Present()
    {
        if (_anchor is not { } anchor || _hwnd == 0) return;
        var c = Colors(Palette.Current, App.Dark);
        P.Begin(c.Card);
        P.Box(0f, 0f, W, H, 24f, c.Card, c.Line);
        DrawCard(P, anchor, c);
        P.End();

        EnsureLayer();
        if (_layerDc == 0) return;
        BitBlt(_layerDc, 0, 0, _w, _h, P.Dc, 0, 0, SRCCOPY);
        EnsureMask();
        for (int i = 0; i < _mask.Length; i++)
        {
            byte a = _mask[i];
            if (a == 255)
            {
                _layerBits[i] |= 0xFF000000;
                continue;
            }
            if (a == 0)
            {
                _layerBits[i] = 0;
                continue;
            }
            uint v = _layerBits[i];
            uint b = (v & 0xFF) * a / 255, g = ((v >> 8) & 0xFF) * a / 255, r = ((v >> 16) & 0xFF) * a / 255;
            _layerBits[i] = ((uint)a << 24) | (r << 16) | (g << 8) | b;
        }
        POINT at = new() { X = _x, Y = _y };
        SIZE size = new() { W = _w, H = _h };
        POINT zero = default;
        var blend = new BLENDFUNCTION { Alpha = 255, Format = AC_SRC_ALPHA };
        UpdateLayeredWindow(_hwnd, 0, &at, &size, _layerDc, &zero, 0, &blend, ULW_ALPHA);
    }

    /// <summary>The limits the account has, in the order the card shows them: monthly, weekly, 5-hour; weekly and 5-hour swap when asked.</summary>
    internal static List<(string Label, Limit Value)> Limits(Reading r, DateTimeOffset now, bool swap)
    {
        var limits = new List<(string Label, Limit Value)>(3);
        if (r.Month?.At(now) is { } month) limits.Add(("Monthly", month));
        if (r.Week?.At(now) is { } week) limits.Add(("Weekly", week));
        if (r.Five?.At(now) is { } five) limits.Add(("5-hour", five));
        if (swap)
        {
            int weekly = limits.FindIndex(l => l.Label == "Weekly"), fiveHour = limits.FindIndex(l => l.Label == "5-hour");
            if (weekly >= 0 && fiveHour >= 0) (limits[weekly], limits[fiveHour]) = (limits[fiveHour], limits[weekly]);
        }
        return limits;
    }

    static void DrawCard(Painter p, TrackerWindow t, CardColors c)
    {
        var s = App.Settings;
        var now = DateTimeOffset.UtcNow;
        var cfg = t.Config;
        var r = t.Source.Current;
        bool dark = App.Dark;

        var limits = Limits(r, now, s.SwapLimits);

        // centered header: provider logo + account name
        string name = cfg.Name.Length > 0 ? cfg.Name : ProviderName(cfg.Provider);
        const float nameSize = 16f;
        float nameW = p.Measure(name, nameSize, 600, false);
        float total = 26f + 9f + nameW;
        float hx = Cx - total / 2f;
        p.Logo(hx + 13f, 29f, 13f, cfg.Provider, dark);
        p.FontRun(name, hx + 35f, 29f, nameSize, 600, false, c.Ink);
        if (limits.Count > 0 && r.State != ReadState.Ok)
            p.Small("Retrying…", W - Pad - 70f, 29f, 70f, c.Soft, Align.Right);

        if (limits.Count == 0)
        {
            // a quiet ticking clock fills the square while the message explains the state
            var (title, hint) = Status(r, cfg);
            p.Clock(Cx, 106f, 42f, now, null, 0, c.Soft, c.Ink, c.Well, c.DialRing);
            Center(p, title, Cx, 184f, 15f, 600, false, c.Ink);
            Center(p, hint, Cx, 208f, 12f, 400, false, c.Soft);
            return;
        }

        var (plabel, primary) = limits[0];
        uint pcol = Level(primary.Shown);
        double pfrac = 0;
        if (primary.Reset is { } preset) pfrac = Math.Clamp((preset - now).TotalSeconds / WindowSeconds(plabel), 0.0, 1.0);
        bool single = limits.Count == 1;

        if (single)
        {
            // ---- Orbit, one limit: balanced hero (dial left, metric right), centered reset block below
            const float heroCy = 115f, leftCx = 76f, rightCx = 196f;
            p.Clock(leftCx, heroCy, 54f, now, primary.Reset, pfrac, pcol, c.Ink, c.Well, c.DialRing);
            Center(p, plabel.ToUpperInvariant(), rightCx, 80f, 10f, 700, false, c.Faint);
            Center(p, $"{primary.Shown}%", rightCx, 114f, 62f, 700, true, pcol);
            Bar(p, rightCx, 143f, 104f, 6f, primary.Shown, pcol, c.Track);

            if (primary.Reset is { } reset1)
            {
                Center(p, "RESETS", Cx, 195f, 10f, 700, false, c.Faint);
                Center(p, $"{Renderer.Day(reset1)} {Renderer.Time(reset1)}", Cx, 222f, 32f, 700, true, c.Ink);
                RemainingLine(p, Cx, true, 0f, 246f, reset1 - now, 13.5f, 12.5f, 12f, c);
            }
            return;
        }

        // ---- Orbit, two limits: balanced hero above, centered reset, compact centered second-limit row at the bottom
        const float hCy = 89f, hLeft = 76f, hRight = 196f;
        p.Clock(hLeft, hCy, 37f, now, primary.Reset, pfrac, pcol, c.Ink, c.Well, c.DialRing);
        Center(p, plabel.ToUpperInvariant(), hRight, 65f, 10f, 700, false, c.Faint);
        Center(p, $"{primary.Shown}%", hRight, 91f, 46f, 700, true, pcol);
        Bar(p, hRight, 112f, 86f, 5f, primary.Shown, pcol, c.Track);

        if (primary.Reset is { } reset2)
        {
            Center(p, "RESETS", Cx, 145f, 10f, 700, false, c.Faint);
            Center(p, $"{Renderer.Day(reset2)} {Renderer.Time(reset2)}", Cx, 163f, 25f, 700, true, c.Ink);
            RemainingLine(p, Cx, true, 0f, 185f, reset2 - now, 12.5f, 12f, 11.5f, c);
        }

        // divider above the secondary limit
        p.Line(Pad, 199f, W - 2 * Pad, c.Line);

        var (slabel, second) = limits[1];
        uint scol = Level(second.Shown);
        float row1Y = 215f;
        string sl = slabel.ToUpperInvariant(), sp = $"{second.Shown}%", dot = "·";
        string? sd = second.Reset is { } sreset ? $"Resets {Renderer.Day(sreset)} {Renderer.Time(sreset)}" : null;
        float w1 = p.Measure(sl, 10f, 700, false), w2 = p.Measure(sp, 15f, 700, true), w3 = p.Measure(dot, 12f, 400, false);
        float w4 = sd != null ? p.Measure(sd, 15f, 700, true) : 0f;
        float rowW = w1 + 6f + w2 + 6f + w3 + (sd != null ? 6f + w4 : 0f);
        float x = Cx - rowW / 2f;
        p.FontRun(sl, x, row1Y, 10f, 700, false, c.Faint); x += w1 + 6f;
        p.FontRun(sp, x, row1Y, 15f, 700, true, scol); x += w2 + 6f;
        p.FontRun(dot, x, row1Y, 12f, 400, false, c.Faint); x += w3;
        if (sd != null) { x += 6f; p.FontRun(sd, x, row1Y, 15f, 700, true, c.Ink); }

        if (second.Reset is { } sreset2)
        {
            // second line: mini ticking clock + remaining time, centered as one group
            const float row2Y = 241f, clockR = 11f, gap = 7f;
            float rw = RemainingWidth(p, sreset2 - now, 12f, 11.5f, 11f);
            float bx = Cx - (clockR * 2f + gap + rw) / 2f;
            double sfrac = Math.Clamp((sreset2 - now).TotalSeconds / WindowSeconds(slabel), 0.0, 1.0);
            p.Clock(bx + clockR, row2Y, clockR, now, sreset2, sfrac, scol, c.Ink, c.Well, c.DialRing);
            RemainingLine(p, 0f, false, bx + clockR * 2f + gap, row2Y, sreset2 - now, 12f, 11.5f, 11f, c);
        }
    }

    static void Center(Painter p, string text, float cx, float cy, float size, int weight, bool display, uint color)
    {
        float w = p.Measure(text, size, weight, display);
        p.FontRun(text, cx - w / 2f, cy, size, weight, display, color);
    }

    static void Bar(Painter p, float cx, float top, float w, float h, int percent, uint color, uint track)
    {
        p.Box(cx - w / 2f, top, w, h, h / 2f, track);
        float fill = w * Math.Clamp(percent, 0, 100) / 100f;
        if (fill > 0.5f) p.Box(cx - w / 2f, top, Math.Min(w, Math.Max(h, fill)), h, h / 2f, color);
    }

    // A countdown is a row of mixed-font runs: numbers in the display face and full ink, units in heavier secondary ink,
    // "remaining" in soft muted text. Widths are measured so the row can be centered as one line or placed after the mini clock.
    readonly record struct Run(string Text, float Width, float Size, int Weight, bool Display, uint Color);

    static List<Run> RemainingRuns(Painter p, TimeSpan left, float numSize, float unitSize, float tailSize, CardColors c)
    {
        var list = new List<Run>(9);
        void Add(string text, float size, int weight, bool display, uint color)
        {
            if (text.Length == 0) return;
            list.Add(new Run(text, p.Measure(text, size, weight, display), size, weight, display, color));
        }
        if (left <= TimeSpan.Zero)
        {
            Add("resetting now", unitSize, 500, false, c.Soft);
            return list;
        }
        var parts = RemainingParts(left);
        if (parts.Count == 0)
        {
            Add("less than a minute remaining", unitSize, 500, false, c.Soft);
            return list;
        }
        foreach (var (value, unit) in parts)
        {
            Add(value.ToString(), numSize, 700, true, c.Ink);
            Add($" {unit} ", unitSize, 600, false, c.Ink2);
        }
        Add("remaining", tailSize, 500, false, c.Soft);
        return list;
    }

    static float RemainingWidth(Painter p, TimeSpan left, float numSize, float unitSize, float tailSize)
    {
        float sum = 0;
        foreach (var run in RemainingRuns(p, left, numSize, unitSize, tailSize, default)) sum += run.Width;
        return sum;
    }

    static void RemainingLine(Painter p, float cx, bool centered, float x, float y, TimeSpan left, float numSize, float unitSize, float tailSize, CardColors c)
    {
        var runs = RemainingRuns(p, left, numSize, unitSize, tailSize, c);
        float total = 0;
        foreach (var run in runs) total += run.Width;
        float at = centered ? cx - total / 2f : x;
        foreach (var run in runs)
        {
            p.FontRun(run.Text, at, y, run.Size, run.Weight, run.Display, run.Color);
            at += run.Width;
        }
    }

    // ---------------------------------------------------------------- window messages

    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint msg, nint w, nint l)
    {
        if (_hwnd != h) return DefWindowProc(h, msg, w, l);
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return MA_NOACTIVATE;
            case WM_ERASEBKGND:
                return 1;
            case WM_PAINT:
                return 0;
            case WM_TIMER:
                if (w == TickTimer && _anchor != null && _shown) Present();
                return 0;
            case WM_DPICHANGED:
                if (_anchor != null) PlaceAndPaint();
                return 0;
            case WM_SETTINGCHANGE:
            case WM_THEMECHANGED:
                Present();
                return 0;
        }
        return DefWindowProc(h, msg, w, l);
    }
}
