<div align="center">
  <img src="assets/icons/controller.png" alt="D2X" width="88" />
  <h1>D2X</h1>
  <p><strong>See the mapping in two circles. Switch outputs with a click. Idle at ~10–17 MB RAM.</strong></p>
  <p>A visual DualSense &amp; DualSense Edge mapper for Windows 11.<br />Headless daemon stays resident with zero WinUI overhead; the WinUI 3 panel launches on demand and exits cleanly when dismissed.</p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest">
      <img src="https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release&color=0078D4&style=flat-square" alt="Latest Release" />
    </a>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases">
      <img src="https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads&color=2EA44F&style=flat-square" alt="Downloads" />
    </a>
    <img src="https://img.shields.io/badge/Windows%2011-x64-0078D4?style=flat-square" alt="Windows 11 x64" />
    <img src="https://img.shields.io/badge/.NET%2010%20%7C%20WinUI%203-512BD4?style=flat-square" alt=".NET 10 WinUI 3" />
    <img src="https://img.shields.io/badge/Idle%20RAM-~10--17%20MB-107C10?style=flat-square" alt="Idle RAM ~10-17 MB" />
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml">
      <img src="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml/badge.svg" alt="CI" />
    </a>
  </p>

  <p>
    <a href="#install-and-upgrade"><strong>Stable download</strong></a> ·
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue">Previews</a> ·
    <a href="#panel-controls">Panel controls</a> ·
    <a href="docs/GUIDE.zh-CN.md">Guide (Chinese)</a> ·
    <a href="docs/RAM-OPTIMIZATION-REPORT.md">RAM Report</a> ·
    <a href="CHANGELOG.md">Changelog</a> ·
    <a href="README.md">简体中文</a>
  </p>

  <picture>
    <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/d2x-home-dark.png" />
    <img src="docs/images/01-orb-demo.gif" width="880" alt="Cross maps to Xbox A. Switch to DS4, then click the output circle to merge both circles in Direct mode." />
  </picture>

  <sub>Recorded in D2X with simulated input (top captions are demo overlays) · <a href="docs/images/d2x-home-dark.png">Dark screenshot</a> · <a href="docs/images/d2x-home.png">Light screenshot</a></sub>
</div>

<br />

## Why D2X?

<table>
  <tr>
    <td width="25%" valign="top">
      <strong>Ultra-Low Idle RAM</strong><br />
      Headless <code>D2X.exe</code> runs without WinUI (~10–17 MB private RAM). <code>D2X.UI.exe</code> launches on demand and exits <strong>3 seconds</strong> after returning to the tray, reclaiming 100% of WinUI 3 / XAML / D3D11 memory.
    </td>
    <td width="25%" valign="top">
      <strong>Two-Circle Mapping</strong><br />
      Upper-left shows physical input; lower-right shows active output. Scroll to switch between 6 outputs, click to toggle Direct mode, or scroll right over the tray icon without waking the UI.
    </td>
    <td width="25%" valign="top">
      <strong>Visual Profile Canvas</strong><br />
      Running apps appear as floating labels—click once to spawn a dedicated profile line with drag layout, label collision avoidance, middle-click tidy, and automatic switching.
    </td>
    <td width="25%" valign="top">
      <strong>Conflict &amp; Recovery Guards</strong><br />
      Backs up Steam settings before edits, and runs an isolated <code>--filter-guard</code> process to recover HidHide rules if the main app terminates unexpectedly.
    </td>
  </tr>
</table>

---

## Core Highlights & Live Demos

### 1. Read the mapping in two circles

The upper-left circle shows the physical controller’s input; the lower-right circle shows D2X’s output. The opening clip shows **× → A** on the default Xbox layout.

- **Scroll to switch**: Scroll over the **lower-right circle** or directly over the **system tray icon** (tray scrolling uses a lightweight native GDI+ toast and never launches the WinUI process).
- **Click for Direct mode**: Left-click the lower-right circle to merge both circles into a single ring for native DualSense passthrough; click again to restore the previous mapping.
- **Live Input check**: Open Live Input to inspect both mapping preview and submitted output.

### 2. Turn any running game into a dedicated profile

Unbound running apps float beside the canvas. **Click a game name** to grow a profile line with independent output mode and button remapping.

<table>
  <tr>
    <td align="center" width="50%">
      <img src="docs/images/03-quick-bind.gif" alt="Click a floating app name to create a profile line, with inline rename and delete on hover" /><br />
      <sub><strong>One-click binding</strong>: click a floating app name to create a profile; hover to rename or delete</sub>
    </td>
    <td align="center" width="50%">
      <img src="docs/images/02-profiles-physics.gif" alt="Drag profiles with automatic label avoidance and middle-click alignment" /><br />
      <sub><strong>Move labels, not bindings</strong>: free drag, collision avoidance, middle-click tidy, drag outside to delete</sub>
    </td>
  </tr>
</table>

**Auto-switch example (Direct by default, Xbox for one game)**:
1. Keep **Global Default** on **Direct** and set the game’s profile to **XInput**.
2. In **Profile Management**, set activation to **While running** (or foreground only).
3. Enable **Auto-switch** (or middle-click the output circle to see **Auto**). Launching the game switches to Xbox 360 and exiting restores Direct automatically.

