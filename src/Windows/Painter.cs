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
        Dc = 0;
    }
}
