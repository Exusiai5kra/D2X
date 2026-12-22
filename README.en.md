<div align="center">

<img src="assets/icons/controller.png" alt="D2X" width="84" />

# D2X

**DualSense / DualSense Edge on Windows 10 & 11 x64** — see what you press and what your game receives.<br />Switch outputs with two circles, group games by profile, turn sound into rumble or HD haptics, and tune USB polling.

<p>
  <a href="https://github.com/Exusiai5kra/D2X/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/Exusiai5kra/D2X?style=flat-square&amp;label=Release&amp;color=6554CB" /></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/License-MIT-16845B?style=flat-square" /></a>
  <img alt="Windows 10 / 11 x64" src="https://img.shields.io/badge/Windows%2010%20%2F%2011-x64-0078D4?style=flat-square" />
  <img alt="WinUI 3 / .NET 10" src="https://img.shields.io/badge/WinUI%203-.NET%2010-512BD4?style=flat-square" />
  <a href="docs/RAM-OPTIMIZATION-REPORT.md"><img alt="Idle daemon private memory: about 15 MB" src="https://img.shields.io/badge/Idle%20RAM-~15%20MB-16845B?style=flat-square" /></a>
</p>

[简体中文](README.md) · **English**　｜　[**Download stable**](https://github.com/Exusiai5kra/D2X/releases/latest) · [Previews](https://github.com/Exusiai5kra/D2X/releases) · [Changelog](CHANGELOG.md) · [Report an issue](https://github.com/Exusiai5kra/D2X/issues/new)

<table>
<tr>
  <td width="50%" align="center"><img src="docs/images/d2x-boost-wave.webp" alt="Two circles · A purple ripple confirms USB Boost" /><br /><strong>Two circles · A purple ripple confirms USB Boost</strong></td>
  <td width="50%" align="center"><img src="docs/images/d2x-wheel-actions.webp" alt="Output wheel · Test rumble on the left, take shortcuts on the right" /><br /><strong>Output wheel · Test rumble on the left, take shortcuts on the right</strong></td>
</tr>
<tr>
  <td width="50%" align="center"><img src="docs/images/d2x-feedback.webp" alt="Sound & feedback · Audio-driven rumble and Bluetooth HD haptics" /><br /><strong>Sound & feedback · Audio-driven rumble and Bluetooth HD haptics</strong></td>
  <td width="50%" align="center"><img src="docs/images/d2x-tray-pair.webp" alt="Quick panel and tray menu · About 15 MB idle" /><br /><strong>Quick panel and tray menu · About 15 MB idle</strong></td>
</tr>
</table>

<sub>Captured in D2X with simulated input. The panel and menu are shown side by side. This page tracks preview; stable releases may differ.</sub>

</div>

## Connect your controller

Connect via USB or Bluetooth. **If your game supports DualSense natively, leave Direct on and skip all drivers.** For an Xbox-only game, install ViGEmBus in the first-run wizard and select Xbox 360. Check the output on the right before starting the game.

<p align="center"><img src="docs/images/d2x-first-run.webp" width="560" alt="First-run wizard showing four optional drivers and their status" /></p>

The wizard lets you choose launch preferences and recheck installed drivers. Existing profiles skip it automatically. Reopen it under **Settings → Device diagnostics**. If D2X starts silently, click its tray icon to open the quick panel.

## Quick reference

| Goal | Action |
| --- | --- |
| Switch panels | Click Quick panel or Full panel. With controller navigation enabled, press `Options`. |
| Switch outputs | Scroll over the lower-right circle to cycle **five mapped outputs**. Scroll over the tray icon for **all six**, including Direct. Right-click the tray icon to open either panel, pause or quit. |
| Toggle Direct | Click the lower-right circle for Direct. Click the hollow ring to restore the last mapping. |
| Toggle automatic profiles | Middle-click the lower-right circle. With floating app names enabled, click an unbound app to add it to the active profile. The global default creates a separate profile instead. |
| Open the output wheel | Press `PS + Options` by default. Point the left stick at an output and release it to confirm. Press ○ to cancel. |
| Open the quick panel | Click the tray icon or assign a shortcut. DualSense Edge (DSE) users can also enable `Fn`. |

**USB Boost:** scroll up three notches over the upper-left circle or the Direct ring. Click the red circle to confirm. Scroll down three times and click to turn it off. Reverse direction or wait four seconds to cancel. Scrolling alone never changes the device.

## Six output modes

| Output | When to use it | Driver |
| --- | --- | --- |
| **Direct (default)** | Games with native PlayStation support read the physical controller. Feedback depends on the game and connection. | None |
| **Xbox 360 · XInput** | Games that expect an Xbox controller and ABXY buttons | ViGEmBus |
| **DualShock 4** | Games that recognize DS4 input or PlayStation prompts | ViGEmBus |
| **DualSense** | Games that need a virtual standard PS5 controller | HIDMaestro, administrator rights |
| **DualSense Edge** | Games that need a virtual DSE | HIDMaestro, administrator rights |
| **Keyboard** | Map buttons to keystrokes for keyboard-based games and shortcuts | No virtual gamepad driver |

Seeing double input? Check whether Steam Input or another mapper is also handling the controller. HidHide can hide the physical pad during mapping, but not in Direct. ViGEmBus is no longer maintained. HIDMaestro installation involves trusting a local signing certificate; review the prompt before you proceed.

## Playing across games

### 1 · See both sides of a mapping

The upper-left icon and color identify the physical controller. The lower-right circle shows the actual output: press **×** on your pad and the game can receive **A**. Switching again mid-animation reverses the ripple from its current position. Bind a launcher and its game to one profile without taking apps away from other profiles.

[Two circles in action](docs/images/01-orb-demo.gif) · [Quick binding](docs/images/03-quick-bind.gif) · [Arrange profile links](docs/images/02-profiles-physics.gif)

### 2 · Test rumble without putting down the controller

The wheel’s side buttons light up while held and act on release. Press **← / →** to test the left and right motors, or **↑ / ↓** to adjust rumble by 10 percentage points. **□** opens the quick panel, **△** opens the full panel, **×** adds an app and **○** discards both the output and rumble changes. [Basic wheel demo](docs/images/05-output-wheel.gif)

### 3 · USB polling is not the report rate

| USB controller | Boost targets | Polling intervals |
| --- | --- | --- |
| DualSense (DS5, Full-Speed) | 500 / 1000 Hz | 2 / 1 ms |
| DualSense Edge (High-Speed) | 2000 / 4000 / 8000 Hz | 0.5 / 0.25 / 0.125 ms |

Choose a target in Device diagnostics. First use requires confirmation to install the Microsoft-signed hidusbf driver. The controller briefly reconnects. Higher rates may increase CPU overhead. **Polling more often does not make the controller produce more reports.** In `USB · 1000 Hz · Boost 4000 Hz`, the first rate is measured; the second is the active USB polling target. The red tint fades away while the purple radar stays on.

<p align="center"><img width="48%" src="docs/images/d2x-boost-confirm.webp" alt="Red confirmation circles retain the E and A icons" /> <img width="48%" src="docs/images/d2x-boost-rate.webp" alt="The original colors return with Boost 4000 Hz in the status line" /></p>

### 4 · Feel a game that has no rumble support

In Sound & feedback, choose [audio from a bound app or the system mix](docs/images/d2x-audio-source.webp) per profile. Adjust the preset, sensitivity and threshold. Choose game audio to keep music and voice chat from triggering rumble.

Bluetooth mapping uses `0x31` for lights, rumble and adaptive triggers. It can also stream `0x32` HD haptics at 3 kHz from system audio. This is not a native PS5 haptic track. Unsupported long reports fall back to `0x31`. Enabling audio-driven rumble gives the profile’s selected source priority.

### 5 · Close the panel, keep playing

`D2X.exe` handles the controller and tray. `D2X.UI.exe` opens on demand and exits after about three idle seconds when the tray is available. **About 15 MB** is the [previously measured](docs/RAM-OPTIMIZATION-REPORT.md) idle daemon private memory after a UI session, not the total working set with the panel open. New configurations start silently with Steam Input compatibility protection and use HidHide if available. Changes to the Steam ignore list still require confirmation.

## Installed or portable?

| | Installed | Portable |
| --- | --- | --- |
| Start | Download `D2X-<version>-Setup.exe` from [Releases](https://github.com/Exusiai5kra/D2X/releases), not the source archive | Create an empty `portable.flag` beside `D2X.exe` in a complete published folder before launching |
| Settings | `%LOCALAPPDATA%\D2X` | A separate `Data\` folder per copy |
| Login and permissions | Can launch at sign-in. Only protected installations support one-time administrator authorization. | No login registration. Elevation is requested when needed. |

Portable settings are local, but drivers are system-wide. Exit the current instance from the tray before switching versions. [Installation and troubleshooting guide (Chinese)](docs/GUIDE.zh-CN.md)

## Build from source

Use Windows x64, the .NET 10 SDK and PowerShell. From the repository root, publish both projects into the same folder:

```powershell
dotnet restore D2X.slnx --locked-mode
dotnet test D2X.slnx -c Release --no-restore
dotnet publish winui/D2X.csproj -c Release --no-restore -o work/local
dotnet publish src/D2X.Daemon/D2X.Daemon.csproj -c Release --no-restore -o work/local
```

Start `work/local/D2X.exe`. For packaging, architecture and verification, see [Building and releasing](docs/RELEASING.md), [Engineering standards](docs/ENGINEERING-STANDARDS.md) and the [Maintenance handbook](docs/D2X-维护操作手册.md).

<details>
<summary>Project layout</summary>

```text
D2X/
├── D2X.slnx                    Visual Studio solution
├── Directory.Build.props       Shared build settings and target platform
├── src/
│   ├── D2X.Core/               Controller input, remapping, rumble, virtual output & IPC
│   └── D2X.Daemon/             Headless background daemon (D2X.exe, zero WinUI)
├── winui/                      On-demand WinUI 3 UI host (D2X.UI.exe)
│   ├── Controls/               Reusable controls (orb, wheel, floating cards)
│   ├── Views/                  Panels, settings views & ComponentGallery
│   ├── Navigation/             Focus, gamepad navigation & transitions
│   └── Services/               IPC client, tray & desktop integration
├── assets/                     App icons, button prompts & tray icons
├── tests/                      Core, zero-alloc hot-path, UI & release-note tests
├── installer/                  NSIS installer build (Build.ps1) & isolated verification (Verify.ps1)
├── scripts/                    RAM benchmark (Measure-Ram.ps1), driver checks & release notes
├── docs/                       Guides, engineering standards, UI/RAM reports & handbook
└── .github/workflows/          CI, Nightly preview & Release pipelines
```

</details>

## Credits and licensing

D2X's original code and documentation are available under the [MIT License](LICENSE). You may use, modify and distribute them, including commercially, provided you retain the copyright and permission notices in copies or substantial portions.

The dual circles, theme and four-channel haptics were adapted from [AkiR1n/ControllerHelper](https://github.com/AkiR1n/ControllerHelper/tree/405ac38485d2557ddf773af7a29d73097366221f). The layout takes inspiration from [DualFusion](https://github.com/AkiR1n/DualFusion).

The MIT grant does not cover third-party contributions, upstream portions of adapted code, icons, drivers or dependencies. See [third-party notices](THIRD-PARTY.txt) for sources, applicable terms and permissions that still need confirmation.
