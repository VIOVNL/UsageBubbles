using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>The colours of the app's own windows as 0xRRGGBB.</summary>
/// <param name="Back">The window itself.</param>
/// <param name="Card">The cards and text boxes on it.</param>
/// <param name="Line">The thin lines around and inside cards.</param>
/// <param name="Ink">Normal text.</param>
/// <param name="Soft">Text that matters less.</param>
/// <param name="Well">The sunken background of a group of buttons.</param>
/// <param name="Pick">The button in such a group that is chosen.</param>
/// <param name="Accent">Switches that are on, and the main button.</param>
/// <param name="OnAccent">What is drawn on top of the accent colour.</param>
readonly record struct Palette(uint Back, uint Card, uint Line, uint Ink, uint Soft, uint Well, uint Pick, uint Accent, uint OnAccent)
{
    static readonly Palette
        Dark = new(0x1C242B, 0x262F37, 0x35404A, 0xF5F8FA, 0xA9B6C0, 0x1C242B, 0x3A4650, 0x4CC38A, 0x10241A),
        Light = new(0xF1F5F6, 0xFFFFFF, 0xDCE4E7, 0x16212B, 0x586873, 0xEAF0F2, 0xFFFFFF, 0x1F8A4C, 0xFFFFFF);

    /// <summary>The colours of the theme in use.</summary>
    public static Palette Current => App.Dark ? Dark : Light;
}

/// <summary>Where text stands in its box. It is always in the middle from top to bottom.</summary>
enum Align { Left, Centre = 1, Right = 2 }

/// <summary>
/// Draws a window's contents into a picture that is then copied to the screen. Positions are given for 100% scaling.
/// Shapes are drawn first and text last, whatever the order of the calls.
/// </summary>
sealed unsafe class Painter
{
    readonly List<(string Text, RECT Box, nint Font, uint Color, Align Align)> _texts = [];
    readonly Dictionary<(bool Display, int HalfPoints, int Weight), nint> _runFonts = [];
    nint _bitmap, _old, _graphics;
    nint _normal, _small, _strong;
    float _scale;
    int _w, _h;

    /// <summary>The finished picture, to copy from.</summary>
    public nint Dc { get; private set; }

    /// <summary>The font for normal text.</summary>
    public nint Normal => _normal;

    /// <summary>Prepares for a window size in pixels and a scaling, such as 1.5 for 150%.</summary>
    public void Resize(int w, int h, float scale)
    {
        if (Dc != 0 && w == _w && h == _h && Math.Abs(scale - _scale) < 0.001f) return;
        Free();
        (_w, _h, _scale) = (w, h, scale);
        var info = new BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
        void* bits;
        Dc = CreateCompatibleDC(0);
        _bitmap = CreateDIBSection(Dc, &info, 0, &bits, 0, 0);
        _old = SelectObject(Dc, _bitmap);
        _normal = Font(14, 400);
        _small = Font(12, 400);
        _strong = Font(14, 600);
    }

