<h1><img src="docs/icon.svg" width="30" alt=""> Usage Bubbles</h1>

See how much of your Claude, Codex and OpenCode limits you have used, in small circles that stay on top of your screen.

This tool is vibe coded: Claude made it. It turned out to be handy, so it is shared here for anyone to use.

![Four circles with waves inside. A drop falls in each time usage goes up.](docs/bubbles.webp)

## Download

Get [UsageBubbles.exe](https://github.com/VIOVNL/UsageBubbles/releases/latest/download/UsageBubbles.exe) and run it. There is nothing to install.

You need 64-bit Windows 10 or 11, and Claude Code, Codex or OpenCode signed in on the same PC. OpenCode needs a Go plan, because without one it has no limits to show.

Windows may warn you the first time, because the file is not signed. Choose **More info**, then **Run anyway**.

## Use

![A drawn Windows desktop with three circles grouped in the top right corner](docs/desktop.png)

- **Drag** a circle to move it.
- **Scroll** over it to make it bigger or smaller.
- **Hover** over a circle to see its square usage card: provider logo, a ticking clock, coloured percentage, the reset date and time in bold, the time left in plain words such as "3 days 2 hours 5 minutes remaining", and the 5-hour or monthly limit when the account has one. Limits the plan does not have stay out.
- **Right-click** it for everything else: more accounts, names, groups and settings. In **Settings** you can also hide the 5-hour limit or swap the 5-hour and weekly limits so the 5-hour one sits in the big circle.

The big circle is your weekly limit and the small one inside is your 5-hour limit. When a limit is full, you see the date and time it resets.

To add OpenCode, right-click a circle and choose **Add OpenCode account**.

![The square hover card for a circle, dark and light](docs/hover.png)

![Three circles in a group, dark and light](docs/group.png)

![The settings window, dark and light](docs/settings.png)

## Light on your PC

It is optimized to stay small and use very little.

| What | Uses |
|---|---|
| File size | 2.8 MB |
| Memory | about 7 MB |
| CPU | about 0.5% of one core |

Measured with two circles on screen. Claude Code, Codex or OpenCode also runs for a moment now and then to read your usage, which is not counted here.

## Good to know

- It asks the Claude Code, Codex and OpenCode programs on your PC for your usage, and sends nothing anywhere itself.
- Settings are saved in `.usage-bubbles` in your user folder.
- This is not an official Anthropic, OpenAI or OpenCode product.

[MIT licence](LICENSE). The logos come from [Lobe Icons](THIRD-PARTY-NOTICES.md).
