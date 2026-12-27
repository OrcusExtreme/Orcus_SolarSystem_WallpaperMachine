# Orcus SolarSystem WallpaperMachine

A live Windows 11 desktop wallpaper that renders the real-time positions of our Solar System **behind your desktop icons**. Planetary positions are calculated from NASA JPL Horizons ephemeris data (with offline Keplerian propagation fallback), and hovering or clicking any celestial body brings up live telemetry, physical specs, orbital elements, and spacecraft mission history.

<p align="center">
  <img src="docs/images/solar-system-en.png" alt="Orcus SolarSystem WallpaperMachine rendering the eight planets in true linear scale using WebGL2" width="100%">
</p>

> **Current Version**: `0.1.1` (source; latest git tag: `v0.1.0`) · **Platform**: Windows 11 (x64) · **Languages**: English & Korean
>
> Release binaries are **unsigned**. See the [v0.1.1 Release Notes](docs/RELEASE_NOTES_v0.1.1.md) *(Korean)* for what changed and SHA-256 hashes, the [v0.1.0 Release Notes](docs/RELEASE_NOTES_v0.1.0.md) *(Korean)* for full release details, and the [Release Checklist](docs/RELEASE_CHECKLIST.md) *(Korean)* for build verification, measurements, and items pending manual verification.

---

## Table of Contents

