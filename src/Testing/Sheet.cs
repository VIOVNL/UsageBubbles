#if DEBUG
namespace UsageBubbles;

/// <summary>Draws every state at several sizes in both themes, to compare before and after a change.</summary>
static class Sheet
{
    const int W = 1200, H = 580;

    /// <summary>Draws the sheet and saves it.</summary>
    public static void Write(string path)
    {
        var canvas = new Canvas(W, H);
        var now = DateTimeOffset.UtcNow;
        var zone = DateTimeOffset.Now.Offset;
        Reading Used(double week, double? five)
        {
            Limit? fiveHour = five is { } f ? new(f, new DateTimeOffset(2030, 12, 28, 23, 50, 0, zone)) : null;
            return new(ReadState.Ok, new(week, new DateTimeOffset(2030, 7, 20, 5, 30, 0, zone)), fiveHour, now);
        }
        Reading[] all =
        [
            Used(42, 84), Used(91, 12), Used(18, null), Used(100, 60), Used(56, 100),
            new(ReadState.SignedOut, null, null, now), new(ReadState.NoPlan, null, null, now), Reading.Empty
        ];

        foreach (bool dark in (bool[])[true, false])
        {
            int edge = dark ? 0 : W / 2, row = 10;
            canvas.Fill(edge, 0, W / 2, H, dark ? 0x12333Cu : 0xA9CBD3u);
            foreach (int size in (int[])[110, 76, 64, 48, 32, 24])
            {
                int x = edge + 10;
                foreach (var r in size == 110 ? all[..5] : size == 76 ? all[..7] : all)
                {
                    Put(x, row, new(size, size, 0, 0, size, size, Slice.Alone), r);
                    x += size + 6;
                }
                row += size + 12;
            }

            int groupX = edge + 10;
            foreach (var (slice, i) in new[] { (Slice.First, 0), (Slice.Middle, 1), (Slice.Last, 2) })
            {
                int left = slice == Slice.First ? 5 : 3, w = left + 64 + (slice == Slice.Last ? 5 : 3);
                Put(groupX, row, new(w, 74, left, 5, 64, 64, slice), all[i]);
                groupX += w;
            }

            void Put(int x, int y, View view, Reading r)
            {
                var provider = r.State == ReadState.NoPlan || r == all[4] ? Provider.OpenCode
                    : r.Five == null && r.Week != null ? Provider.Codex : Provider.Claude;
                var picture = new Picture();
                picture.Draw(view, new(provider, r, "Personal", new Settings(), dark, now));
                canvas.Put(x, y, view, picture, new Liquid(), new Rain());
            }
        }
        canvas.Save(path);
    }
}
#endif
