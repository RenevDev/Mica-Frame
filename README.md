# Mica Frame

Native Windows 11 web-app studio (WinUI 3) & lightweight Rust WebView2 runtime.

## Features
- **Native Windows 11 Studio** (`RustyStudio`) built with WinUI 3 and Mica backdrop
- **Lightweight Rust WebView2 runtime** (`rusty-runtime`) with per-app profiles and DRM/PlayReady support
- **Mica Frame Store** powered by [RenevDev/Mica-Frame-Store](https://github.com/RenevDev/Mica-Frame-Store)
- **Built-in auto-updater** with **Release** (stable) and **Dev** (pre-release) channels
- **Standalone installer** (`mica-setup`) with Start Menu / Desktop shortcuts and clean uninstall

## Update Channels
- **Release**: stable tags (`v2.x.y`)
- **Dev**: pre-release tags (`v2.x.y-dev.N`)

Switch channels anytime in **Settings → About → Update channel**.

## Building the Installer
1. Build Rust binaries (`rusty-cli`, `rusty-runtime`, `rusty-installer`, `mica-setup`) in `--release` mode.
2. Publish/build `RustyStudio` in `Release` (`win-x64`).
3. Run `build-installer.ps1` to produce `dist/MicaFrame-Setup-<version>.exe`.
