#if DEBUG
namespace UsageBubbles;

/// <summary>The command line of debug builds. None of this is in the released .exe.</summary>
static class Testing
{
    /// <summary>
    /// Where test windows open, from USAGE_BUBBLES_PLACE=x,y. They then do not take the focus, so that tests can run on
    /// another screen without getting in the way. Null when it is not set.
    /// </summary>
    public static readonly POINT? Place = Environment.GetEnvironmentVariable("USAGE_BUBBLES_PLACE")?.Split(',') is [var x, var y]
        ? new POINT { X = int.Parse(x), Y = int.Parse(y) } : null;

    /// <summary>Runs a tool that needs no windows. Returns its exit code, or null when the app should start normally.</summary>
    /// <remarks>
    /// --test out.txt      checks the parts that need no account; the exit code is the number of failures<br/>
    /// --sheet out.bmp     draws every state at several sizes<br/>
    /// --shots folder      draws the pictures for the readme
    /// </remarks>
    public static int? Run(string[] args)
    {
        if (args.Length != 2) return null;
        switch (args[0])
        {
            case "--test":
                return Tests.Run(args[1]);
            case "--sheet":
                Sheet.Write(args[1]);
                return 0;
            case "--shots":
                Shots.Write(args[1]);
                return 0;
            default:
                return null;
        }
    }

    /// <summary>Starts a pretend user once the sample trackers are on the screen.</summary>
    /// <remarks>
    /// --demo --drag out.txt 1000   drags a tracker with a mouse that reports 1000 times a second and logs every frame<br/>
    /// --demo --use out.txt         raises and resets usage and logs what the circle shows<br/>
    /// --demo --settings            opens the settings window<br/>
    /// --demo --rename              opens the rename window
    /// </remarks>
    public static void Started(string[] args)
    {
        if (args is [_, "--drag", _, var rate])
        {
            Motion.Log = [];
            FakeDrag.Start(int.Parse(rate));
        }
        if (args is [_, "--use", var log]) FakeUse.Start(log);
        if (args is [_, "--settings"]) SettingsDialog.Open();
        if (args is [_, "--rename"]) _ = new RenameDialog(App.Trackers[0]);
    }

    /// <summary>Writes the log once the app ends.</summary>
    public static void Stopped(string[] args)
    {
        if (Motion.Log != null) File.WriteAllLines(args[2], Motion.Log);
    }
}
#endif
