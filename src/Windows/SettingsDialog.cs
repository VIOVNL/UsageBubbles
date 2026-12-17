using System.Runtime.InteropServices;
using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>The settings window. Every change applies at once.</summary>
sealed unsafe class SettingsDialog : Dialog
{
    // control ids; numbers of the same kind follow each other
    const int StartUp = 10, FiveHour = 11, Swap = 12, Theme = 20, Less = 30, More = 31, Reset = 40, Swatch = 50, Handle1 = 60, Handle2 = 61;

    // the layout: everything inside the cards lies between Left and Right
    const float Left = 31, Right = 341;
    const float BarX = 33, BarW = 306, BarY = 363, BarH = 26; // the colour bar
    const float HandleW = 14, HandleY = 357, HandleH = 38;

    static readonly (string Name, ThemeChoice Choice, float X, float W)[] Themes =
        [("Windows", ThemeChoice.MatchWindows, 154, 78), ("Light", ThemeChoice.Light, 232, 54), ("Dark", ThemeChoice.Dark, 286, 52)];

    /// <summary>The intervals that the minus and plus buttons step through, in seconds.</summary>
    static readonly int[] Intervals = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 15, 20, 30, 45, 60, 120, 300, 600, 1800, 3600];

    /// <summary>The custom colours in the Windows colour picker, kept while the app runs.</summary>
    static readonly uint[] Custom = new uint[16];

    static SettingsDialog? _open;

    /// <summary>The handle being dragged, or 0.</summary>
    int _dragging;

    /// <summary>Opens the window, or brings it to the front when it is already open.</summary>
    public static void Open()
    {
        if (_open != null) _open.Focus();
        else _open = new SettingsDialog();
    }

    SettingsDialog() : base("Usage Bubbles settings", 372, 465)
    {
        var s = App.Settings;
        Button("Start with Windows", StartUp, 296, 16, 50, 30, BS_AUTOCHECKBOX);
        Button("Show the 5-hour limit", FiveHour, 296, 69, 50, 30, BS_AUTOCHECKBOX);
        Button("Swap 5-hour and weekly", Swap, 296, 124, 50, 30, BS_AUTOCHECKBOX);
        Check(StartUp, Startup.IsOn);
        Check(FiveHour, s.ShowFiveHour);
        Check(Swap, s.SwapLimits);

        for (int i = 0; i < Themes.Length; i++)
        {
            var t = Themes[i];
            Button("Theme: " + t.Name, Theme + i, t.X, 192, t.W, 26, BS_AUTORADIOBUTTON | (i == 0 ? WS_GROUP : 0));
            Check(Theme + i, s.Theme == t.Choice);
        }
        Button("Update less often", More, 309, 242, 32, 32, WS_GROUP);
        Button("Update more often", Less, 233, 242, 32, 32);
        Button("Reset colours", Reset, 297, 307, 48, 24);

        // the handles come first, so that they lie on top of the colours
        foreach (int id in (int[])[Handle1, Handle2])
            SetWindowSubclass(Button("", id, 0, HandleY, HandleW, HandleH), &HandleProc, 0, 0);
        string[] levels = ["Low colour", "Middle colour", "High colour"];
        for (int i = 0; i < levels.Length; i++) Button(levels[i], Swatch + i, 0, BarY, 0, BarH);
        PlaceBar();
        ShowNow();
    }

    // ---- drawing

    protected override void Draw(Painter p, Palette c)
    {
        var s = App.Settings;

        p.Box(16, 4, 340, 164, 8, c.Card, c.Line);
        p.Text("Start with Windows", Left, 31, 240, c.Ink);
        Switch(StartUp, 31);
        p.Line(17, 57, 338, c.Line);
        p.Text("Show the 5-hour limit", Left, 76, 240, c.Ink);
        p.Small("For accounts that have one", Left, 94, 240, c.Soft);
        Switch(FiveHour, 84);
        p.Line(17, 112, 338, c.Line);
        p.Text("Swap 5-hour and weekly", Left, 131, 240, c.Ink);
        p.Small("Put 5-hour in the big circle", Left, 149, 240, c.Soft);
        Switch(Swap, 139);

        p.Box(16, 178, 340, 107, 8, c.Card, c.Line);
        p.Text("Theme", Left, 205, 100, c.Ink);
        p.Box(151, 189, 190, 32, 6, c.Well);
        for (int i = 0; i < Themes.Length; i++)
        {
            var t = Themes[i];
            bool on = Checked(Theme + i);
            if (on) p.Box(t.X, 192, t.W, 26, 4, c.Pick, App.Dark ? c.Pick : c.Line);
            p.Text(t.Name, t.X, 205, t.W, on || Hot == Theme + i ? c.Ink : c.Soft, Align.Centre);
            if (Focused(Theme + i)) p.Ring(t.X, 192, t.W, 26, 4, c.Ink);
        }
        p.Line(17, 231, 338, c.Line);
        p.Text("Update every", Left, 258, 150, c.Ink);
        p.Box(233, 242, 108, 32, 6, c.Well);
        Step(Less, 249, false, s.UpdateSeconds > Intervals[0]);
        Step(More, 325, true, s.UpdateSeconds < Intervals[^1]);
        p.Text(Interval(s.UpdateSeconds), 265, 258, 44, c.Ink, Align.Centre);

        p.Box(16, 295, 340, 154, 8, c.Card, c.Line);
        p.Text("Colours", Left, 319, 150, c.Ink);
        p.Small("Reset", 241, 319, 100, Hot == Reset ? c.Ink : c.Soft, Align.Right);
        if (Focused(Reset)) p.Ring(301, 307, 44, 24, 4, c.Ink);
        Bar();
        p.Small("Drag a handle to move where a colour starts.", Left + 2, 411, 300, c.Soft);
        p.Small("Click a colour to change it.", Left + 2, 427, 300, c.Soft);

        void Switch(int id, float middle)
        {
            bool on = Checked(id);
            if (on) p.Box(301, middle - 10, 40, 20, 10, c.Accent);
            else p.Box(301, middle - 10, 40, 20, 10, c.Card, c.Soft);
            p.Box(on ? 325 : 305, middle - 6, 12, 12, 6, on ? c.OnAccent : c.Soft);
            if (Focused(id)) p.Ring(297, middle - 14, 48, 28, 14, c.Ink);
        }

        void Step(int id, float middle, bool plus, bool possible)
        {
            uint color = !possible ? c.Line : Hot == id ? c.Ink : c.Soft;
            p.Box(middle - 5, 258, 10, 1.5f, 0, color);
            if (plus) p.Box(middle - .75f, 253.75f, 1.5f, 10, 0, color);
            if (Focused(id)) p.Ring(middle - 16, 242, 32, 32, 6, c.Ink);
        }

        void Bar()
        {
            float a = At(s.OrangeFrom), b = At(s.RedFrom);
            foreach (var (i, from, to) in new[] { (0, BarX, a - 1), (1, a + 1, b - 1), (2, b + 1, BarX + BarW) })
            {
                uint color = Renderer.LevelColor(s, i, App.Dark);
                p.Clip(from, to);
                p.Box(BarX, BarY, BarW, BarH, BarH / 2, Hot == Swatch + i ? Renderer.Lighter(color) : color);
                p.NoClip();
                if (Focused(Swatch + i)) p.Ring(from + 4, BarY + 4, to - from - 8, BarH - 8, 9, c.Card);
            }
            foreach (var (id, x) in new[] { (Handle1, a), (Handle2, b) })
            {
                p.Box(x - 5, 359, 10, 34, 5, c.Card);
                p.Box(x - 2, 362, 4, 28, 2, Hot == id || _dragging == id ? c.Accent : c.Ink);
                if (Focused(id)) p.Ring(x - 7, HandleY, HandleW, HandleH, 5, c.Ink);
            }
            // the numbers move apart when the handles come close to each other
            float apart = Math.Max(0, 40 - (b - a)) / 2;
            p.Text($"{s.OrangeFrom}%", Math.Max(a - apart, 47) - 30, 343, 60, c.Ink, Align.Centre);
            p.Text($"{s.RedFrom}%", Math.Min(b + apart, 325) - 30, 343, 60, c.Ink, Align.Centre);
        }
    }

    static float At(int percent) => BarX + BarW * percent / 100;

    static string Interval(int seconds) =>
        seconds < 60 ? $"{seconds} s" : seconds < 3600 ? $"{seconds / 60} min" : $"{seconds / 3600} h";

    /// <summary>Puts the handles, and the buttons for the colours between them, where the percentages are.</summary>
    void PlaceBar()
    {
        var s = App.Settings;
        float a = At(s.OrangeFrom), b = At(s.RedFrom);
        Move(Handle1, a - HandleW / 2, HandleY, HandleW, HandleH);
        Move(Handle2, b - HandleW / 2, HandleY, HandleW, HandleH);
        Move(Swatch, BarX, BarY, a - BarX, BarH);
        Move(Swatch + 1, a, BarY, b - a, BarH);
        Move(Swatch + 2, b, BarY, BarX + BarW - b, BarH);
        SetWindowText(Item(Handle1), $"Middle colour starts at {s.OrangeFrom}%");
        SetWindowText(Item(Handle2), $"High colour starts at {s.RedFrom}%");
    }

    // ---- changes

    protected override void Command(int id)
    {
        var s = App.Settings;
        switch (id)
        {
            case IDCANCEL:
                Close();
                return;
            case StartUp:
                if (!App.Demo) Startup.Set(Checked(StartUp));
                break;
            case FiveHour:
                s.ShowFiveHour = Checked(FiveHour);
                App.LooksChanged();
                break;
            case Swap:
                s.SwapLimits = Checked(Swap);
                App.LooksChanged();
                break;
            case >= Theme and < Theme + 3:
                // a choice also reports that it only got the focus
                if (s.Theme == Themes[id - Theme].Choice || !Checked(id)) break;
                s.Theme = Themes[id - Theme].Choice;
                App.ThemeChanged();
                break;
            case Less:
                s.UpdateSeconds = Intervals.LastOrDefault(v => v < s.UpdateSeconds, Intervals[0]);
                App.SaveSoon();
                Poller.CheckNow();
                break;
            case More:
                s.UpdateSeconds = Intervals.FirstOrDefault(v => v > s.UpdateSeconds, Intervals[^1]);
                App.SaveSoon();
                break;
            case Reset:
                s.ResetColours();
                PlaceBar();
                App.LooksChanged();
                break;
            case >= Swatch and < Swatch + 3:
                PickColour(id - Swatch);
                break;
        }
        Redraw();
    }

    /// <summary>Moves a handle. It stops just before the other one.</summary>
    void SetFrom(int handle, int percent)
    {
        var s = App.Settings;
        var before = (s.OrangeFrom, s.RedFrom);
        if (handle == Handle1) s.OrangeFrom = Math.Clamp(percent, 1, s.RedFrom - 1);
        else s.RedFrom = Math.Clamp(percent, s.OrangeFrom + 1, 100);
        if (before == (s.OrangeFrom, s.RedFrom)) return;
        PlaceBar();
        Redraw();
        App.LooksChanged();
    }

    /// <summary>Opens the Windows colour picker for level 0 (low), 1 (middle) or 2 (high).</summary>
    void PickColour(int level)
    {
        var s = App.Settings;
        fixed (uint* custom = Custom)
        {
            var c = new CHOOSECOLOR
            {
                Size = (uint)sizeof(CHOOSECOLOR), Owner = Hwnd, Custom = custom, Flags = CC_RGBINIT | CC_FULLOPEN,
                Result = Painter.Bgr(Renderer.LevelColor(s, level, App.Dark))
            };
            if (ChooseColor(&c) == 0) return;
            uint rgb = Painter.Bgr(c.Result);
            if (level == 0) s.Green = rgb;
            else if (level == 1) s.Orange = rgb;
            else s.Red = rgb;
        }
        App.LooksChanged();
    }

    /// <summary>Adds dragging and the arrow keys to the buttons that are the handles.</summary>
    [UnmanagedCallersOnly]
    static nint HandleProc(nint h, uint msg, nint w, nint l, nuint subclass, nuint data)
    {
        if (_open is not { } d || msg == WM_NCDESTROY) return DefSubclassProc(h, msg, w, l);
        int id = h == d.Item(Handle1) ? Handle1 : Handle2;
        int percent = id == Handle1 ? App.Settings.OrangeFrom : App.Settings.RedFrom;
        switch (msg)
        {
            case WM_SETCURSOR:
                SetCursor(LoadCursor(0, IDC_SIZEWE));
                return 1;
            case WM_LBUTTONDOWN:
                SetFocus(h);
                SetCapture(h);
                d._dragging = id;
                return 0;
            case WM_MOUSEMOVE when d._dragging == id:
                float x = d.LeftOf(id) + d.FromPx((short)(l & 0xFFFF));
                d.SetFrom(id, (int)MathF.Round((x - BarX) / BarW * 100));
                return 0;
            case WM_LBUTTONUP:
                ReleaseCapture();
                return 0;
            case WM_CAPTURECHANGED:
                d._dragging = 0;
                d.Redraw();
                return 0;
            case WM_GETDLGCODE:
                return DLGC_WANTARROWS | DLGC_BUTTON;
            case WM_KEYDOWN when w is VK_LEFT or VK_DOWN:
                d.SetFrom(id, percent - 1);
                return 0;
            case WM_KEYDOWN when w is VK_RIGHT or VK_UP:
                d.SetFrom(id, percent + 1);
                return 0;
        }
        return DefSubclassProc(h, msg, w, l);
    }

    protected override void Closed() => _open = null;
}
