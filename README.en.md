<div align="center">

<img src="src/controller.png" width="76" alt="ControllerHelper">

# ControllerHelper

I only had a PS5 controller, and a few PC games I wanted to play only recognized Xbox controllers. I wrote ControllerHelper so I could use my DualSense in those games. It also works with the DualSense Edge.

Windows 11 x64　·　USB / Bluetooth　·　WinUI 3

[简体中文](README.md) · **English** · [What’s new in 0.0.6](CHANGELOG.md#english)

[**Download stable**](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases/latest)　·　[Stable releases](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Afalse)　·　[Preview builds](https://github.com/ExusiaiSkraCovenant/ControllerHelper/releases?q=prerelease%3Atrue)　·　[Report an issue](https://github.com/ExusiaiSkraCovenant/ControllerHelper/issues/new)

<img src="docs/images/mapping.png" alt="Full panel with grouped Xbox and PlayStation button mappings" width="940">

</div>

## Getting started

<img src="docs/images/compact.png" align="right" width="34%" alt="Quick panel showing Xbox connected">

Open the quick panel from the system tray and connect your controller over USB or Bluetooth. Once you see **Xbox 已连接** (Xbox connected), start the game. A fresh install emulates an Xbox 360 controller through XInput. You can leave the default profile alone.

| In-game prompt | A | B | X | Y |
| --- | --- | --- | --- | --- |
| PS5 button | × | ○ | □ | △ |

For games with native DualSense support, choose **直连** (Direct). If one press moves the cursor twice, check whether Steam Input or another mapper is also active. The app UI is in Simplified Chinese.

<br clear="right">

## Use one profile for several apps

Keep Xbox as your global default. For a game with native DualSense support, open **方案管理** (Profiles), create a profile for the game and choose **直连**. Select **添加应用** to add its launcher or a second executable. Unlinking either app keeps your mappings. With automatic switching enabled, closing both returns you to the global profile if no other profile matches.

<img src="docs/images/profiles.png" width="940" alt="Two executables linked to one Direct profile, each with its own Unlink button">

The dashboard separates **编辑方案** (the profile you are editing) from **当前生效** (the active profile). Use the latter to activate a profile manually. The bottom-right status shows the actual output. Customize the dashboard to keep logs, dead zones or shortcuts in view.

## Remap without putting the controller down

Press **Options** to switch panels, **Create** to toggle the sidebar and **L1 / R1** to change pages. On Edge, an unassigned Fn button can open the quick panel. Navigate with the D-pad, press × to confirm and ○ to go back.

In **按键映射**, select an output and press □ to listen for a physical button. If it already has a mapping, choose whether to swap or share it. You can also configure holds and chords. Use **体感与触控** for touchpad mouse and gyro controls.

<table>
<tr><td width="50%"><img src="docs/images/details.png" alt="Listen or pick a source in the quick panel"></td><td width="50%"><img src="docs/images/log.png" alt="Physical input and mapped output"></td></tr>
<tr><td><b>Quick remap</b><br>Release Confirm before pressing the new button.</td><td><b>Check the result</b><br>The log compares physical input and submitted output. It cannot confirm receipt by the game.</td></tr>
</table>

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
