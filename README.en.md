<div align="center">
  <img src="assets/icons/controller.png" alt="D2X" width="88" />
  <h1>D2X</h1>
  <p><strong>See what your buttons do. Stay on the controller.</strong></p>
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

Press **×**. The upper-left circle shows your physical DualSense. The lower-right circle shows D2X’s output: **A** on the default Xbox layout. Click the output circle and the two merge into a single ring. In Direct mode, the game reads the physical controller. Click again to restore your previous mapping.

| Mouse button | Upper left · physical pad | Lower right · output |
| --- | --- | --- |
| Left | Test rumble | Switch between Direct and mapped output |
| Middle | Pause or resume | Toggle automatic profile selection |
| Right | Refresh running apps | Show or hide floating app names |

Scroll over the output circle or tray icon to cycle outputs. In Direct mode, middle-click the single ring to pause or resume. Live Input shows the mapping preview and what D2X submitted. Check in the game to see what it accepts.

## Turn a running game into a profile

Watch the small name in the upper right. It’s an app running without a profile. Click the name, or highlight it and press **×**. A line grows from the circles to the new profile. You can now remap buttons for that game alone.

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

Drag one profile toward another and watch the labels make room. Drop it on a circle and it slides back outside. With a profile focused, press **L2** to align it.

<p align="center">
  <img src="docs/images/02-profiles-physics.gif" width="800" alt="A nearby label moves aside. The dragged profile slides off the circles, then the profile lines align." />
</p>

Hover to rename a profile in place. The first click on the trash icon turns it red; the second confirms deletion. **Dropping a profile outside the window deletes it immediately.** You can undo this in profile management.

## Choose from six outputs

| What the game needs | Output |
| --- | --- |
| An Xbox controller | **XInput** emulates an Xbox 360 controller. |
| Native DualSense haptics or adaptive triggers | **Direct**. Support depends on the game and connection. |
| A PlayStation layout | **DS4**, or virtual **DS5 / DSE** with HIDMaestro. Virtual devices do not replace native support. |
| Keyboard input | **Keyboard** maps buttons, triggers and touchpad clicks to keys. |

## Keep the controller in your hands

Follow the glowing profile name. Press **R1** to switch to DS4, then **L1** to return to Xbox. Focus stays on the profile, so you can hold **R2** and drag it with the left stick.

| Control | Action |
| --- | --- |
| D-pad / left stick | Move the glowing focus indicator |
| × / ○ / △ | Confirm / back / options |
| L1 / R1 on the dashboard | Cycle output modes |
| Hold R2 and move the left stick on a profile | Drag the profile; release to place it |
| L2 on a profile | Snap to a nearby alignment point |
| PS + Options | Open the output wheel (default shortcut) |

<p align="center"><img src="docs/images/04-pad-nav.gif" width="760" alt="Move focus, switch outputs with the bumpers, drag with R2 and align with L2"></p>

### Switch output from the wheel

Press **PS + Options** and point the left stick at **DS4**, as shown below. Keep it there while you adjust rumble with the right stick and test with R1. Center the left stick to confirm or press ○ to cancel. Some games detect controllers only at launch. For those, switch first. The tray’s quick panel also lets you switch profiles and adjust rumble and microphone levels.

<p align="center">
  <img src="docs/images/05-output-wheel.gif" width="68%" alt="Select DS4, adjust rumble and center the stick to confirm">
  <img src="docs/images/d2x-compact.png" width="29%" alt="Tray quick panel">
</p>

### Remap just one game

Open the bottom arrow, then Button Mapping. Check the profile name in the title before choosing a target or listening for a physical button. The shield is optional: **you do not need controller hiding to remap buttons**. The green wave is feedback for the shield toggle. The demo opens the global default; select your game’s profile first to keep changes local to that game.

![Green wave followed by the mapping editor and button picker](docs/images/06-visual-polish.gif)

Static screenshots: [Light](docs/images/d2x-home.png) · [Dark](docs/images/d2x-home-dark.png) · [Wheel](docs/images/d2x-wheel.png) · [Button mapping](docs/images/d2x-mapping.png)

## Install and upgrade

Download the **D2X setup executable** under Assets, not the source archive. The package includes .NET 10 and the Windows App SDK. It offers to install missing ViGEmBus and HidHide drivers. Virtual DS5 and DSE require HIDMaestro and administrator privileges. Direct and Keyboard need no virtual controller driver. Connect one pad over USB or Bluetooth. If a button fires twice, check for duplicate mapping before enabling HidHide with the shield.

<details>
<summary>Upgrading from ControllerHelper 0.x?</summary>

Disable its login startup and exit it from the tray. Install D2X manually once: the old updater may not follow the repository rename. The installed version copies missing profiles and preferences without overwriting existing files. Portable Data folders, elevation, controller hiding and login startup are not imported. Remove the old app separately after checking your settings.

</details>

## Development

[Build and release](docs/RELEASING.md) · [Report a problem](https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose) · [Third-party notices](THIRD-PARTY.txt)

Include your app version, controller model, connection, output mode and reproduction steps. Review diagnostic archives for personal data before sharing.
