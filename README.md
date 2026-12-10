# FluentTube

A modern Windows desktop YouTube client built with **WinUI 3** and a **Rust** backend core, featuring **light and dark themes**, **YouTube account sign-in**, and **SponsorBlock** integration.

> **Status:** Experimental / Development release. Features, UI details, and stability are actively evolving, and **bugs or unexpected issues may occur during use**.

## Features

* **WinUI 3 UI & Theme Support:** Clean Windows 11 styling with **light and dark themes**, a top search and navigation bar, and a left navigation rail (**Home**, **Shorts**, **Subs**, **You**, and **Download**).

* **Rust Backend Core:** Powered by a **Rust** core for backend processing alongside the WinUI 3 desktop interface.

* **YouTube Account Sign-In:** Supports signing in to a YouTube account to access personalized content and account features.

* **SponsorBlock Integration:** Built-in **SponsorBlock** support to skip in-video sponsor segments for products or apps.

* **Feed, Channel & Playback Views:** Browse video grids, switch across channel tabs (**Videos**, **Playlists**, **About**, **Posts**), and watch videos with playback speed and resolution selectors, **Description**, **Comments**, and recommended videos.

## Downloads & Release Status

* **Experimental / Development Release:** Distributed as a portable build via **GitHub Releases** for early testing. Because this is an active development build, **issues and bugs may occur during use**—please report any problems you run into.

## Support the Developer

If you enjoy following FluentTube's development and want to support the developer toward a **Claude Pro** plan, you can contribute via the link below:

* **Ko-fi:** <https://ko-fi.com/j4ked3v>

## Development Notes & Credits

* Application code and implementation assistance were generated using **Claude Sonnet 5.5** (Free tier), with local testing, integration, and Windows packaging handled directly by the project author.

## Disclaimer

FluentTube is an independent third-party client project and is not affiliated with, endorsed by, or sponsored by YouTube or Google.

---

## System Requirements

* **Windows 11 21H2 (build 22000) or newer, 64-bit (x64) only** — Windows 11 gives the full WinUI 3 experience (Mica materials, rounded corners, modern shell integration) this app is built for.
* The download is a **portable single `.exe`** (`FluentTube.exe`): no installer, no runtime prerequisites. Just run it. Settings, cookies and caches live in `%LOCALAPPDATA%\FluentTube`. **Keep the file named `FluentTube.exe`** — WinUI locates its resource file (`.pri`) by the exe name, so renaming the download breaks startup with a XAML parse error. Put it in its own folder (e.g. `FluentTube\FluentTube.exe`).
* Optional: `yt-dlp` in `PATH` enables the yt-dlp based account feeds (recommendations, subscriptions) and the fallback video info path.

## Building from Source

```powershell
# Rust core (produces target\release\ytcore.dll)
cargo build --release

# App (WinUI 3, x64)
dotnet run -c Release -p:Platform=x64
```

`libmpv-2.dll` is expected at `..\libmpv\libmpv-2.dll` relative to this repo root (next to the folder the repo is cloned into); the project file copies it — and `ytcore.dll` — next to the exe automatically. The portable single-file build is produced by `.\build-portable.ps1`.

## GitHub Repository Description (Short)

Copy this short summary into the GitHub repository **About / Description** field (separate from the main README):

Experimental WinUI 3 + Rust YouTube desktop client for Windows with light/dark themes, YouTube sign-in, and SponsorBlock.
