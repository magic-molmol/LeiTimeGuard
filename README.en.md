# LeiTimeGuard · Auto-pause for LeiGod Game Accelerator

[简体中文](README.md) · [Releases](https://github.com/magic-molmol/LeiTimeGuard/releases) · [Privacy](PRIVACY.md) · [Disclaimer](DISCLAIMER.md)

LeiTimeGuard is an unofficial Windows tray utility for LeiGod Game Accelerator (雷神加速器). It detects boosted games and automatically requests a billing pause 30 seconds after the last monitored game closes. **Stopping acceleration alone may leave the timer running.** Verify the time control in LeiGod before leaving your PC.

## Get started

1. Use Windows 10 or 11 x64 with .NET Framework 4.8, Windows Simplified Chinese OCR and the Simplified Chinese LeiGod desktop client. The panel can use English. Button detection still expects Chinese text.
2. Download the Windows build from [Releases](https://github.com/magic-molmol/LeiTimeGuard/releases) when available. Extract the archive to a trusted folder and open **LeiTimeGuard.exe**. Auto-follow defaults to on. The first manual launch registers a windowless listener at sign-in. The dashboard and worker start with LeiGod. Turning off auto-follow stops the listener and removes the sign-in entry. Updates are checked only when you click Check updates.
3. Start LeiGod and launch the game you are accelerating. The panel runs as a standard user. The same executable may request elevation to interact with an elevated client. If you decline, check the protection status before relying on automation.
4. Confirm that the panel recognizes the correct running game. If it cannot match the game, try launching it from LeiGod. Unknown games may require manual pausing.
5. Exit the game. The default grace period is 30 seconds. Restarting during that interval cancels the countdown. Keep the client open and the desktop unlocked until you verify the result.

| LeiGod control | What to do |
| --- | --- |
| **暂停时长** · Pause time | Time may still be running. Pause manually if needed. |
| **开启时长** · Start time | The client shows a paused state. Do not click it to verify. |

The timer waits for all tracked games on this PC to exit. An unknown target or an interrupted client session may block an automatic pause. Client events and OCR are local evidence. Neither proves the server’s billing state. Pausing may interrupt acceleration on another device. If other devices need the same account, exit this tool and manage time manually.

By default the panel stays hidden when LeiGod starts. To show it automatically, enable **Show the panel when LeiGod starts** in Settings. Launch the EXE manually or double-click the tray icon to open it anytime.

The guard checks permissions when it finds the actual LeiGod window. If Windows requests elevation and you decline, protection stays off until you reconnect. After the countdown, the guard can restore a minimized or hidden client. It waits up to about six seconds for two stable readings of the pause button and checks for restarted games before clicking. If verification fails, check billing manually.

Closing the panel during protection hides it in the tray. Exiting LeiGod leaves only the listener. Quit guard stops protection for the current session. To uninstall, turn off auto-follow, then select **Settings → More settings → Delete app data and quit**, then remove the executable and any exported files. When migrating from the old two-executable version, stop the old monitor and disable its login shortcut first.

## Build and test

From the repository root in 64-bit Windows PowerShell, run `./build.ps1 -Test`. The application is written to `bin\LeiTimeGuard.exe`. The optional `./bin/Tests.exe --scan` command prints local game information. Do not post its raw output.

The automated tests cover recognition and state transitions with fixtures. They do not verify billing or guarantee compatibility with every client release. See [Security](SECURITY.md) for reporting guidance and [LICENSE](LICENSE) for distribution terms.