- [Highlights](#highlights)
- [Screenshots](#screenshots)
- [Celestial Catalog](#celestial-catalog)
- [Requirements](#requirements)
- [Getting Started](#getting-started)
- [Controls & Usage](#controls--usage)
- [Settings Overview](#settings-overview)
- [Architecture](#architecture)
- [Resource Usage & Performance](#resource-usage--performance)
- [Building from Source](#building-from-source)
- [Troubleshooting & Recovery](#troubleshooting--recovery)
- [Uninstalling](#uninstalling)
- [Network & Privacy](#network--privacy)
- [Known Limitations](#known-limitations)
- [Data Sources & Attribution](#data-sources--attribution)
- [Documentation](#documentation)

---

## Highlights

- **Real-time astronomical accuracy** — Fetches state vectors from **NASA JPL Horizons** (`ssd.jpl.nasa.gov`), interpolates them smoothly with Hermite interpolation, and caches them locally in SQLite. Offline or outside the cached window, it seamlessly falls back to Keplerian orbital element propagation and labels the value as approximate (`Approx`).
- **Non-intrusive desktop integration** — Embeds behind `SHELLDLL_DefView` using Windows `WS_EX_LAYERED` composition (compatible with Windows 11 25H2 Raised desktop topology and 23H2 Legacy fallback). Mouse input is **observed passively via Raw Input** without blocking or stealing desktop input—icon selection, dragging, marquee box-select, `Ctrl`+Wheel icon resizing, and right-click context menus continue to work normally.
- **Icon & taskbar avoidance** — Reads actual desktop icon positions via `IFolderView` and UI Automation (`dx`/`dy` auto-calibrated), keeping the Solar System, HUD, and hover tooltips clear of desktop icons and the taskbar.
- **WebGL2 planetary rendering** — Custom WebGL2 shaders render sunlit day/night terminators, rings (Saturn and Uranus), axial tilt, flattening, and 20 surface/ring texture maps with an automatic **Canvas 2D fallback** (`--no-webgl` or systems without WebGL2). Bodies without real resolved imagery use procedural noise textures labeled as artist impressions.
- **Interactive inspection** — Hover any body for a magnified solar-lit globe loupe and quick summary. Click for a detailed telemetry card (live heliocentric/geocentric distance, light travel time, velocity, coordinates, ecliptic lon/lat, constellation, orbital elements, physical properties, and mission events). Overlapping inner bodies open a clean picker menu.
- **Time Machine (1900–2100)** — Jump to any date/time from 1900 to 2100, scrub with year/±1-year/±1-day sliders, play forward or backward at variable speeds, and return to live time with one click. Non-live views display a `SIM` badge.
- **Power-aware & self-healing** — Automatically suspends rendering and unregisters input during fullscreen apps, lock screens, monitor-off states, and Remote Desktop sessions. After an idle deep-sleep timeout (default 5 minutes), the WebView2 renderer process is terminated entirely. A dedicated **Guardian** watchdog process restores the desktop and restarts the app after crashes, entering safe mode if three crashes occur within 10 minutes.
- **Bilingual & accessible** — Full English and Korean UI, colorblind-safe palette, adjustable text scale (90–150%), high-contrast support, and reduced-motion support.

---

## Screenshots

> All screenshots below are captured directly from the live WebView2 self-test runner (`OrcusSolarSystemWallpaperMachine.App.exe --self-test`). The app supports both English and Korean; the hero overview above shows the English UI (`1280×800`, WebGL2, True Linear scale), while several feature captures below show the Korean locale.

### Zoomed View & Hover Loupe

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/zoomed-view.png" alt="Zoomed-in view of inner planets, asteroid belt, Ceres, Jupiter, and Saturn" width="100%">
      <br><sub><b>Zoomed View (~1.9×)</b> — Inner planets, main asteroid belt, Ceres, Jupiter, Saturn's rings, and Uranus.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/hover-tooltip.png" alt="Hover tooltip over Jupiter showing magnified sunlit globe loupe" width="100%">
      <br><sub><b>Hover Tooltip & Magnified Loupe</b> — Real-time solar-lit phase preview, classification, heliocentric distance, and moon count.</sub>
    </td>
  </tr>
</table>

### Detail Card, Overlap Picker & View Adjust Bar

<table>
  <tr>
    <td width="45%" rowspan="2" align="center" valign="top">
      <img src="docs/images/detail-panel.png" alt="Jupiter detail card showing live telemetry, orbital elements, and physical data" width="100%">
      <br><sub><b>Detail Card (Jupiter)</b> — Pinnable card with live distance, light travel time, speed, XYZ, ecliptic lon/lat, constellation, orbital elements, and physical properties.</sub>
    </td>
    <td width="55%" align="center" valign="top">
      <img src="docs/images/overlap-picker.png" alt="Overlapping body picker menu listing Earth, Venus, Sun, Mars, and Mercury" width="100%">
      <br><sub><b>Overlap Picker</b> — Appears when clicking crowded inner-planet regions so you can pick the exact body.</sub>
    </td>
  </tr>
  <tr>
    <td width="55%" align="center" valign="top">
      <img src="docs/images/view-adjust-bar.png" alt="View Adjust Mode floating control bar" width="100%">
      <br><sub><b>View Adjust Mode Bar (<code>Ctrl+Alt+Z</code>)</b> — Enables direct wheel zoom and left-drag panning with Reset and Done controls.</sub>
    </td>
  </tr>
</table>

### Settings Window

<table>
  <tr>
    <td width="50%" align="center">
      <img src="docs/images/settings-view.png" alt="Settings window View tab" width="100%">
      <br><sub><b>View Tab</b> — View presets, distance scale law, planet size ratio, true sun size overlay, top-down/tilt camera, and monitor layout.</sub>
    </td>
    <td width="50%" align="center">
      <img src="docs/images/settings-time.png" alt="Settings window Time Machine tab set to 1990-04-02 in SIM mode" width="100%">
      <br><sub><b>Time Machine Tab</b> — Date/time picker, step buttons, playback controls, year/±1y/±1d scrubbers, and <code>SIM</code> indicator.</sub>
    </td>
  </tr>
</table>

---

## Celestial Catalog

Built from JPL, NAIF, IANA, and NSSDCA primary sources via `tools/CatalogBuilder` (`catalog/core.catalog.json`, 33 bodies total):

| Category | Count | Bodies |
|---|---|---|
| Star | 1 | Sun |
| Planets | 8 | Mercury, Venus, Earth, Mars, Jupiter, Saturn, Uranus, Neptune |
| Dwarf planets | 5 | Ceres, Pluto, Haumea, Makemake, Eris |
| Dwarf planet candidates | 4 | Orcus, Quaoar, Gonggong, Sedna |
| Moons | 15 | Moon, Io, Europa, Ganymede, Callisto, Titan, Triton, Charon, Vanth, Dysnomia, Hi'iaka, Namaka, S/2015 (136472) 1 (MK2), Weywot, Xiangliu |

Also includes **9 spacecraft missions** with sourced timeline events (`catalog/missions.json`): Voyager 1, Voyager 2, Magellan, Cassini, MESSENGER, New Horizons, Dawn, Juno, and Mars 2020 (Perseverance).

> Values without verifiable primary sources are intentionally left blank rather than guessed (e.g., radii and masses for Orcus, Quaoar, Gonggong, and Sedna; positions for 7 outer moons; Korean names for 35 constellations).

---

## Requirements

- **OS**: Windows 11 (x64). Verified on Windows 11 25H2 (26200); 23H2/24H2 Legacy desktop topology is implemented and unit-tested, but not yet verified on real hardware. ARM64 and Windows 10 are not supported.
- **Runtime**: Microsoft Edge **WebView2 Evergreen Runtime** (pre-installed on Windows 11).
- **.NET**: Not required for published builds (self-contained). Building from source requires **.NET SDK 10.0.4xx**.
- **Compatibility**: Disable other live wallpaper programs before running.

---

## Getting Started

Both the installer and portable ZIP contain the exact same features and require **no administrator privileges**. You can build both from source (see [Building from Source](#building-from-source)).

| | Installer (`Setup.exe`) | Portable ZIP |
|---|---|---|
| File | `OrcusSolarSystemWallpaperMachine-<version>-win-x64-Setup.exe` | `OrcusSolarSystemWallpaperMachine-<version>-win-x64.zip` |
| Best for | Continuous use on a single PC | Trying without installing or moving between folders |
| Install folder | `%LOCALAPPDATA%\Programs\OrcusSolarSystemWallpaperMachine` | Extracted folder |
| Settings & cache | `%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine` | `<folder>\data` (enabled by `portable.flag`) |
| Shortcuts | Start Menu (Desktop shortcut optional) | None |

1. **Installer**: Run `Setup.exe` and follow the wizard (Inno Setup 7). You can choose whether to start automatically with Windows. If the WebView2 Runtime is missing, setup informs you and stops.
2. **Portable ZIP**: Extract to a writable folder (avoid `Program Files`) and run `OrcusSolarSystemWallpaperMachine.App.exe`.
3. Once launched, the **Orcus SolarSystem WallpaperMachine** tray icon appears in the notification area and the Solar System renders behind your desktop icons.

> **Unsigned binary notice**: Windows SmartScreen may display a warning. Verify the SHA-256 hash against `SHA256SUMS.txt` before clicking **More info → Run anyway**:
> ```powershell
> Get-FileHash .\OrcusSolarSystemWallpaperMachine-0.1.1-win-x64-Setup.exe
> ```
>
> If you previously installed an older test build under the legacy name (`SystemBG`), uninstall it first via Windows Settings → Apps before installing the new package.

---

## Controls & Usage

| Action | How |
|---|---|
| Quick summary & loupe | Hover over a celestial body |
| Detailed card | Click a celestial body (overlapping bodies open a picker) |
| Pin / unpin card | Click the pin button on the card (pinned cards stay open and update in place when selecting another body) |
| Close card | Press `Esc` or click the desktop |
| Zoom (locked mode) | `Shift` + Mouse Wheel on empty desktop space |
| Pan (locked mode) | Middle-button drag on empty desktop space |
| Free camera adjustment | Toggle **View Adjust Mode** (`Ctrl+Alt+Z` or tray menu) |
| Reset camera | Tray menu → Reset view (or press `0` / Reset in View Adjust Mode) |
| Open Settings | Double-click the tray icon or re-launch `OrcusSolarSystemWallpaperMachine.App.exe` |
| Quit | Tray menu → Quit |

In **View Adjust Mode**, a transparent input layer sits above the desktop with a floating control bar at the top—use the mouse wheel to zoom and left-drag to pan. Desktop icons are temporarily non-clickable while adjusting. Press `Esc`, click **Done**, or click any other window or the taskbar to return to normal desktop mode.

---

## Settings Overview

| Tab | Options |
|---|---|
| **View** | Preset (`Inner`, `8 Planets`, `Kuiper Belt`, `Deep Space`), distance scale (`True Linear`, `Compressed`), planet size (`True 1×`, `50%`–`300%`), true Sun size comparison overlay, camera mode (`Top-down`, `Tilt 20°–60°`), viewport scale, zoom/reset, monitor layout (`Primary`, `All`, `Span`) |
| **Layers** | Orbits, palette (`Default`, `Colorblind-safe`), dwarf planets, dwarf candidates, moons (`Selected`, `Always`, `Off`), labels (`Auto`, `All`, `None`), asteroid belt, Kuiper belt, grid, HUD, background brightness, icon-backing dim, icon avoidance |
| **Time** | Date/time picker (1900–2100), quick step buttons, play/reverse/pause & speed, year/±1y/±1d scrubbers, auto-return to live on close, time zone (`Auto`, `Asia/Seoul`, `UTC`), 24h/12h format, show seconds (off by default in `0.1.1`) |
| **Input** | View Adjust Mode toggle & global hotkey (`Ctrl+Alt+Z`, `Ctrl+Alt+V`, `Ctrl+Alt+F9`, `None`), desktop `Shift`+Wheel zoom/pan, interaction enable/disable, hover delay, modifier key requirement, require desktop foreground |
| **Power** | FPS cap (`30`, `60`, `Display`), battery FPS cap (`15`, `30`, `60`), suspend in fullscreen, deep-sleep timeout (`0`–`60` min, default `5`) |
| **General** | Language (`Auto`, `Korean`, `English`), start with Windows, JPL Horizons fetching & metered-network toggle, text scale (`90%`–`150%`), high contrast, reduced motion |
| **About** | App version, status, allowlisted primary-source links, and reset all settings |

**Distance scales**:
- **True Linear** — Every `1 AU` is the same pixel length, accurately showing how tightly clustered the inner planets are.
- **Compressed** (`piecewise`) — Compresses outer distances so inner and outer Solar System bodies are all legible at once.

Relative sizes between planets are always kept physically proportional. Setting planet size to **True 1×** uses the exact same scale as orbital distances, rendering planets as sub-pixel/tiny dots.

**Ephemeris precision window**: Only a window around the current time is fetched from JPL Horizons (roughly 3 months for the Moon, ~2 years for inner planets, ~12 years for outer planets). Far past/future dates in the Time Machine use Keplerian approximation even when online and display an approximate indicator. An optional 1900–2100 full seed DB can be built from source (see [`seed/README.md`](seed/README.md)).

---

## Architecture

The UI consists of zero-build ES modules loaded directly from `src/ui/` via a WebView2 virtual host with strict Content Security Policy (`default-src 'none'`, `require-trusted-types-for 'script'`, no external requests). Core UI math in `src/ui/js/core/` is also executed directly inside .NET unit tests via Jint. IPC contracts live in `contracts/ipc` and settings schemas in `contracts/settings.schema.json`.

```mermaid
flowchart TB
    subgraph Host["Desktop Process (OrcusSolarSystemWallpaperMachine.App)"]
        Tray["Tray, Settings Window, Detail Card"]
        Desktop["Desktop Binder & Icon Mapper<br/>(WS_EX_LAYERED / IFolderView / UIA)"]
        Input["Global Input Observer<br/>(Raw Input + llhook fallback)"]
        Policy["Power & Fullscreen Policy<br/>(Suspend / Deep Sleep)"]
        IPC["IPC Validator & Session Manager"]
    end

    Guardian["Guardian Watchdog<br/>(Crash recovery & desktop restore)"]
    Ephemeris["Ephemeris Engine<br/>(JPL Horizons + Hermite + Kepler fallback)"]
    Data["SQLite Cache & Catalog<br/>(Microsoft.Data.Sqlite)"]

    subgraph UI["WebView2 Virtual Host (src/ui)"]
        Layer["Wallpaper Layer<br/>(WebGL2 shaders + Canvas 2D fallback)"]
        Panel["Detail Panel / Overlap Picker"]
        Settings["Settings UI (7 tabs)"]
    end

    Guardian <-->|"Monitors & restores"| Host
    Host --> Ephemeris
    Ephemeris <--> Data
    Ephemeris -->|"HTTPS (optional, ≤200/day)"| JPL["ssd.jpl.nasa.gov"]
    IPC <-->|"Strict JSON schema messages"| Layer
    IPC <--> Panel
    IPC <--> Settings
    Desktop -->|"Behind SHELLDLL_DefView"| Win["Windows 11 Desktop"]
    Input -->|"Passive events"| IPC
    Policy --> Layer
```

### Repository Layout

| Path | Responsibility |
|---|---|
| `src/OrcusSolarSystemWallpaperMachine.Core` | Result types, app paths, event bus, PII-scrubbing logger, crash logging |
| `src/OrcusSolarSystemWallpaperMachine.Ephemeris` | Time scales, simulation clock, Kepler propagator, Horizons client, Hermite interpolation |
| `src/OrcusSolarSystemWallpaperMachine.Data` | SQLite migrations, repositories, settings validation, retention policy, catalog import |
| `src/OrcusSolarSystemWallpaperMachine.Ipc` | Message validation and WebView2 session management |
| `src/OrcusSolarSystemWallpaperMachine.Desktop` | Desktop binding/restoration, icon map calibration, global input, power policy, autostart |
| `src/OrcusSolarSystemWallpaperMachine.Host` | Read-only diagnostic CLI (`--diag`), service wiring, shared WebView2 config |
| `src/OrcusSolarSystemWallpaperMachine.App` | Main resident tray app, layer, detail card, settings window, adjust mode, `--self-test` |
| `src/OrcusSolarSystemWallpaperMachine.Guardian` | Watchdog that restores the desktop and restarts after unexpected exit |
| `src/OrcusSolarSystemWallpaperMachine.Preview` | Standalone preview window (no desktop binding, no network) |
| `src/ui` | Zero-build ES module frontend (WebGL2 shaders, Canvas 2D fallback, textures) |
| `catalog`, `contracts` | Generated astronomical catalog, missions, constellations, IPC & settings JSON schemas |
| `scripts`, `installer` | Portable packaging, Inno Setup 7 script, measurement/restore/removal scripts |
| `tools/CatalogBuilder` | Source data extraction, catalog assembly, texture pipeline, optional seed DB builder |
| `tools/PoC/DesktopProbe` | Standalone desktop-binding and global-input probe tool |
| `tests` | 6 xUnit v3 test projects (Core, Data, Desktop, Ephemeris, Host, Ui via Jint) |

---

## Resource Usage & Performance

Measured on **i5-7500 · 16 GB RAM · GTX 1050 · Windows 11 25H2 (1920×1080)** (see [Release Checklist](docs/RELEASE_CHECKLIST.md) *(Korean)* for full methodology and logs):

| Metric | 1280×800 Offscreen (1 min) | 1920×1080 Desktop (10 min × 2) | Target |
|---|---|---|---|
| Idle CPU (avg) | 0.21–0.94% *(v0.1.0)* | 0.34–0.36% *(v0.1.0)* | ≤ 0.3% |
| Idle GPU 3D (avg) | 0% | 0% | ≤ 1% |
| GPU Memory (peak) | 87 MB | 259 MB | ≤ 320 MB |
| Total RAM | 119–125 MB | 130–132 MB | ≤ 320 MB |
| Threads / GDI / USER (peak) | 24 / 4 / 26 | 22–25 / 15 / 45–47 | ≤ 25 / 50 / 60 |
| Published package size | ~141 MB uncompressed (~47 MB installer, ~60 MB ZIP) | — | ≤ 150 MB |
| Startup to first frame | 1.45–1.89 s *(warm, dev build)* · 2.45 s *(after reboot, installer)* | — | ≤ 1.2 s / ≤ 2.5 s |

> **v0.1.1 idle CPU fix**: In `0.1.0`, `stage.js` rewrote the HUD clock DOM text every second even when unchanged, triggering unnecessary repaints (offscreen renderer CPU median dropped from `0.110%` to `0.004%` in comparative testing when fixed and with seconds disabled). `0.1.1` includes both fixes (skipping unchanged DOM writes and defaulting `display.showSeconds` to `false`). Full 10-minute desktop re-measurement on `0.1.1` is pending.

During fullscreen apps, lock screens, monitor-off states, and Remote Desktop sessions, rendering and input stop immediately. After 5 minutes (configurable), deep sleep terminates the WebView2 process until you return.

---

## Building from Source

Requires **.NET SDK 10.0.4xx** (if a repo-local `.dotnet` directory exists, build scripts use it automatically). Avoid cloning into a deeply nested directory—keep the repo path under **86 characters** to stay within Windows' 260-character path limit.

```powershell
# If PowerShell blocks .ps1 scripts in your session:
Set-ExecutionPolicy -Scope Process Bypass

# Restore, build (warnings as errors), and run all unit tests (no network required)
.\build\build.ps1
.\build\build.ps1 -Coverage
```

### Packaging

```powershell
# Build portable folder, ZIP, symbols ZIP, SHA256SUMS.txt, and run offscreen self-test
.\scripts\publish-portable.ps1 -SelfTest

# Build Windows installer (requires Inno Setup 7)
.\scripts\build-installer.ps1
```

### Running & CLI Flags

```powershell
$env:DOTNET_ROOT = "$PWD\.dotnet"   # Only if .NET 10 runtime is not installed system-wide
$app = '.\src\OrcusSolarSystemWallpaperMachine.App\bin\Release\net10.0-windows\OrcusSolarSystemWallpaperMachine.App.exe'

& $app                                      # Launch resident wallpaper app
& $app --settings                           # Launch and open Settings window
& $app --portable                           # Store data & logs in .\data
& $app --no-webgl                           # Force Canvas 2D fallback
& $app --no-input                           # Display only (no mouse/hotkey hooks)
& $app --no-guardian                        # Run without Guardian watchdog
& $app --safe-mode                          # Tray only (do not attach to desktop)
& $app --quit | Out-Host                    # Quit cleanly
& $app --restore | Out-Host                 # Force-quit and restore desktop
& $app --self-test artifacts\self-test      # Run offscreen end-to-end self-test (72/72 checks)
```

For the standalone preview window, read-only diagnostics (`--diag ephem`, `--diag status`, `--diag poc-inspect`), and catalog/seed generation commands, see [DEVELOPMENT.md](docs/DEVELOPMENT.md) *(Korean)*.

---

## Troubleshooting & Recovery

| Symptom | Solution |
|---|---|
| Desktop looks stuck or wallpaper remains | Run **"Restore desktop (Orcus SolarSystem WallpaperMachine)"** from the Start Menu, or run `Restore-Desktop.cmd` in the program folder. If remnants persist, run `Restore-Desktop.cmd -ReapplyWallpaper`. |
| Solar System is invisible | Tray menu → Re-attach to desktop |
| Mouse hover/click not responding | Verify **Enable mouse picking** is checked in the tray menu. Close any fullscreen application. |
| `Ctrl+Alt+Z` does not respond | Another app owns that hotkey. Change it under **Settings → Input**. |
| Tray starts in **Safe Mode** | Triggered after 3 abnormal exits within 10 minutes. Use the tray menu to exit Safe Mode and retry. |
| Portable autostart broke after moving folder | Toggle autostart off and back on in **Settings → General**. |

Logs are accessible via **Tray menu → Open log folder**. If sharing diagnostics, share **only** the `logs` folder—the `webview2` folder may contain unredacted local paths.

---

## Uninstalling

- **Installed via `Setup.exe`**: Open Windows **Settings → Apps → Installed apps** and uninstall **Orcus SolarSystem WallpaperMachine**. It exits the app, restores your desktop, removes program files and the autostart entry, and asks whether to keep or delete your user data.
- **Portable ZIP**: Run the included removal script inside the extracted folder (use `-WhatIf` first to preview):
  ```powershell
  .\Remove-OrcusSolarSystemWallpaperMachine.cmd -RemoveAutostart -RemoveData
  ```
  Then delete the extracted folder.

The app never modifies your Windows wallpaper image setting.

---

## Network & Privacy

- Only connects to **`ssd.jpl.nasa.gov`** to fetch ephemeris vectors (capped at 200 requests/day). Can be disabled entirely in **Settings → General**.
- **No telemetry, analytics, or tracking.**
- Logs automatically scrub usernames, local directory paths, IP addresses, and email addresses; window titles and desktop icon names are never read or logged.
- External source links are checked against an allowlist (`catalog/link_allowlist.json` + mission source URLs) and only opened over `https` in your default browser.

---

## Known Limitations

- Occluded desktops (completely covered by non-fullscreen windows) still draw once per minute instead of pausing completely.
- Full 1900–2100 seed DB is not bundled in releases (build from source via [`seed/README.md`](seed/README.md)).
- Detail panel supports card mode only (no drawer mode, orbit mini-diagram, or copy-as-text yet).
- No auto-updater, Time Machine bookmarks, manual "Refresh now" button, quality tier selector, or ARM64 build.
- Multi-monitor setups with mixed DPI, exclusive D3D fullscreen, sleep/monitor-off/RDP resume, anti-cheat game coexistence, and 24-hour soak testing still have pending manual verification items (see [Release Checklist](docs/RELEASE_CHECKLIST.md) *(Korean)*).

---

## Data Sources & Attribution

- **Ephemeris & orbital data**: NASA JPL Horizons & JPL Solar System Dynamics
- **Planetary orientation & ring geometry**: NAIF `pck00011.tpc` (IAU WGCCRE 2015), NSSDCA
- **Surface & ring textures** (`src/ui/textures/`, 20 files, 2.14 MB total):
  - **Solar System Scope** (CC BY 4.0) — Sun, Mercury, Venus, Earth (day/night/clouds), Mars, Jupiter, Saturn & ring, Uranus, Neptune
  - **NASA SVS CGI Moon Kit** (U.S. Government public domain; LRO LROC data, Ernie Wright) — Moon
  - **USGS Astrogeology Science Center** (U.S. public domain) — Io, Europa, Ganymede, Callisto, Triton, Pluto, Charon
  - Bodies without resolved surface imagery (Ceres, Titan, Haumea, Makemake, Eris, Orcus, Quaoar, Gonggong, Sedna, and small moons) use procedural WebGL2 textures marked as artist impressions.

Full per-file URLs, modifications, and license details are documented in [ASSETS_ATTRIBUTION.md](docs/ASSETS_ATTRIBUTION.md) *(Korean)*. Bundled library licenses (including `docs/licenses/Apache-2.0.txt`) are included in the published `licenses` folder.

---

## Documentation

| Document | Description |
|---|---|
| [v0.1.1 Release Notes](docs/RELEASE_NOTES_v0.1.1.md) *(Korean)* | Idle CPU fix, how to upgrade, and SHA-256 hashes |
| [v0.1.0 Release Notes](docs/RELEASE_NOTES_v0.1.0.md) *(Korean)* | Features, support matrix, SHA-256 hashes, and known limitations |
| [Development Guide](docs/DEVELOPMENT.md) *(Korean)* | Build, tests, CLI flags, standalone preview, catalog & seed workflow |
| [Release Checklist](docs/RELEASE_CHECKLIST.md) *(Korean)* | Packaging, installer testing, performance benchmarks, and manual checks |
| [Asset Attribution](docs/ASSETS_ATTRIBUTION.md) *(Korean)* | Texture sources, processing steps, and license compliance |
| [Implementation Plan](docs/IMPLEMENTATION_PLAN.md) *(Korean)* | Full system design and engineering specification |
| Phase Results *(Korean)* | [Phase 0 PoC](docs/PHASE0_RESULTS.md) · [Phase 2 & 4 Desktop](docs/PHASE2_4_RESULTS.md) · [Phase 5 UX](docs/PHASE5_RESULTS.md) |
| [Seed DB Guide](seed/README.md) *(Korean)* | Building the optional 1900–2100 full ephemeris seed database |
