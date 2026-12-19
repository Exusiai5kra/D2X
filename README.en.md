<div align="center">

<img src="assets/icons/controller.png" alt="D2X" width="84">

# D2X

[![Release](https://img.shields.io/github/v/release/ExusiaiSkraCovenant/D2X?label=Release)](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/ExusiaiSkraCovenant/D2X/total?label=Downloads)](https://github.com/ExusiaiSkraCovenant/D2X/releases)
![Windows 11 x64](https://img.shields.io/static/v1?label=Windows&message=11%20x64&color=0078D4)
[![CI](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml/badge.svg)](https://github.com/ExusiaiSkraCovenant/D2X/actions/workflows/ci.yml)

**DualSense and DualSense Edge profiles for Windows 11 x64.**

[Stable download](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) · [Previews](https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue) · [Guide (Chinese)](docs/GUIDE.zh-CN.md) · [Changelog](CHANGELOG.md) · [简体中文](README.md)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/d2x-home-dark.png">
  <img alt="D2X dashboard showing a DualSense Edge mapped to Xbox 360" src="docs/images/d2x-home.png" width="840">
</picture>

</div>

Keep Direct as your default and bind XInput to just the games that need it. Each binding can follow the focused window or stay active until the game exits. The two circles show the physical controller and actual output separately, so you can tell which mode took effect.

## Match the controller to the game

- **XInput** emulates an Xbox 360 controller. **Direct** releases the physical pad to games with native support.
- **DS4, DS5 and DSE** offer PlayStation layouts. DS5 and DSE require the optional HIDMaestro driver and elevation. Virtual devices do not provide native advanced haptics.
- **Keyboard** maps individual inputs to keys. Use a game-specific profile to avoid sending keys to unrelated windows.
- Switch outputs with L1 / R1 on the dashboard or bring up the wheel with PS + Options. Bind a game to switch automatically on focus or while it is running.

<p align="center">
  <img src="docs/images/d2x-compact.png" height="300" alt="Quick panel">
  <img src="docs/images/d2x-wheel.png" height="300" alt="Output wheel">
</p>

## Remap without putting the controller down

Open detailed settings using the arrow, then select Button Mapping. Navigate with the stick or D-pad, press × to confirm, ○ to go back and △ for options. Choose a target or listen for a physical button. Live Input distinguishes mapping previews from submitted output.

<details>
<summary>See the mapping editor</summary>

![Button mapping and target selector](docs/images/d2x-mapping.png)

</details>

## Install and upgrade

Download the **D2X setup executable** under Assets, not the source archive. The package includes .NET 10 and the Windows App SDK. It offers to install missing ViGEmBus and HidHide drivers. Connect one pad over USB or Bluetooth. Avoid running multiple mappers at once.

<details>
<summary>Upgrading from ControllerHelper 0.x?</summary>

Disable its login startup and exit it from the tray. Install D2X manually once: the old updater may not follow the repository rename. The installed version copies missing profiles and preferences without overwriting existing files. Portable Data folders, elevation, controller hiding and login startup are not imported. Remove the old app separately after checking your settings.

</details>

## Development

[Build and release](docs/RELEASING.md) · [Report a problem](https://github.com/ExusiaiSkraCovenant/D2X/issues/new/choose) · [Third-party notices](THIRD-PARTY.txt)

Include your app version, controller model, connection, output mode and reproduction steps. Review diagnostic archives for personal data before sharing.
