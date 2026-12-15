using Microsoft.Win32;

namespace UsageBubbles;

/// <summary>
/// The "Start with Windows" setting. Windows itself keeps it, in the current user's list of startup apps,
/// so the checkbox also follows changes made in Task Manager.
/// </summary>
static class Startup
{
    const string Name = "UsageBubbles";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Where Task Manager notes that a startup app was switched off.</summary>
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>Whether Windows will start the app at sign-in.</summary>
    public static bool IsOn
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(Name) == null) return false;
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            // an odd first byte means switched off in Task Manager
            return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
        }
    }

    /// <summary>Adds the app to the startup list or takes it off.</summary>
    public static void Set(bool on)
    {
        if (on == IsOn) return;
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) run.SetValue(Name, Command);
            else run.DeleteValue(Name, false);
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true);
            approved?.DeleteValue(Name, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }

    /// <summary>Corrects the startup entry after the .exe was moved.</summary>
    public static void FollowMove()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (run?.GetValue(Name) is string old && old != Command) run.SetValue(Name, Command);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
    }
}
