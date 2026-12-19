<div align="center">

<img src="assets/icons/controller.png" alt="D2X" width="84">

# D2X

**DualSense and DualSense Edge profiles for Windows 11 x64.**

[Stable download](https://github.com/ExusiaiSkraCovenant/D2X/releases/latest) · [Previews](https://github.com/ExusiaiSkraCovenant/D2X/releases?q=prerelease%3Atrue) · [Changelog](CHANGELOG.md) · [简体中文](README.md)

![D2X dashboard showing a DualSense Edge mapped to Xbox 360](docs/images/d2x-home-dark.png)

</div>

## Match the controller to the game

- **XInput** emulates an Xbox 360 controller. **Direct** releases the physical pad to games with native support.
- **DS4, DS5 and DSE** offer PlayStation layouts. DS5 and DSE require the optional HIDMaestro driver and elevation. Virtual devices do not provide native advanced haptics.
- **Keyboard** maps individual inputs to keys. Use a game-specific profile to avoid sending keys to unrelated windows.
- Switch outputs with L1 / R1 on the dashboard or bring up the wheel with PS + Options. Bind a game to switch automatically on focus or while it is running.

<p align="center">
  <img src="docs/images/d2x-compact.png" height="300" alt="Quick panel">
  <img src="docs/images/d2x-wheel.png" height="300" alt="Output wheel">
</p>

## Install and upgrade

Download the **D2X setup executable** under Assets, not the source archive. The package includes .NET 10 and the Windows App SDK. It offers to install missing ViGEmBus and HidHide drivers. Connect one pad over USB or Bluetooth. Avoid running multiple mappers at once.

**Upgrading from ControllerHelper 0.x?** Disable its login startup and exit it from the tray. Install D2X manually once: the old updater may not follow the repository rename. The installed version copies missing profiles and preferences without overwriting existing files. Portable Data folders, elevation, controller hiding and login startup are not imported. Remove the old app separately after checking your settings.

## Development

[Build and release](docs/RELEASING.md) · [Report a problem](https://github.com/ExusiaiSkraCovenant/D2X/issues/new) · [Third-party notices](THIRD-PARTY.txt)

Include your app version, controller model, connection, output mode and reproduction steps. Review diagnostic archives for personal data before sharing.