    nint Font(int size, int weight)
    {
        // the newer font comes with Windows 11
        string face = Renderer.HasFont("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        return CreateFont(-(int)MathF.Round(size * _scale), 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, face);
    }

    /// <summary>A font for FontRun/Measure, sized in logical px with half-px steps: Bahnschrift for display numerals, the UI face otherwise.</summary>
    nint RunFont(float size, int weight, bool display)
    {
        int half = Math.Max(2, (int)MathF.Round(size * 2f));
        var key = (display, half, weight);
        if (_runFonts.TryGetValue(key, out nint cached)) return cached;
        string face = display && Renderer.HasFont("Bahnschrift") ? "Bahnschrift"
            : Renderer.HasFont("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        nint font = CreateFont(-(int)MathF.Round(half / 2f * _scale), 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, face);
        _runFonts[key] = font;
        return font;
    }

    /// <summary>The width of <paramref name="text"/> in logical px for a FontRun font.</summary>
    public float Measure(string text, float size, int weight, bool display)
    {
        if (Dc == 0 || text.Length == 0) return 0f;
        nint font = RunFont(size, weight, display), old = SelectObject(Dc, font);
        SIZE sz;
        int ok = GetTextExtentPoint32(Dc, text, text.Length, &sz);
        SelectObject(Dc, old);
        return ok != 0 ? sz.W / _scale : text.Length * size * 0.55f;
    }

    /// <summary>One run of text in its own font and colour, starting at <paramref name="x"/> and vertically centred on <paramref name="middle"/>.</summary>
    public void FontRun(string text, float x, float middle, float size, int weight, bool display, uint color)
    {
        if (text.Length == 0) return;
        nint font = RunFont(size, weight, display);
        RECT box = new() { L = Px(x), R = Px(x) + 1200, T = Px(middle - size - 3f), B = Px(middle + size + 3f) };
        _texts.Add((text, box, font, color, Align.Left));
    }

    /// <summary>Starts a new picture.</summary>
    public void Begin(uint back)
    {
        nint g;
        GdipCreateFromHDC(Dc, &g);
        _graphics = g;
        GdipGraphicsClear(g, 0xFF000000 | back);
        GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
        GdipSetPixelOffsetMode(g, PixelOffsetModeHalf);
    }

    /// <summary>Finishes the picture.</summary>
    public void End()
    {
        GdipDeleteGraphics(_graphics);
        SetBkMode(Dc, TRANSPARENT);
        foreach (var (text, box, font, color, align) in _texts)
        {
            var r = box;
            SelectObject(Dc, font);
            SetTextColor(Dc, Bgr(color));
            DrawText(Dc, text, text.Length, &r, (uint)align | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        }
        _texts.Clear();
    }

    /// <summary>Converts to whole pixels, so that straight edges are sharp.</summary>
    public int Px(float v) => (int)MathF.Round(v * _scale);

    /// <summary>A filled box with round corners.</summary>
    public void Box(float x, float y, float w, float h, float radius, uint color) =>
        Fill(Px(x), Px(y), Px(x + w) - Px(x), Px(y + h) - Px(y), radius * _scale, color);

    /// <summary>A filled box with round corners and a thin line around it.</summary>
    public void Box(float x, float y, float w, float h, float radius, uint color, uint line)
    {
        int thin = Math.Max(1, (int)_scale);
        int left = Px(x), top = Px(y), width = Px(x + w) - left, height = Px(y + h) - top;
        Fill(left, top, width, height, radius * _scale, line);
        Fill(left + thin, top + thin, width - 2 * thin, height - 2 * thin, radius * _scale - thin, color);
    }

    /// <summary>A thin horizontal line.</summary>
    public void Line(float x, float y, float w, uint color) => Fill(Px(x), Px(y), Px(x + w) - Px(x), Math.Max(1, (int)_scale), 0, color);

    /// <summary>The ring that shows which control the keyboard works on.</summary>
    public void Ring(float x, float y, float w, float h, float radius, uint color)
    {
        nint pen, path = Path(Px(x) + 1, Px(y) + 1, Px(w) - 2, Px(h) - 2, radius * _scale);
        GdipCreatePen1(0xFF000000 | color, 2, 0, &pen);
        GdipDrawPath(_graphics, pen, path);
        GdipDeletePen(pen);
        GdipDeletePath(path);
    }

    /// <summary>
    /// A provider logo in a round badge, using the same Lobe Icons marks as the bubbles: Claude is white on orange;
    /// Codex and OpenCode are drawn in dark ink on a light disc in dark mode and reversed in light mode.
    /// </summary>
    public void Logo(float cx, float cy, float r, Provider provider, bool dark)
    {
        uint bg = provider == Provider.Claude ? 0xD97757u : dark ? 0xFFFFFFu : 0x16181Cu;
        uint mark = provider == Provider.Claude ? 0xFFFFFFu : dark ? 0x16181Cu : 0xFFFFFFu;
        GdipResetWorldTransform(_graphics);
        nint b;
        GdipCreateSolidFill(0xFF000000 | bg, &b);
        float px = cx * _scale, py = cy * _scale, pr = r * _scale;
        GdipFillEllipse(_graphics, b, px - pr, py - pr, pr * 2, pr * 2);
        GdipDeleteBrush(b);
        float s = r * 1.42f / 24f * _scale;
        GdipResetWorldTransform(_graphics);
        GdipTranslateWorldTransform(_graphics, px - 12f * s, py - 12f * s, 0);
        GdipScaleWorldTransform(_graphics, s, s, 0);
        nint brush, path = Logos.Get(provider);
        GdipCreateSolidFill(0xFF000000 | mark, &brush);
        GdipFillPath(_graphics, brush, path);
        GdipDeleteBrush(brush);
        GdipResetWorldTransform(_graphics);
    }

    /// <summary>
    /// A cute little analog clock: round face and rim, twelve hour dots, a coloured arc for how much of the limit's window is left,
    /// hour and minute hands at the reset time, and an accent second hand on the current time that keeps ticking while the card is
    /// open. Stroke widths and hands scale with the dial radius, so the same drawing reads well at hero and mini sizes.
    /// </summary>
    public void Clock(float cx, float cy, float r, DateTimeOffset now, DateTimeOffset? reset, double remainingFraction, uint accent, uint ink, uint face, uint ring)
    {
        GdipResetWorldTransform(_graphics);
        float x = cx * _scale, y = cy * _scale, pr = r * _scale;
        nint b;
        GdipCreateSolidFill(0xFF000000 | face, &b);
        GdipFillEllipse(_graphics, b, x - pr, y - pr, pr * 2, pr * 2);
        GdipDeleteBrush(b);
        nint pen;
        GdipCreatePen1(0xFF000000 | ring, Math.Max(1f, 0.035f * pr), 0, &pen);
        GdipDrawEllipse(_graphics, pen, x - pr, y - pr, pr * 2, pr * 2);
        GdipDeletePen(pen);

        if (reset != null && remainingFraction > 0.004 && remainingFraction < 0.999)
        {
            nint path;
            GdipCreatePath(FillModeWinding, &path);
            float ar = pr * 0.86f;
            GdipAddPathArc(path, x - ar, y - ar, ar * 2, ar * 2, -90f, (float)(360.0 * Math.Clamp(remainingFraction, 0.0, 1.0)));
            GdipCreatePen1(0xFF000000 | accent, Math.Max(1.2f, 0.09f * pr), 0, &pen);
            GdipDrawPath(_graphics, pen, path);
            GdipDeletePen(pen);
            GdipDeletePath(path);
        }

        // twelve friendly hour dots: four larger quarters, eight small between them
        nint dot;
        GdipCreateSolidFill(0xFF000000 | ring, &dot);
        for (int i = 0; i < 12; i++)
        {
            double a = (i * 30 - 90) * Math.PI / 180;
            bool major = i % 3 == 0;
            float rr = pr * (major ? 0.68f : 0.69f), dr = major ? Math.Max(0.9f, 0.075f * pr) : Math.Max(0.5f, 0.04f * pr);
            float tx = x + (float)Math.Cos(a) * rr, ty = y + (float)Math.Sin(a) * rr;
            GdipFillEllipse(_graphics, dot, tx - dr, ty - dr, dr * 2, dr * 2);
        }
        GdipDeleteBrush(dot);

        var target = (reset ?? now).ToLocalTime();
        double hour = target.Hour % 12 + target.Minute / 60.0 + target.Second / 3600.0;
        double minute = target.Minute + (target.Second + target.Millisecond / 1000.0) / 60.0;
        Hand(x, y, hour * 30 - 90, pr * 0.41f, Math.Max(1.2f, 0.085f * pr), ink);
        Hand(x, y, minute * 6 - 90, pr * 0.57f, Math.Max(1f, 0.058f * pr), ink);
        var cur = now.ToLocalTime();
        double second = cur.Second + cur.Millisecond / 1000.0;
        Hand(x, y, second * 6 - 90, pr * 0.63f, Math.Max(0.8f, 0.038f * pr), accent);
        GdipCreateSolidFill(0xFF000000 | accent, &b);
        float cr = Math.Max(0.9f, 0.075f * pr);
        GdipFillEllipse(_graphics, b, x - cr, y - cr, cr * 2, cr * 2);
        GdipDeleteBrush(b);
        GdipResetWorldTransform(_graphics);

        void Hand(float x0, float y0, double deg, float len, float width, uint color)
        {
            double rad = deg * Math.PI / 180;
            float x1 = x0 + (float)Math.Cos(rad) * len, y1 = y0 + (float)Math.Sin(rad) * len;
            nint path;
            GdipCreatePath(FillModeWinding, &path);
            GdipAddPathLine(path, x0, y0, x1, y1);
            nint hp;
            GdipCreatePen1(0xFF000000 | color, width, 0, &hp);
            GdipDrawPath(_graphics, hp, path);
            GdipDeletePen(hp);
            GdipDeletePath(path);
        }
    }

    /// <summary>Draws only between two positions from left to right until <see cref="NoClip"/>.</summary>
    public void Clip(float from, float to) => GdipSetClipRect(_graphics, Px(from), 0, Math.Max(0, Px(to) - Px(from)), _h, 0);

    /// <summary>Draws everywhere again.</summary>
    public void NoClip() => GdipResetClip(_graphics);

    /// <summary>One line of normal text, in the middle of the given height.</summary>
    public void Text(string text, float x, float middle, float w, uint color, Align align = Align.Left) => Add(text, x, middle, w, _normal, color, align);

    /// <summary>One line of small text.</summary>
    public void Small(string text, float x, float middle, float w, uint color, Align align = Align.Left) => Add(text, x, middle, w, _small, color, align);

    /// <summary>One line of bolder text.</summary>
    public void Strong(string text, float x, float middle, float w, uint color, Align align = Align.Left) => Add(text, x, middle, w, _strong, color, align);

    void Add(string text, float x, float middle, float w, nint font, uint color, Align align)
    {
        RECT box = new() { L = Px(x), R = Px(x + w), T = Px(middle - 12), B = Px(middle + 12) };
        _texts.Add((text, box, font, color, align));
    }

    void Fill(int x, int y, int w, int h, float radius, uint color)
    {
        nint brush, path = Path(x, y, w, h, radius);
        GdipCreateSolidFill(0xFF000000 | color, &brush);
        GdipFillPath(_graphics, brush, path);
        GdipDeleteBrush(brush);
        GdipDeletePath(path);
    }

    static nint Path(float x, float y, float w, float h, float radius)
    {
        nint path;
        GdipCreatePath(FillModeWinding, &path);
        float d = 2 * Math.Clamp(radius, .01f, Math.Min(w, h) / 2); // a corner is a quarter of a circle this wide
        GdipAddPathArc(path, x, y, d, d, 180, 90);
        GdipAddPathArc(path, x + w - d, y, d, d, 270, 90);
        GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0, 90);
        GdipAddPathArc(path, x, y + h - d, d, d, 90, 90);
        GdipClosePathFigure(path);
        return path;
    }

    /// <summary>Swaps red and blue: Windows wants 0xBBGGRR, the app uses 0xRRGGBB.</summary>
    public static uint Bgr(uint c) => (c & 0xFF) << 16 | c & 0xFF00 | c >> 16 & 0xFF;

    /// <summary>Gives the picture and the fonts back to Windows.</summary>
    public void Free()
    {
        if (Dc == 0) return;
        SelectObject(Dc, _old);
        DeleteObject(_bitmap);
        DeleteDC(Dc);
        foreach (nint font in (ReadOnlySpan<nint>)[_normal, _small, _strong]) DeleteObject(font);
        foreach (nint font in _runFonts.Values) DeleteObject(font);
        _runFonts.Clear();
        Dc = 0;
        _w = _h = 0;
    }
}
