<div align="center">
  <img src="assets/icons/controller.png" alt="D2X" width="88" />
  <h1>D2X</h1>
  <p><strong>See the mapping in two circles. Switch outputs with a click.</strong></p>
  <p>A visual mapper for DualSense and DualSense Edge on Windows 11.<br>See input and output side by side, and save a controller layout for each game.</p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest">
      <img src="https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release&color=0078D4&style=flat-square" alt="Latest Release" />
    </a>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases">
      <img src="https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads&color=2EA44F&style=flat-square" alt="Downloads" />
    </a>
    <img src="https://img.shields.io/badge/Windows%2011-x64-0078D4?style=flat-square" alt="Windows 11 x64" />
    <img src="https://img.shields.io/badge/.NET%2010%20%7C%20WinUI%203-512BD4?style=flat-square" alt=".NET 10 WinUI 3" />
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml"><img src="https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
  </p>

  <p>
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases/latest"><strong>Stable download</strong></a> ·
    <a href="https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue">Previews</a> ·
    <a href="#panel-controls">Panel controls</a> ·
    <a href="docs/GUIDE.zh-CN.md">Guide (Chinese)</a> ·
    <a href="CHANGELOG.md">Changelog</a> ·
    <a href="README.md">简体中文</a>
  </p>

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/d2x-home-dark.png">
  <img src="docs/images/01-orb-demo.gif" width="880" alt="Cross maps to Xbox A. Switch to DS4, then click the output circle to merge the two circles in Direct mode.">
</picture>

<sub>Recorded in D2X with simulated input. The captions at the top are demo overlays.</sub>

</div>

## Read the mapping in two circles

The upper-left circle shows the physical controller’s input. The lower-right circle shows D2X’s output. The first few frames show **× → A** on the default Xbox layout.

Scroll over the **lower-right circle** to cycle outputs. Click it to merge both circles into one ring for Direct mode. Click again to restore the previous mapping. You can also scroll over the tray icon without opening the panel.

Live Input shows the mapping preview and what D2X submitted. Check in the game to see what it accepts.

## Turn a running game into a profile

Watch the small name in the upper right. It’s an app running without a profile. Click the name. A line grows from the circles to the new profile. You can now remap buttons for that game alone.

<p align="center">
  <img src="docs/images/03-quick-bind.gif" width="800" alt="A floating app name becomes a profile. Hovering over it reveals rename and delete controls." />
</p>

### Make the next switch automatic

Suppose you normally play in Direct mode, but one game needs an Xbox controller:

1. Set the global default to **Direct** and the game’s profile to **XInput**.
2. In profile management, keep the binding active **while the app is running**. Switching to chat won’t change the output.
3. Enable automatic switching in profile management. When both circles are visible, you can also middle-click the lower-right one. **Auto** means it’s on. Launching the game now selects Xbox 360. Closing it restores Direct if nothing else matches.

You can also follow just the foreground window. Choosing a profile manually turns automatic selection off. The circle briefly shows **Off**.

### Move a label without changing its mapping

Drag one profile toward another and watch the labels make room. Drop it on a circle and it slides back outside. To arrange all the profiles, **middle-click empty space in the profile area**.

<p align="center">
  <img src="docs/images/02-profiles-physics.gif" width="800" alt="A nearby label moves aside. The dragged profile slides off the circles, then the profile lines align." />
</p>

Hover over a name and click the pencil to rename it. Press Enter to save or Esc to cancel. The first click on the trash icon turns it red; the second confirms deletion. **Dropping a profile outside the window deletes it immediately.** You can undo this in profile management.

## Choose from six outputs

| What the game needs | Output |
| --- | --- |
| An Xbox controller | **XInput** emulates an Xbox 360 controller. |
| Native DualSense haptics or adaptive triggers | **Direct**. Support depends on the game and connection. |
| A PlayStation layout | **DS4**, or virtual **DS5 / DSE** with HIDMaestro. Virtual devices do not replace native support. |
| Keyboard input | **Keyboard** maps buttons, triggers and touchpad clicks to keys. |

## Output wheel: switch modes and adjust rumble

**Mouse and keyboard**

1. Go to **Settings → General → Global shortcuts**. Click the **Keyboard** cell for Output wheel, press an unused combination such as **Ctrl + Shift + O**, then click Save. There’s no default keyboard shortcut for the wheel.
2. Use your shortcut to open the wheel. Scroll to adjust rumble in steps of five percentage points. The center shows the current level.
3. Click **DS4** to apply the mode and rumble level together. Click the center to keep the current mode, or Cancel to discard changes.

**Controller**

By default, hold **PS + Options** until the wheel appears, then release both buttons. Point the left stick at **DS4** and hold it there. Move the right stick up or down to adjust rumble and press **R1** to test it. Let the left stick return to center to apply the change. To cancel, press **○** before releasing the stick.

Some games only detect controllers at launch. Switch before starting those games. For profiles, rumble and microphone levels, click the tray icon to open the quick panel shown on the right.

<p align="center">
  <img src="docs/images/05-output-wheel.gif" width="68%" alt="Open the wheel with a custom shortcut, scroll to adjust rumble, then click DS4">
  <img src="docs/images/d2x-compact.png" width="29%" alt="Tray quick panel">
</p>

### Remap just one game

Open the bottom arrow, then Button Mapping. Check the profile name in the title, click the target button, then choose its replacement. The demo opens the global default; select your game’s profile first to keep changes local to that game.

