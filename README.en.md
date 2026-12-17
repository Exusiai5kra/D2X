<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

**Control ControllerHelper directly with your gamepad.** Move the cursor with the left stick, scroll with the right, and change profiles, remap buttons or tune vibration without putting the controller down.

Use a DualSense or DualSense Edge in PC games that only recognize Xbox controllers. Switch to Direct for native PlayStation support.

Windows 11 x64　·　USB / Bluetooth　·　WinUI 3

[简体中文](README.md) · **English** · [What’s new in 0.1.0](CHANGELOG.md)

[**Download stable**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[Stable releases](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Afalse)　·　[Preview builds](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Atrue)　·　[Report an issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/dashboard-010.gif" alt="Live button prompts and output changes on the dashboard" width="940">

</div>

## Open the quick panel with your controller

In **软件设置 → 通用 → 手柄操作**, pick a modifier and a second button for the quick panel. For example, hold the touchpad click and press Create. Hold both briefly to open the panel and repeat to close it. The shortcut is optional and off by default. Unassigned Edge Fn buttons still work.

Press **Options** to switch panels. Continue navigating with the controller when a game recenters the pointer. If exclusive fullscreen hides the panel, try borderless mode.

## 0.1.0 · Switch output and tune rumble

<img src="docs/images/wheel-010.gif" align="right" width="40%" alt="Six modes around a live rumble meter">

Hold **PS + Options** until the wheel appears, then release the buttons.

| Control | Action |
| --- | --- |
| Point the left stick, then center it | Apply a mode |
| Move the right stick up or down | Adjust rumble |
| R1 | Test at the selected intensity |
| Circle | Cancel and restore previous settings |

You can also open **输出轮盘** from either panel or change the shortcut in General. In Direct mode the game can still read your buttons and controls native vibration.

<br clear="right">

## One controller, different games

<img src="docs/images/compact-010.png" align="right" width="35%" alt="Quick panel with six output choices">

**For XInput games**, connect via USB or Bluetooth and open the quick panel from the tray. Xbox 360 is the default. Check the actual output before starting the game.

**For native DualSense support**, choose Direct. To automate the switch, check the last foreground executable on the dashboard, click **一键绑定**, set that profile to Direct and enable automatic switching.

Click the upper-left disc to test vibration, or the lower-right disc to toggle Direct. Scroll over the discs to switch between Xbox, DS4, DS5, Direct, DSE and keyboard. A switch can reconnect the device.

<br clear="right">

The dashboard changes the **active profile** immediately. Use Profile Management to edit a different profile or add both a launcher and a game to one profile.

## Check a remap

Options switches panels. Move the cursor with the left stick, hold Square to disable snapping, and scroll with the right stick. Triangle + Circle dismisses the full panel.

<table>
<tr><td width="44%"><img src="docs/images/details.png" alt="Listen for a button in the quick panel"></td><td><img src="docs/images/log-010.png" alt="Physical and submitted buttons with timestamps"></td></tr>
<tr><td><b>Remap</b><br>Select an action, start listening, release the confirm button and press the physical button to assign.</td><td><b>Dashboard log</b><br>Each row pairs an input with a submitted output. Check in game to confirm it was received.</td></tr>
</table>

First launch shows an agreement and an optional illustrated tour. Reopen it under General. The animations use simulated input. The dual discs and wheel draw on [AkiR1n’s fork](https://github.com/AkiR1n/ControllerHelper/tree/405ac38485d2557ddf773af7a29d73097366221f).

## Test sticks and triggers

Open **摇杆与扳机 → 测试死区** to move the sticks without navigating. Press ○ or Esc to finish. In Direct mode you can see raw input and adjust settings for later. A game may still receive button presses. Pause conversion to stop reading input.

<img src="docs/images/axes.png" alt="Live stick positions, response curves and trigger travel in test mode" width="940">

## Installation and drivers

Runtimes are bundled. If you see the controller model but output is unavailable, check the warning below the mode selector and open **软件设置 → 设备诊断** (Device diagnostics).

> [!IMPORTANT]
> Setup installs **ViGEmBus** and **HidHide** if missing and may request Windows elevation. ViGEmBus is [retired](https://docs.nefarius.at/projects/ViGEm/End-of-Life/). DS5 and DSE require separate approval to install the HIDMaestro driver and trusted certificate, and administrator privileges to run. Uninstalling the app retains settings and standalone drivers. Follow your game's peripheral and third-party software policies.

## Updates and support

<img align="right" width="40%" src="docs/images/updates.png" alt="Startup options and global shortcuts in General">

Click the gear in the lower left and open **通用** (General) to change shortcuts or start the app at sign-in. The default shortcut to pause and resume is `Ctrl + Alt + F12`.

In **外观** (Appearance), change the font for both panels and adjust the background with Fill, Fit, Stretch, Tile, Center or Span.

In **关于** (About), you can check for updates or join the preview channel. The app checks at startup by default and asks before installing unless you enable automatic updates.

When [reporting a bug](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new), use **复制环境信息** to copy your system details. Include the game title and steps to reproduce the issue. Check any diagnostic ZIP before posting it publicly. It may contain logs and button presses.

Screenshots use simulated input. No personal profiles or logs are bundled.

<br clear="right">

## Build from source

On Windows 11 x64 with the .NET 10 SDK, run in PowerShell:

```powershell
dotnet restore winui --locked-mode
dotnet publish winui -c Release -o release --no-restore
.\release\ControllerHelper.exe
```

[Packaging and tests (Chinese)](docs/GUIDE.zh-CN.md) · [Release channels](docs/RELEASING.md) · [Notices](THIRD-PARTY.txt)
