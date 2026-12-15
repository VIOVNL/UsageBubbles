using System.Diagnostics;

namespace UsageBubbles;

/// <summary>Where accounts live on this PC, and how to start the programs that belong to them.</summary>
static class Accounts
{
    static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The folder a provider's program uses by itself.</summary>
    public static string Normal(Provider p) => Path.Combine(Profile, p == Provider.Claude ? ".claude" : ".codex");

    static string SignInName(Provider p) => p == Provider.Claude ? ".credentials.json" : "auth.json";

    /// <summary>
    /// The folders that hold a sign-in: the normal one, shown as null, its neighbours such as ".claude-work"
    /// and the ones made by this app.
    /// </summary>
    public static List<string?> Folders(Provider p)
    {
        List<string?> list = [];
        if (SignedIn(Normal(p))) list.Add(null);
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Profile, Path.GetFileName(Normal(p)) + "-*"))
            {
                if (SignedIn(d)) list.Add(d);
                else list.AddRange(Directory.EnumerateDirectories(d).Where(SignedIn));
            }
            if (Directory.Exists(Settings.Home))
                list.AddRange(Directory.EnumerateDirectories(Settings.Home, p.ToString().ToLowerInvariant() + "-*").Where(SignedIn));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;

        bool SignedIn(string folder) => File.Exists(Path.Combine(folder, SignInName(p)));
    }

    /// <summary>Makes an empty folder for another account.</summary>
    public static string NewFolder(Provider p)
    {
        for (int n = 2; ; n++)
        {
            string d = Path.Combine(Settings.Home, $"{p.ToString().ToLowerInvariant()}-{n}");
            if (Directory.Exists(d)) continue;
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>Finds the Claude Code or Codex program. Returns null when it isn't installed.</summary>
    public static string? Program(Provider p)
    {
        string name = p.ToString().ToLowerInvariant();
        string package = p == Provider.Claude ? @"node_modules\@anthropic-ai\claude-code" : @"node_modules\@openai\codex";
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Append(Path.Combine(Profile, ".local", "bin"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm"))
            .Where(Path.IsPathFullyQualified); // a relative one would depend on where the app was started

        foreach (var d in folders)
        {
            string exe = Path.Combine(d, name + ".exe"), inner = Path.Combine(d, package);
            if (File.Exists(exe)) return exe;
            // npm installs a script; the real program sits in its package
            if (!File.Exists(Path.Combine(d, name + ".cmd")) || !Directory.Exists(inner)) continue;
            try
            {
                if (Directory.EnumerateFiles(inner, name + ".exe", SearchOption.AllDirectories).FirstOrDefault() is { } found) return found;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    /// <summary>Points a program at one account, and drops variables that would make it use a different one.</summary>
    public static void Prepare(ProcessStartInfo info, Provider p, string? folder)
    {
        foreach (var k in info.Environment.Keys.Where(Foreign).ToArray()) info.Environment.Remove(k);
        if (folder != null) info.Environment[p == Provider.Claude ? "CLAUDE_CONFIG_DIR" : "CODEX_HOME"] = folder;
        info.Environment["DISABLE_AUTOUPDATER"] = "1";

        static bool Foreign(string k)
        {
            const StringComparison any = StringComparison.OrdinalIgnoreCase;
            return k.StartsWith("CLAUDE", any) || k.StartsWith("ANTHROPIC_", any) || k.Equals("CODEX_HOME", any) || k.Equals("OPENAI_API_KEY", any);
        }
    }

    /// <summary>Opens the provider's own sign-in in a console window. Returns false when its program isn't installed.</summary>
    public static bool SignIn(Provider p, string? folder)
    {
        if (Program(p) is not { } exe) return false;
        // the full path, so that a cmd.exe lying next to the app is never started instead
        string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe"), command = p == Provider.Claude ? "auth login" : "login";
        var info = new ProcessStartInfo(cmd, $"/s /c \"\"{exe}\" {command} & pause\"") { UseShellExecute = false, WorkingDirectory = Profile };
        Prepare(info, p, folder);
        Process.Start(info)?.Dispose();
        return true;
    }
}
