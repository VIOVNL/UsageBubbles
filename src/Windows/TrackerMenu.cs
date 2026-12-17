using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>The right-click menu of a tracker.</summary>
static unsafe class TrackerMenu
{
    /// <summary>With more trackers than this, "Group with" becomes a submenu.</summary>
    const int MaxGroupItems = 4;

    static readonly int[] Sizes = [32, 48, 72, 96, 128];

    /// <summary>Shows the menu at the mouse and carries out what was chosen.</summary>
    public static void Open(TrackerWindow t)
    {
        HoverCard.Hide();
        List<Action> actions = []; // an item's id is its place in this list, counted from 1
        nint menu = CreatePopupMenu();

        AddGrouping();
        foreach (var p in Enum.GetValues<Provider>()) AppendMenu(menu, MF_POPUP, AccountMenu(p), $"Add {p} account");
        Line(menu);
        AppendMenu(menu, MF_POPUP, SizeMenu(), "Size");
        Add(menu, "Rename...", () => _ = new RenameDialog(t));
        Add(menu, "Refresh now", () => { t.Source.ReadNow = true; Poller.CheckNow(); });
        Add(menu, t.Source.Current.State == ReadState.SignedOut ? "Sign in..." : "Sign in again...", () => App.SignIn(t));
        if (App.Trackers.Count > 1) Add(menu, "Remove this tracker", () => App.Remove(t));
        Line(menu);
        Add(menu, "Settings", SettingsDialog.Open);
        Add(menu, "Exit", () => PostQuitMessage(0));

        POINT at;
        GetCursorPos(&at);
        SetForegroundWindow(App.Window); // without this the menu would not close when clicking elsewhere
        int picked = TrackPopupMenuEx(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, at.X, at.Y, App.Window, 0);
        DestroyMenu(menu);
        if (picked > 0) actions[picked - 1]();

        void Add(nint to, string text, Action action, uint flags = 0)
        {
            actions.Add(action);
            AppendMenu(to, flags, actions.Count, text.Replace("&", "&&"));
        }

        static void Line(nint to) => AppendMenu(to, MF_SEPARATOR, 0, null);

        void AddGrouping()
        {
            bool grouped = t.Config.Group != 0;
            var others = App.Trackers.Where(o => o != t && (!grouped || o.Config.Group != t.Config.Group)).ToList();
            bool own = others.Count > MaxGroupItems;
            nint to = own ? CreatePopupMenu() : menu;
            foreach (var o in others) Add(to, (own ? "" : "Group with ") + o.Config.FullName, () => App.Group(t, o));
            if (own) AppendMenu(menu, MF_POPUP, to, "Group with");
            if (grouped) Add(menu, "Ungroup", () => App.Ungroup(t));
            if (others.Count > 0 || grouped) Line(menu);
        }

        nint AccountMenu(Provider p)
        {
            nint sub = CreatePopupMenu();
            var used = App.Trackers.Where(x => x.Config.Provider == p).Select(x => x.Config.Folder).ToList();
            var free = Accounts.Folders(p).Where(f => !used.Contains(f)).ToList();
            if (!used.Contains(null) && !free.Contains(null)) free.Insert(0, null);
            foreach (var f in free) Add(sub, App.FolderName(p, f), () => App.Add(p, f, t));
            if (free.Count > 0) Line(sub);
            Add(sub, "Sign in to another account...", () => App.AddAndSignIn(p, t));
            if (p != Provider.OpenCode) Add(sub, "Choose its folder...", () =>
            {
                if (PickFolder($"Choose the {p} settings folder for this account") is { } f) App.Add(p, f, t);
            });
            return sub;
        }

        nint SizeMenu()
        {
            nint sub = CreatePopupMenu();
            foreach (int size in Sizes) Add(sub, $"{size} px", () => t.Resize(size), t.Config.Size == size ? MF_CHECKED : 0);
            return sub;
        }
    }

    /// <summary>Asks for a folder with the Windows folder picker. Returns null when cancelled.</summary>
    static string? PickFolder(string title)
    {
        char* path = stackalloc char[1024];
        fixed (char* text = title)
        {
            var b = new BROWSEINFO { Owner = App.Window, Title = text, Display = path, Flags = BIF_RETURNONLYFSDIRS | BIF_NONEWFOLDERBUTTON };
            nint id = SHBrowseForFolder(&b);
            if (id == 0) return null;
            int ok = SHGetPathFromIDList(id, path);
            CoTaskMemFree(id);
            return ok != 0 ? new string(path) : null;
        }
    }
}
