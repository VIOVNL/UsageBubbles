using static UsageBubbles.Native;

namespace UsageBubbles;

/// <summary>Asks for a tracker's new name.</summary>
sealed class RenameDialog : Dialog
{
    const int Ok = 1, Cancel = IDCANCEL, Name = 10, MaxLength = 40;
    readonly TrackerWindow _tracker;

    public RenameDialog(TrackerWindow tracker) : base("Rename tracker", 340, 100)
    {
        _tracker = tracker;
        nint box = Control("EDIT", tracker.Config.Name, WS_TABSTOP | ES_AUTOHSCROLL, Name, 28, 11, 284, 20);
        SendMessage(box, EM_LIMITTEXT, MaxLength, 0);
        Button("Cancel", Cancel, 146, 52, 82, 32);
        Button("Rename", Ok, 236, 52, 88, 32, BS_DEFPUSHBUTTON);
        SendMessage(box, EM_SETSEL, 0, -1);
        ShowNow(box);
    }

    protected override void Draw(Painter p, Palette c)
    {
        // the text box: a card whose bottom edge is in the accent colour
        p.Box(16, 4, 308, 34, 6, c.Accent);
        p.Box(16, 4, 308, 32, 6, c.Card, c.Line);

        p.Box(146, 52, 82, 32, 6, Hot == Cancel ? c.Line : c.Card, c.Line);
        p.Text("Cancel", 146, 68, 82, c.Ink, Align.Centre);
        if (Focused(Cancel)) p.Ring(146, 52, 82, 32, 6, c.Ink);

        p.Box(236, 52, 88, 32, 6, Hot == Ok ? Renderer.Lighter(c.Accent) : c.Accent);
        p.Strong("Rename", 236, 68, 88, c.OnAccent, Align.Centre);
        if (Focused(Ok)) p.Ring(236, 52, 88, 32, 6, c.Ink);
    }

    protected override void Command(int id)
    {
        if (id is not (Ok or Cancel)) return;
        string name = TextOf(Item(Name)).Trim();
        if (id == Ok && name.Length > 0 && !_tracker.Closed)
        {
            _tracker.Config.Name = name;
            SetWindowText(_tracker.Hwnd, _tracker.Config.FullName);
            _tracker.Paint();
            App.SaveSoon();
        }
        Close();
    }
}