### 3. Output wheel, quick tray panel & controller navigation

Switch output modes and rumble strength without leaving your game via a custom keyboard shortcut or **PS + Options** on the controller, or click the tray icon for the compact quick panel.

<table>
  <tr>
    <td align="center" width="66%">
      <img src="docs/images/05-output-wheel.gif" alt="Open the output wheel, scroll to adjust rumble, then click DS4" /><br />
      <sub><strong>Output wheel</strong>: custom shortcut or <code>PS + Options</code> to switch modes and rumble</sub>
    </td>
    <td align="center" width="34%">
      <img src="docs/images/d2x-compact.png" alt="Tray quick panel" /><br />
      <sub><strong>Tray quick panel</strong>: profiles, rumble &amp; microphone</sub>
    </td>
  </tr>
</table>

<details>
<summary><strong>Expand: Controller navigation demo</strong></summary>
<p align="center">
  <img src="docs/images/04-pad-nav.gif" width="820" alt="Navigating D2X panels and outputs directly with a controller" />
</p>
</details>

### 4. Per-game remapping with unified Fluent UI

Expand **Detailed Settings → Button Mapping**, verify the active profile name in the title, click the target button, and pick a replacement from the floating card.

<p align="center">
  <img src="docs/images/06-visual-polish.gif" width="840" alt="Status wave animation followed by button mapping and floating key picker" />
</p>

<sub>Static screenshots: <a href="docs/images/d2x-home.png">Light</a> · <a href="docs/images/d2x-home-dark.png">Dark</a> · <a href="docs/images/d2x-wheel.png">Output wheel</a> · <a href="docs/images/d2x-mapping.png">Button mapping</a></sub>

---

## Dual-Process Architecture & Measured RAM

Standard single-process WinUI 3 apps retain 100–200+ MB of private memory even when minimized to the tray. D2X splits the controller engine from the WinUI 3 UI host:

| State | Active Processes | Private RAM | Notes |
| --- | --- | ---: | --- |
| **Previous single-process baseline (tray idle)** | `D2X` + `--gamebar-monitor` | ~118.7–122.0 MiB | WinUI 3 / XAML / D3D11 cannot unload in-process |
| **New headless daemon (tray idle)** | `D2X.exe` only | **9.9–16.9 MiB** | Zero WinUI dependencies; `--gamebar-monitor` spawns only when Xbox output is active |
| **3s after closing panel to tray** | `D2X.UI.exe` auto-exits | **-88% to -92%** | Reclaims 100% of WinUI 3 / XAML / DComp / D3D11 memory |

> Reproducible benchmark script & breakdown: [scripts/Measure-Ram.ps1](scripts/Measure-Ram.ps1) · [docs/RAM-OPTIMIZATION-REPORT.md](docs/RAM-OPTIMIZATION-REPORT.md)

---

## Six Output Modes

| What the game needs | Output | Notes |
| --- | --- | --- |
| Xbox controller | **XInput** | Emulates an Xbox 360 controller |
| Native DualSense haptics & adaptive triggers | **Direct** | Native passthrough (depends on game & connection) |
| PlayStation layout | **DS4** / virtual **DS5 · DSE** | Virtual DS5 / DSE uses HIDMaestro (requires elevation) |
| Keyboard controls | **Keyboard** | Maps buttons, triggers and touchpad clicks to keys |

## Panel Controls

<details>
<summary><strong>Expand 6 common shortcuts (Mouse, Keyboard & Controller)</strong></summary>

| Action | Mouse | Keyboard | Controller |
| --- | --- | --- | --- |
| Switch panels | Click Quick / Full panel | — | `Options` |
| Switch outputs | Scroll over output circle or tray icon | — | `L1` / `R1` on home |
| Direct / restore mapping | Click output circle or single ring | — | — |
| Toggle auto-profiles | Middle-click output circle | — | — |
| Open output wheel | — | Assignable | `PS + Options` |
| Open quick panel | Click tray icon | Assignable | Assignable; `Fn` on DSE |

</details>

---

## Install and Upgrade

1. On **Windows 11 x64**, download `D2X-<version>-Setup.exe` from [Latest Release](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) (self-contained .NET 10 + Windows App SDK).
2. Use the first-run wizard to install **ViGEmBus** or **HidHide** as needed (skip and reopen from Device diagnostics at any time; Direct & Keyboard modes require no virtual controller driver).
3. Verify the installer’s **SHA-256** digest against the GitHub Release notes if Windows SmartScreen prompts.

## Development & Engineering Standards

<details>
<summary><strong>Project layout & maintainer docs</strong></summary>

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

- [Engineering Standards](docs/ENGINEERING-STANDARDS.md) · [UI/UX Audit Report](docs/UI-UX-AUDIT-REPORT.md) · [RAM Optimization Report](docs/RAM-OPTIMIZATION-REPORT.md) · [Build & Release Guide](docs/RELEASING.md)

</details>

<p align="center">
  <a href="docs/RELEASING.md">Build &amp; Release</a> ·
  <a href="docs/ENGINEERING-STANDARDS.md">Engineering Standards</a> ·
  <a href="https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose">Report a problem</a> ·
  <a href="THIRD-PARTY.txt">Third-party notices</a>
</p>
