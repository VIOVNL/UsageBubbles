using System.Runtime.InteropServices;
using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>
/// A small window in the app's own style. Underneath are standard Windows controls, so the keyboard and screen readers
/// work as everywhere else, but the window draws them itself: each control shows its part of one picture.
/// Positions and sizes are given for 100% scaling.
/// </summary>
abstract unsafe class Dialog
{
    const string ClassName = "UsageBubblesDialog";
    const uint Style = WS_CAPTION | WS_SYSMENU | WS_POPUP | WS_CLIPCHILDREN;

    /// <summary>A control and its place in the window.</summary>
    record struct Part(nint Hwnd, float X, float Y, float W, float H);

    static readonly Dictionary<nint, Dialog> All = [];
    static bool _registered;

    protected readonly nint Hwnd;
    readonly Dictionary<int, Part> _parts = [];
    readonly Painter _painter = new();
    readonly int _width, _height;
    float _scale;
    bool _ready; // all controls are there, so it can be drawn
    nint _cardBrush, _icon, _smallIcon;

    /// <summary>The control under the mouse, or 0.</summary>
    protected int Hot { get; private set; }

    /// <summary>Creates the window, hidden, near the mouse.</summary>
    protected Dialog(string title, int width, int height)
    {
        if (!_registered)
        {
            App.Register(ClassName, &Proc);
            _registered = true;
        }
        (_width, _height) = (width, height);
        POINT mouse;
        GetCursorPos(&mouse);
#if DEBUG
        mouse = Testing.Place ?? mouse;
#endif
        const uint extra = WS_EX_TOPMOST | WS_EX_CONTROLPARENT;
        Hwnd = CreateWindowEx(extra, ClassName, title, Style, mouse.X, mouse.Y, 10, 10, 0, 0, App.Instance, 0);
        All[Hwnd] = this;
        SendMessage(Hwnd, WM_CHANGEUISTATE, UIS_SET | UISF_HIDEFOCUS << 16, 0); // the focus ring appears once Tab is used
        FitScale();

        RECT frame = new() { R = Px(width), B = Px(height) };
        AdjustWindowRectExForDpi(&frame, Style, 0, extra, GetDpiForWindow(Hwnd));
        int w = frame.R - frame.L, h = frame.B - frame.T;
        RECT want = new() { L = mouse.X, T = mouse.Y, R = mouse.X + w, B = mouse.Y + h };
        var info = new MONITORINFO { Size = (uint)sizeof(MONITORINFO) };
        GetMonitorInfo(MonitorFromRect(&want, MONITOR_DEFAULTTONEAREST), &info);
        int x = Math.Max(info.Work.L, Math.Min(mouse.X, info.Work.R - w));
        int y = Math.Max(info.Work.T, Math.Min(mouse.Y, info.Work.B - h));
        SetWindowPos(Hwnd, 0, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        FitTheme();
    }

    // ---- for the windows built on this one

    /// <summary>Draws the window. It is called again after every change.</summary>
    protected abstract void Draw(Painter p, Palette c);

    /// <summary>A control was used.</summary>
    protected abstract void Command(int id);

    /// <summary>The window is gone.</summary>
    protected virtual void Closed() { }

    /// <summary>Adds a standard Windows control. Its text is what a screen reader says.</summary>
    protected nint Control(string type, string text, uint style, int id, float x, float y, float w, float h)
    {
        nint c = CreateWindowEx(0, type, text, WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | style, 0, 0, 0, 0, Hwnd, id, App.Instance, 0);
        _parts[id] = new(c, x, y, w, h);
        SendMessage(c, WM_SETFONT, _painter.Normal, 0);
        Put(_parts[id]);
        return c;
    }

    /// <summary>Adds a button. For a checkbox or a choice, pass its style.</summary>
    protected nint Button(string text, int id, float x, float y, float w, float h, uint style = 0) =>
        Control("BUTTON", text, WS_TABSTOP | BS_NOTIFY | style, id, x, y, w, h);

    /// <summary>Moves a control.</summary>
    protected void Move(int id, float x, float y, float w, float h)
    {
        _parts[id] = _parts[id] with { X = x, Y = y, W = w, H = h };
        Put(_parts[id]);
    }

    /// <summary>Finds a control by the id it was created with.</summary>
    protected nint Item(int id) => _parts[id].Hwnd;

    /// <summary>Whether a checkbox is ticked or a choice is picked.</summary>
    protected bool Checked(int id) => SendMessage(Item(id), BM_GETCHECK, 0, 0) == 1;

    /// <summary>Ticks or unticks a checkbox or choice.</summary>
    protected void Check(int id, bool on) => SendMessage(Item(id), BM_SETCHECK, on ? 1 : 0, 0);

    /// <summary>Whether to draw the keyboard's focus ring around a control.</summary>
    protected bool Focused(int id) => GetFocus() == Item(id) && (SendMessage(Hwnd, WM_QUERYUISTATE, 0, 0) & UISF_HIDEFOCUS) == 0;

    /// <summary>Converts pixels to a position at 100% scaling.</summary>
    protected float FromPx(int v) => v / _scale;

    /// <summary>The left edge of a control.</summary>
    protected float LeftOf(int id) => _parts[id].X;

    /// <summary>Draws the window again after something changed.</summary>
    protected void Redraw()
    {
        Render();
        RedrawWindow(Hwnd, null, 0, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN);
    }

    /// <summary>Shows the finished window and puts the keyboard on a control, if one is given.</summary>
    protected void ShowNow(nint first = 0)
    {
        _ready = true;
        Render();
#if DEBUG
        if (Testing.Place != null)
        {
            ShowWindow(Hwnd, SW_SHOWNOACTIVATE);
            return;
        }
#endif
        ShowWindow(Hwnd, SW_SHOW);
        SetForegroundWindow(Hwnd);
        if (first != 0) SetFocus(first);
    }

    /// <summary>Brings the window to the front.</summary>
    public void Focus() => SetForegroundWindow(Hwnd);

    /// <summary>Closes the window.</summary>
    public void Close() => DestroyWindow(Hwnd);

    // ---- for the app

    /// <summary>Lets open windows handle Tab, Enter and Escape. Returns true when the message needs nothing more.</summary>
    public static bool Handle(MSG* m)
    {
        foreach (var h in All.Keys)
            if (IsDialogMessage(h, m) != 0) return true;
        return false;
    }

    /// <summary>Gives open windows the colours of a new theme.</summary>
    public static void ThemeChanged()
    {
        foreach (var d in All.Values)
        {
            d.FitTheme();
            d.Redraw();
        }
    }

    // ---- inside

    int Px(float v) => (int)MathF.Round(v * _scale);

    void Put(in Part p)
    {
        int x = Px(p.X), y = Px(p.Y);
        SetWindowPos(p.Hwnd, 0, x, y, Px(p.X + p.W) - x, Px(p.Y + p.H) - y, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Takes over the scaling of the monitor the window is on.</summary>
    void FitScale()
    {
        _scale = GetDpiForWindow(Hwnd) / 96f;
        _painter.Resize(Px(_width), Px(_height), _scale);
        foreach (var p in _parts.Values)
        {
            SendMessage(p.Hwnd, WM_SETFONT, _painter.Normal, 0);
            Put(p);
        }
        DestroyIcon(_icon);
        DestroyIcon(_smallIcon);
        _icon = Icon(32);
        _smallIcon = Icon(16);
        SendMessage(Hwnd, WM_SETICON, ICON_BIG, _icon);
        SendMessage(Hwnd, WM_SETICON, ICON_SMALL, _smallIcon);

        nint Icon(int size) => LoadImage(App.Instance, AppIcon, IMAGE_ICON, Px(size), Px(size), 0);
    }

    void FitTheme()
    {
        var c = Palette.Current;
        DeleteObject(_cardBrush);
        _cardBrush = CreateSolidBrush(Painter.Bgr(c.Card));
        // Windows 10 knows only the first of these and shows its own dark or light title bar
        Set(DWMWA_USE_IMMERSIVE_DARK_MODE, App.Dark ? 1u : 0);
        Set(DWMWA_CAPTION_COLOR, Painter.Bgr(c.Back));
        Set(DWMWA_TEXT_COLOR, Painter.Bgr(c.Ink));

        void Set(uint what, uint value) => DwmSetWindowAttribute(Hwnd, what, &value, sizeof(uint));
    }

    void Render()
    {
        if (!_ready) return;
        var c = Palette.Current;
        _painter.Begin(c.Back);
        Draw(_painter, c);
        _painter.End();
    }

    /// <summary>Copies a control's part of the picture to the screen in place of the standard look.</summary>
    nint DrawControl(NMCUSTOMDRAW* d)
    {
        int id = (int)d->IdFrom;
        if (!_parts.TryGetValue(id, out var part)) return 0;
        int hot = (d->State & CDIS_HOT) != 0 ? id : Hot == id ? 0 : Hot;
        if (hot != Hot)
        {
            Hot = hot;
            Render();
        }
        var r = d->Rect;
        BitBlt(d->Dc, r.L, r.T, r.R - r.L, r.B - r.T, _painter.Dc, Px(part.X) + r.L, Px(part.Y) + r.T, SRCCOPY);
        return CDRF_SKIPDEFAULT;
    }

    /// <summary>Receives the window messages of every dialog.</summary>
    [UnmanagedCallersOnly]
    static nint Proc(nint h, uint msg, nint w, nint l)
    {
        if (!All.TryGetValue(h, out var d)) return DefWindowProc(h, msg, w, l);
        switch (msg)
        {
            case WM_COMMAND:
                int id = (int)(w & 0xFFFF), code = (int)(w >> 16 & 0xFFFF);
                if (code == BN_CLICKED) d.Command(id);
                else if (code is BN_SETFOCUS or BN_KILLFOCUS) d.Redraw();
                return 0;
            case WM_NOTIFY:
                if (((NMCUSTOMDRAW*)l)->Code == NM_CUSTOMDRAW) return d.DrawControl((NMCUSTOMDRAW*)l);
                break;
            case WM_UPDATEUISTATE:
                nint result = DefWindowProc(h, msg, w, l);
                d.Redraw();
                return result;
            case WM_ERASEBKGND:
                BitBlt(w, 0, 0, d.Px(d._width), d.Px(d._height), d._painter.Dc, 0, 0, SRCCOPY);
                return 1;
            case WM_CTLCOLOREDIT:
                SetTextColor(w, Painter.Bgr(Palette.Current.Ink));
                SetBkColor(w, Painter.Bgr(Palette.Current.Card));
                return d._cardBrush;
            case WM_DPICHANGED:
                var r = (RECT*)l; // the place Windows suggests on the other monitor
                SetWindowPos(h, 0, r->L, r->T, r->R - r->L, r->B - r->T, SWP_NOZORDER | SWP_NOACTIVATE);
                d.FitScale();
                d.Redraw();
                return 0;
            case WM_CLOSE:
                d.Command(IDCANCEL);
                return 0;
            case WM_DESTROY:
                All.Remove(h);
                d.Closed();
                d._painter.Free();
                DeleteObject(d._cardBrush);
                DestroyIcon(d._icon);
                DestroyIcon(d._smallIcon);
                return 0;
        }
        return DefWindowProc(h, msg, w, l);
    }
}
