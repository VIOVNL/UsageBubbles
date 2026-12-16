#if DEBUG
namespace UsageBubbles;

/// <summary>
/// Draws the circles for the readme's pictures. They are made in memory with sample numbers, so nothing on the screen
/// can end up in them.
/// </summary>
static class Shots
{
    const int Zoom = 2, Fps = 20, Frames = 110;

    /// <summary>One tracker in the picture.</summary>
    sealed class Actor
    {
        public required View View;
        public required Scene Scene;
        public required int X, Y;

        /// <summary>The frame in which its usage rises by one percent, if it does.</summary>
        public int Rises = -1;

        public readonly Picture Picture = new();
        public readonly Liquid Liquid = new();
        public readonly Rain Rain = new();
    }

    /// <summary>Saves the animation's frames and still pictures of groups.</summary>
    public static void Write(string folder)
    {
        Directory.CreateDirectory(folder);
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset week = new DateTime(2030, 7, 20, 5, 30, 0, DateTimeKind.Local), five = new DateTime(2030, 7, 18, 14, 0, 0, DateTimeKind.Local);
        Reading Used(double w, double? f) => new(ReadState.Ok, new(w, week), f is { } v ? new(v, five) : null, now);

        Animate(folder, "bubbles", 4 * 128 - 8, 120,
        [
            Alone(0, Provider.Codex, "Codex", Used(18, null), 8),
            Alone(128, Provider.Claude, "Personal", Used(42, 64), 34),
            Alone(256, Provider.OpenCode, "OpenCode", Used(76, 12), 60),
            Alone(384, Provider.Claude, "Studio", Used(100, null), -1)
        ], Frames);

        Group("group-dark", true, 72);
        Group("group-light", false, 72);
        Group("group-desktop", true, 64);

        void Group(string name, bool dark, int size)
        {
            int width = 0;
            List<Actor> group = [];
            foreach (var (slice, p, r) in new[]
                { (Slice.First, Provider.Claude, Used(42, 64)), (Slice.Middle, Provider.Codex, Used(18, null)), (Slice.Last, Provider.OpenCode, Used(76, 12)) })
            {
                int left = slice == Slice.First ? 5 : 3, w = left + size + (slice == Slice.Last ? 5 : 3);
                group.Add(new()
                {
                    X = width * Zoom, Y = 0, View = new(w * Zoom, (size + 10) * Zoom, left * Zoom, 5 * Zoom, size * Zoom, size, slice),
                    Scene = new(p, r, p.ToString(), new Settings(), dark, now)
                });
                width += w;
            }
            Animate(folder, name, width, size + 10, group, 1);
        }

        Actor Alone(int x, Provider p, string name, Reading r, int rises) => new()
        {
            X = x * Zoom, Y = 0, Rises = rises, View = new(120 * Zoom, 120 * Zoom, 0, 0, 120 * Zoom, 120, Slice.Alone),
            Scene = new(p, r, name, new Settings(), true, now)
        };
    }

    static void Animate(string folder, string name, int width, int height, List<Actor> actors, int frames)
    {
        const int steps = 3; // per frame, so the drops move as smoothly as in the app
        var canvas = new Canvas(width * Zoom, height * Zoom);
        List<Rain.Drop> landed = [];
        foreach (var a in actors) a.Picture.Draw(a.View, a.Scene);
        for (int i = 0; i < frames; i++)
        {
            canvas.Clear();
            foreach (var a in actors)
            {
                var reading = a.Scene.Reading;
                if (i == a.Rises)
                    a.Rain.Add(0, false, reading.Week!.Value with { Percent = reading.Week.Value.Percent + 1 }, 1, a.Picture.Main, a.Picture.Inner);
                for (int s = 0; s < steps; s++)
                {
                    a.Liquid.Flow(0, 0, a.View.Dip, 1f / Fps / steps);
                    a.Rain.Step(1f / Fps / steps, a.Liquid, a.Picture.Main, a.Picture.Inner, landed);
                }
                if (landed.Count > 0)
                {
                    a.Scene = a.Scene with { Reading = reading with { Week = landed[0].To } };
                    a.Picture.Draw(a.View, a.Scene);
                    landed.Clear();
                }
                canvas.Put(a.X, a.Y, a.View, a.Picture, a.Liquid, a.Rain);
            }
            canvas.Save(Path.Combine(folder, $"{name}-{i:000}.bmp"));
        }
    }
}
#endif