![Green wave followed by the mapping editor and button picker](docs/images/06-visual-polish.gif)

Static screenshots: [Light](docs/images/d2x-home.png) · [Dark](docs/images/d2x-home-dark.png) · [Wheel](docs/images/d2x-wheel.png) · [Button mapping](docs/images/d2x-mapping.png)

## Panel controls

Mouse and keyboard are the primary controls. Controller navigation is still a work in progress. **Assignable** means there’s no default binding. **—** means there’s no dedicated shortcut.

| Action | Mouse | Keyboard | Controller |
| --- | --- | --- | --- |
| Open quick panel | Click tray icon | Assignable | Assignable; Fn on Edge |
| Open full panel | Right-click tray → Full panel | Assignable | Assignable |
| Switch panels | Click Quick panel or Full panel | — | Options |
| Pause / resume | Middle-click input circle or single ring | Ctrl + Alt + F12 | Assignable |
| Test rumble on dashboard | Click input circle | — | — |
| Cycle outputs on home screen | Scroll over output circle or tray icon | — | L1 / R1 |
| Toggle Direct mode | Click output circle or single ring | — | — |
| Toggle automatic profiles | Middle-click output circle | — | — |
| Refresh / show or hide apps | Right-click input / output circle | — | — |
| Navigate controls | Move pointer | Tab / Shift + Tab | D-pad or left stick |
| Move freely | Move pointer | — | Hold □ and move left stick |
| Scroll a list | Scroll wheel | — | Right stick up/down |
| Hide full panel and return to game | — | — | ○ + △ |
| Activate a button | Click | Space when focused | × |
| Go back | Click Back or Close | Esc; Alt + ← on subpages | ○ |
| Bind a running app | Click floating app name | — | Focus name, then × |
| Move a profile | Drag with left button, release to place | Esc cancels drag | Focus, then hold R2 + left stick |
| Arrange profiles | Middle-click empty space in profile area | — | L2 on full panel home |
| Show rename and delete | Hover over profile name | — | Focus name, then △ |
| Save / cancel rename | Click away to save | Enter / Esc | × / ○ |
| Apply in profile manager | Double-click profile row | Enter on focused row | Tap □ on focused row |
| Profile options in manager | Right-click profile row | — | △ on focused row |
| Listen for input | Click Listen | — | Tap □ on a forward mapping row |
| Open output wheel | — | Assignable | PS + Options |
| Wheel: select mode | Click a mode to apply it | ← / ↑ previous, → / ↓ next | D-pad or aim left stick |
| Wheel: adjust rumble | Scroll up or down | — | Right stick up/down; R1 to test |
| Wheel: confirm / cancel | Click center / Cancel | Enter / Esc | × or release aimed stick / ○ |

In **Settings → General → Global shortcuts**, you can assign separate keyboard and controller shortcuts for pause, the quick panel, the full panel and the output wheel. Hold a single-button global controller shortcut for about half a second. The DualSense Edge (DSE) Fn shortcut needs to be enabled and the button must not be remapped. Keyboard commands inside the wheel require window focus.

## Install and upgrade

Download the **D2X setup executable** under Assets, not the source archive. The package includes .NET 10 and the Windows App SDK. It offers to install missing ViGEmBus and HidHide drivers. Virtual DS5 and DSE require HIDMaestro and administrator privileges. Direct and Keyboard need no virtual controller driver. Connect one pad over USB or Bluetooth. If a button fires twice, check for duplicate mapping before enabling global controller hiding (HidHide).

<details>
<summary>Upgrading from ControllerHelper 0.x?</summary>

Disable its login startup and exit it from the tray. Install D2X manually once: the old updater may not follow the repository rename. The installed version copies missing profiles and preferences without overwriting existing files. Portable Data folders, elevation, controller hiding and login startup are not imported. Remove the old app separately after checking your settings.

</details>

## Development

<details>
<summary>Project layout · Where should I start?</summary>

```text
D2X/
├── D2X.slnx                Open the solution in Visual Studio
├── Directory.Build.props   Shared build settings and target platform
├── src/D2X.Core/           Controller input, remapping, rumble and virtual output
├── winui/                  Desktop app, windows and application manifest
│   ├── Controls/           Reusable UI controls
│   ├── Views/              Panels and settings views
│   ├── Navigation/         Focus and gamepad navigation
│   └── Services/           Desktop integration and background services
├── assets/                 App icons, button prompts and tray icons
├── tests/                  Core, UI and release note tests
├── installer/              Installer build, isolated extraction and verification
├── scripts/                Icon generation, driver checks and release notes
├── docs/                   Guides, maintenance notes, demos and release history
├── vendor/                 Bundled dependencies and licenses
├── .github/                CI, releases, dependency updates and issue templates
├── CHANGELOG.md            Version history and manual release notes
└── THIRD-PARTY.txt         Third-party notices and credits
```

Start with [Mapping.cs](src/D2X.Core/Mapping.cs) for remapping or [Dashboard.xaml](winui/Dashboard.xaml) for the main panel. See the [build guide](docs/RELEASING.md) and [maintainer handbook](docs/D2X-维护操作手册.md) (in Chinese) for tests, PRs and releases.

</details>

[Build and release](docs/RELEASING.md) · [Report a problem](https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose) · [Third-party notices](THIRD-PARTY.txt)

Include your app version, controller model, connection, output mode and reproduction steps. Review diagnostic archives for personal data before sharing.
