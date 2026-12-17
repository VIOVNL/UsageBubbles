#if DEBUG
using System.Text;
using System.Text.Json;

namespace UsageBubbles;

/// <summary>Checks the parts that need neither an account nor a screen.</summary>
static class Tests
{
    static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1797300000);
    static readonly StringBuilder Log = new();
    static int _failures;

    /// <summary>Runs all checks, writes the results to a file and returns the number of failures.</summary>
    public static int Run(string path)
    {
        ReadsClaude();
        ReadsCodex();
        ReadsOpenCode();
        SurvivesDamage();
        RepairsSettings();
        HoverCardRemaining();
        SwapsLimits();
        LiquidSwings();
        DropsStartAnywhere();
        File.WriteAllText(path, Log.ToString());
        return _failures;
    }

    static void Same<T>(string what, T got, T want)
    {
        bool ok = Equals(got, want);
        if (!ok) _failures++;
        Log.AppendLine(ok ? $"ok    {what}" : $"FAIL  {what}: got {got}, wanted {want}");
    }

    static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    static void ReadsClaude()
    {
        var r = Parse("""
            {"subscription_type":"max","rate_limits":{
              "five_hour":{"utilization":37.4,"resets_at":"2026-12-15T09:00:00+00:00"},
              "seven_day":{"utilization":99.7,"resets_at":"2026-12-18T09:00:00Z"}}}
            """);
        Same("claude 5-hour", r.Five?.Shown, 37);
        Same("claude week is not rounded up to full", r.Week?.Shown, 99);
        Same("claude reset", r.Week?.Reset, new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        Same("claude signed out", Parse("""{"subscription_type":null,"rate_limits":null}""").State, ReadState.SignedOut);
        Same("claude busy", Parse("""{"subscription_type":"max","rate_limits":null}""").State, ReadState.Failed);

        r = Parse("""
            {"subscription_type":"max","rate_limits":{
              "seven_day":{"utilization":15,"utilization_precise":14.2,"resets_at":null}}}
            """);
        Same("claude tenths", (r.Week?.Shown, r.Week?.Level), (15, 14.2));
        Same("tenths that don't fit are ignored", new Limit(15, null, 3).Level, 15.0);
        Same("only a full limit is full", (new Limit(99.97, null).Level, new Limit(100, null, 99.6).Level), (99.9, 100.0));

        static Reading Parse(string text) => ClaudeSource.Parse(Json(text), Now);
    }

    static void ReadsCodex()
    {
        var r = Parse("""
            {"primary":{"usedPercent":8,"windowDurationMins":10080,"resetsAt":1797903653},
             "secondary":null}
            """);
        Same("codex weekly only", (r.Week?.Shown, r.Five == null), (8, true));
        r = Parse("""
            {"primary":{"usedPercent":100,"windowDurationMins":300,"resetsAt":1797303653},
             "secondary":{"usedPercent":40,"windowDurationMins":10080,"resetsAt":1797903653}}
            """);
        Same("codex both", (r.Week?.Shown, r.Five?.Shown), (40, 100));
        Same("reset time passed", r.Five?.At(Now.AddHours(2)).Shown, 0);

        string text = string.Join('\n', "cut off \"rate_limits\":{", Line("codex", 5), Line("codex", 9), Line("other", 77), "{\"x\":1}");
        byte[] file = Encoding.UTF8.GetBytes(text);
        Same("codex file, newest main limit", CodexSource.LastLimits(file)?.Week?.Shown, 9);
        Same("codex file, broken line only", CodexSource.LastLimits(file.AsSpan(0, 24)), null);

        static Reading Parse(string text) => CodexSource.Parse(Json(text), "usedPercent", "windowDurationMins", "resetsAt", Now);

        static string Line(string id, int percent)
        {
            string window = $$"""{"used_percent":{{percent}}.0,"window_minutes":10080,"resets_at":1797903653}""";
            string limits = $$"""{"limit_id":"{{id}}","primary":{{window}},"secondary":null}""";
            return $$$"""{"timestamp":"2026-12-15T02:41:00Z","payload":{"type":"token_count","rate_limits":{{{limits}}}}}""";
        }
    }

    static void ReadsOpenCode()
    {
        var r = Parse(Go(34, 12, 40));
        Same("opencode limits", (r.Five?.Shown, r.Week?.Shown, r.Month?.Shown), (34, 12, 40));
        Same("opencode reset", r.Week?.Reset, Now.AddDays(3));
        Same("opencode big circle is the week", r.Main(Now)?.Shown, 12);
        Same("opencode refuses before 100", Parse(Go(99, 12, 40).Replace("99,\"limited\":false", "99,\"limited\":true")).Five?.Shown, 100);
        r = Parse(Go(0, 50, 100));
        Same("opencode month used up", (r.Main(Now)?.Shown, r.Main(Now)?.Reset), (100, Now.AddDays(20)));
        Same("opencode month over", r.Main(Now.AddDays(21))?.Shown, 0);
        Same("opencode signed out", Parse("""{"location":{},"data":null}""").State, ReadState.SignedOut);
        Same("opencode without a plan", Parse("""{"data":{"workspace":{"id":"x"},"budgets":[]}}""").State, ReadState.NoPlan);
        Same("opencode error", Parse("""{"_tag":"ServiceUnavailableError","message":"x"}""").State, ReadState.Failed);

        static Reading Parse(string text) => OpenCodeSource.Parse(Json(text), Now);

        static string Go(int rolling, int weekly, int monthly) =>
            $$$"""{"location":{},"data":{"go":{"rolling":{{{Meter(rolling, 0.1)}}},"weekly":{{{Meter(weekly, 3)}}},"monthly":{{{Meter(monthly, 20)}}}},"budgets":[]}}""";

        static string Meter(int percent, double days) =>
            $$"""{"percent":{{percent}},"limited":false,"resetsAt":{{Now.AddDays(days).ToUnixTimeMilliseconds()}}}""";
    }

    /// <summary>Damaged numbers count as a failed read: the app keeps running and keeps the last good numbers.</summary>
    static void SurvivesDamage()
    {
        const string good = """{"primary":{"used_percent":8,"window_minutes":10080,"resets_at":1797903653}}""";
        foreach (var (what, from, to) in new[]
            { ("impossible reset time", "1797903653", "99999999999999"), ("reset time that is no whole number", "1797903653", "1.5"),
              ("length that is no whole number", "10080", "1e99"), ("percentage that is text", ":8", ":\"8\"") })
        {
            string bad = good.Replace(from, to);

            var account = new FakeAccount { Answer = good };
            account.Tick(Now);
            account.Answer = bad;
            account.ReadNow = true;
            account.Tick(Now.AddMinutes(1));
            Same($"damaged answer, {what}", (account.Current.State, account.Current.Week?.Shown), (ReadState.Failed, 8));

            // the same in a session file, followed by a good line; without a sign-in no program is started
            string folder = Directory.CreateTempSubdirectory("UsageBubbles").FullName;
            try
            {
                string file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "sessions")).FullName, "rollout-1.jsonl");
                File.WriteAllText(file, "{}\n");
                using var codex = new CodexSource(folder);
                codex.Tick(Now);
                File.AppendAllText(file, Line(bad));
                codex.Tick(Now);
                File.AppendAllText(file, Line(good));
                codex.Tick(Now);
                Same($"damaged session file, {what}", codex.Current.Week?.Shown, 8);
            }
            finally { Directory.Delete(folder, true); }
        }

        static string Line(string limits) => $$$"""{"timestamp":"2026-12-15T02:41:00Z","payload":{"rate_limits":{{{limits}}}}}""" + "\n";
    }

    /// <summary>An account whose program gives the answer it is told to.</summary>
    sealed class FakeAccount() : Source("")
    {
        public string Answer = "";
        protected override string ActivityFolder => "";
        protected override string SignInFile => "none";
        protected override Reading ReadAccount(DateTimeOffset now) =>
            CodexSource.Parse(Json(Answer), "used_percent", "window_minutes", "resets_at", now);
    }

    static void RepairsSettings()
    {
        var s = new Settings { OrangeFrom = 80, RedFrom = 50, UpdateSeconds = 0, Trackers = null! };
        s.Fix();
        Same("settings out of range", (s.OrangeFrom, s.RedFrom, s.UpdateSeconds), (80, 81, 1));
        Same("settings without trackers", s.Trackers.Count, 0);

        s = JsonSerializer.Deserialize("""{"Trackers":[null,{"Name":null}]}""", SettingsJson.Default.Settings)!;
        s.Fix();
        Same("settings with an empty tracker and one without a name", (s.Trackers.Count, s.Trackers[0].Name), (1, ""));
    }

    /// <summary>The hover card's countdown reads in full words and leaves out units that are zero.</summary>
    static void HoverCardRemaining()
    {
        Same("hover card: remaining time in full words",
            HoverCard.Remaining(TimeSpan.FromDays(3) + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(5), out bool resetting),
            "3 days 2 hours 5 minutes remaining");
        Same("hover card: future time is not resetting now", resetting, false);
        Same("hover card: singular units",
            HoverCard.Remaining(TimeSpan.FromDays(1) + TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1), out _),
            "1 day 1 hour 1 minute remaining");
        Same("hover card: zero minutes are omitted",
            HoverCard.Remaining(TimeSpan.FromDays(6) + TimeSpan.FromHours(23), out _),
            "6 days 23 hours remaining");
        Same("hover card: under a minute", HoverCard.Remaining(TimeSpan.FromSeconds(30), out _), "less than a minute remaining");
        Same("hover card: past reset says resetting now", HoverCard.Remaining(TimeSpan.FromSeconds(-5), out bool past), "resetting now");
        Same("hover card: past reset flagged", past, true);
    }

    /// <summary>Swapping puts the 5-hour limit in the big circle and the weekly one in the small bubble inside it.</summary>
    static unsafe void SwapsLimits()
    {
        var now = Now;
        var reading = new Reading(ReadState.Ok, new Limit(42, now.AddDays(3)), new Limit(84, now.AddHours(4)), now);
        var view = new View(120, 120, 0, 0, 120, 120, Slice.Alone);
        var bits = new uint[120 * 120];

        (double Main, double Inner) Levels(bool swap, bool showFive = true)
        {
            Bowl main, inner;
            var settings = new Settings { SwapLimits = swap, ShowFiveHour = showFive };
            fixed (uint* p = bits)
                Renderer.Draw(p, view, new Scene(Provider.Claude, reading, "Test", settings, true, now), false, out main, out inner);
            return (Math.Round(main.Level), Math.Round(inner.Level));
        }

        Same("swap: weekly big, 5-hour inside by default", Levels(false), (42.0, 84.0));
        Same("swap: 5-hour big, weekly inside", Levels(true), (84.0, 42.0));
        Same("swap: hidden 5-hour keeps weekly big", Levels(true, false), (42.0, 0.0));

        Bowl main1, inner1, main2, inner2;
        var fiveOnly = reading with { Week = null };
        fixed (uint* p = bits)
            Renderer.Draw(p, view, new Scene(Provider.Claude, fiveOnly, "Test", new Settings { SwapLimits = true }, true, now), false, out main1, out inner1);
        Same("swap: 5-hour-only account stays in the big circle", (Math.Round(main1.Level), inner1.R), (84.0, 0f));

        var weekOnly = reading with { Five = null };
        fixed (uint* p = bits)
            Renderer.Draw(p, view, new Scene(Provider.Claude, weekOnly, "Test", new Settings { SwapLimits = true }, true, now), false, out main2, out inner2);
        Same("swap: weekly-only account stays in the big circle", (Math.Round(main2.Level), inner2.R), (42.0, 0f));

        Same("swap: hover card shows 5-hour first", string.Join("/", HoverCard.Limits(reading, now, true).Select(l => l.Label)), "5-hour/Weekly");
        Same("swap: hover card keeps weekly first by default", string.Join("/", HoverCard.Limits(reading, now, false).Select(l => l.Label)), "Weekly/5-hour");
        var openCode = reading with { Month = new Limit(40, now.AddDays(20)) };
        Same("swap: monthly stays in front of the swapped pair", string.Join("/", HoverCard.Limits(openCode, now, true).Select(l => l.Label)), "Monthly/5-hour/Weekly");

        var saved = JsonSerializer.Deserialize("""{"SwapLimits":true}""", SettingsJson.Default.Settings)!;
        Same("swap: setting is saved", saved.SwapLimits, true);
    }

    /// <summary>The lean in degrees of the front layer, the back layer and the 5-hour bubble must match the approved prototype.</summary>
    static void LiquidSwings()
    {
        Drag("slow", 48, 200, 1.2f, (1.5, 1.2, 1.3));
        Drag("normal", 48, 300, .6f, (8.7, 6.1, 7.2));
        Drag("fast", 48, 400, .35f, (17.2, 10.6, 16.2));
        Drag("flick", 96, 300, .18f, (9.4, 5.5, 9.8));

        static void Drag(string what, int size, float distance, float seconds, (double, double, double) want)
        {
            const int fps = 60;
            var liquid = new Liquid();
            float x = 0, front = 0, back = 0, inner = 0, rest = 0;
            for (int i = 1; i < 8 * fps; i++)
            {
                float u = Math.Clamp((float)i / fps / seconds, 0, 1), to = distance * u * u * u * (10 - 15 * u + 6 * u * u);
                liquid.Flow(to - x, 0, size, 1f / fps);
                x = to;
                front = Math.Max(front, Math.Abs(liquid.Layers[0].Angle));
                back = Math.Max(back, Math.Abs(liquid.Layers[1].Angle));
                inner = Math.Max(inner, Math.Abs(liquid.Layers[2].Angle));
                if (liquid.Busy) rest = (float)i / fps - seconds;
            }
            bool near = Near(front, want.Item1) && Near(back, want.Item2) && Near(inner, want.Item3);
            Same($"liquid, {what} drag, at rest after {rest:0.0} s", near && rest < 4, true);
        }

        static bool Near(float radians, double degrees) => Math.Abs(radians * 180 / Math.PI - degrees) < .7;
    }

    static void DropsStartAnywhere()
    {
        Bowl inner = new() { Cy = 70, R = 20, Edge = 24, Tall = 1, Level = 50 };
        From("open circle", 35, default);
        From("nearly empty", 2, default);
        From("beside the 5-hour bubble", 42, inner);
        From("above the 5-hour bubble", 80, inner);

        static void From(string what, float level, in Bowl inner)
        {
            const int count = 2000;
            Bowl main = new() { Cy = 50, R = 47, Edge = 49.5f, Tall = 1, Level = level };
            var starts = new float[count];
            for (int i = 0; i < count; i++) starts[i] = Rain.Start(main, inner, 3.8f);
            double left = starts.Count(x => x < 0) / (double)count;
            bool spread = starts.Distinct().Count() > count * .9 && left is > .3 and < .75;
            Same($"drops start all over, {what} ({starts.Min():0} to {starts.Max():0})", spread, true);
        }
    }
}
#endif
