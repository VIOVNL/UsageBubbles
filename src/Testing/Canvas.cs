#if DEBUG
namespace UsageBubbles;

/// <summary>A picture in memory that trackers are drawn on and that is saved as a BMP file.</summary>
sealed unsafe class Canvas(int width, int height)
{
    readonly uint[] _pixels = new uint[width * height];

    /// <summary>Fills a rectangle with one colour, given as 0xAARRGGBB.</summary>
    public void Fill(int x, int y, int w, int h, uint color)
    {
        for (int row = y; row < y + h; row++) _pixels.AsSpan(row * width + x, w).Fill(color);
    }

    /// <summary>Makes everything transparent.</summary>
    public void Clear() => Array.Clear(_pixels);

    /// <summary>Puts a tracker's picture on top of what is there.</summary>
    public void Put(int x, int y, in View view, Picture picture, Liquid liquid, Rain rain)
    {
        var bits = new uint[view.W * view.H];
        fixed (uint* p = bits) picture.Fill(p, liquid, rain);
        for (int j = 0; j < view.H; j++)
            for (int i = 0; i < view.W; i++)
            {
                uint source = bits[j * view.W + i], rest = 255 - (source >> 24), result = 0;
                ref uint target = ref _pixels[(y + j) * width + x + i];
                for (int k = 0; k < 32; k += 8)
                    result |= Math.Min(255, (source >> k & 255) + (target >> k & 255) * rest / 255) << k;
                target = result;
            }
    }

    /// <summary>Writes a 32-bit BMP file with premultiplied transparency.</summary>
    public void Save(string path)
    {
        const int headers = 54;
        using var f = new BinaryWriter(File.Create(path));
        f.Write((ushort)0x4D42); // "BM"
        f.Write(headers + _pixels.Length * 4);
        f.Write(0);
        f.Write(headers);
        f.Write(40);
        f.Write(width);
        f.Write(-height); // negative means the first row is the top one
        f.Write((ushort)1);
        f.Write((ushort)32);
        f.Write(new byte[24]);
        foreach (uint c in _pixels) f.Write(c);
    }
}
#endif
