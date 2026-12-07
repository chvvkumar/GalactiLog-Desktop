<img src="src/GalactiLog.App/Assets/logo-transparent.png" alt="GalactiLog logo" width="96" align="left">

# GalactiLog Desktop

Windows desktop session logger for astrophotography. Indexes the FITS and XISF frames N.I.N.A. writes, the PHD2 guide logs beside them, and turns a folder tree into targets, nights, quality metrics and guiding figures.

[Releases](https://github.com/chvvkumar/GalactiLog-Desktop/releases) | [Installation](#installation) | [Features](#features) | [Command line](#command-line) | [Local API](#local-api) | [Telemetry](#telemetry) | [Building from source](#building-from-source)

![Dashboard](docs/screenshots/dashboard.png)

## Overview

GalactiLog walks the library folders you choose, reads the headers of every light and calibration frame, and keeps the result in a local SQLite catalogue. Your image files are the source of truth. The catalogue is an index built from them, and a rescan rebuilds it at any time. There is no account and no cloud component. An optional anonymous usage report can be turned on; see [Telemetry](#telemetry). One installer and one process, with a tray icon.

> [!IMPORTANT]
> GalactiLog only reads your image files. It never deletes, moves, renames or edits anything in your library. Its own catalogue, thumbnails and logs live in a separate folder. It copies files only when you export frames for stacking, into a folder you choose outside your library.

## Features

**Dashboard.** Every target in the library with integration totals, frame counts and the latest night. Filter by object type, date range, filter, equipment, metric quality, FITS header values and custom columns, search by name, and open a target with one click.

**Target detail.** The catalogue record, notes, a list of nights with per-night totals, and three modes: Night review, Compare nights and Integration. Per-frame grading against the median of the same telescope, camera and filter, guiding RMS from the matching PHD2 session, metric trends across nights, the raw FITS header panel, a frame preview at the configured resolution up to native, and a Sky view fetched from CDS hips2fits.

![Target detail](docs/screenshots/target-detail.png)

**Statistics.** Aggregate figures across the whole library: overview, equipment performance, guiding, equipment inventory, filter usage, top targets, a timeline or calendar with dark hours, data quality, storage and import history.

![Statistics](docs/screenshots/statistics.png)

**Analysis.** One set of shared filters feeding five tabs: Correlation scatter of two metrics, Distributions as histogram or box plot, Time Series of a nightly median, a Matrix of Pearson correlations, and Compare for two groups side by side.

![Analysis](docs/screenshots/analysis.png)

**Mosaics.** Group the panels of one large field. Every scan suggests candidate mosaics, or run detection on demand. A mosaic page shows its panels, nights, an arranger for panel layout and a composite lightbox.

![Mosaic detail](docs/screenshots/mosaic-detail.png)

**Activity and Diagnostics.** A newest-first log of everything the application did, with severity and category filters, and a diagnostics page that reports the state of the installation and exports a bundle for a bug report.

**Export for stacking.** A wizard that copies the folders for the nights you check into a staging folder, optionally filtered by quality, or writes a PowerShell or Bash script that does the same. The wizard writes nothing until you commit on the Review step.

**Integrations.** Send a night's coordinates and rotation to N.I.N.A. through its Advanced API, slew Stellarium to them through its Remote Control plugin, export an AstroBin acquisition CSV, and copy frame lists to the clipboard as paths, file names or an Explorer search string.

### Supported inputs

| Input | Details |
| --- | --- |
| FITS | `.fits`, `.fit`, `.fts`. Primary header, BITPIX 8 to 64 and float, thumbnails from pixel data. The scanner skips compressed FITS and logs a warning. |
| XISF | `.xisf` monolithic files. XML header, FITS keywords and XISF properties, CFA patterns, zlib, LZ4 and LZ4HC blocks. |
| Calibration frames | BIAS, DARK, FLAT, DARKFLAT and BIASFLAT, when "Include calibration frames" is on. |
| N.I.N.A. ImageMetaData CSV | The scanner merges the CSV from the frame's folder into the frame metadata. |
| PHD2 guide logs | `PHD2_GuideLog_*.txt` anywhere under a library folder. RMS per section excluding dither and settle windows, equipment profile, pixel scale and algorithms. Sessions correlate to frames by time. |
| Catalogues | Bundled, offline: OpenNGC (with Messier cross-references), Caldwell, Herschel 400, Abell, Arp, SAC and Stellarium common names. SIMBAD and Sesame look up names the bundled catalogues do not contain. |

Quality metrics read from headers or file names: median HFR, FWHM, eccentricity, detected stars, guiding RMS (total, RA, Dec) and median ADU. Grading places each frame in one of four bands by its MAD-z distance from the group median.

## Installation

1. Download `GalactiLog-<channel>-Setup.exe` from [Releases](https://github.com/chvvkumar/GalactiLog-Desktop/releases). Most users want `stable`; the channels are listed below.
2. Run it. The installer is per user and needs no administrator rights. It places the application under `%LOCALAPPDATA%\GalactiLog`.
3. Complete the setup wizard: choose the library folders to scan, where the catalogue lives, your observer location and the scan schedule, then run the first scan.

The package is self-contained for Windows x64. No separate .NET runtime install is required.

GalactiLog checks GitHub Releases at start and every six hours, downloads a new package in the background, and asks before installing and restarting. It never installs while a scan is running. Releases come in three channels, and an installation only follows its own channel:

| Channel | Branch | Version shape |
| --- | --- | --- |
| stable | `main` | `1.0.1` |
| rc | `dev` | `1.0.1-rc.3` |
| alpha | `snd` | `1.0.1-alpha.7` |

### Where GalactiLog keeps its files

| Item | Location |
| --- | --- |
| Catalogue, settings and logs | `%LOCALAPPDATA%\GalactiLogData` by default, relocatable from Settings, Storage |
| Thumbnail and preview cache | `thumbnails` inside the data folder by default, relocatable |
| Application binaries | `%LOCALAPPDATA%\GalactiLog\current` |

Uninstalling removes the binaries and leaves the data folder in place. Set the `GALACTILOG_APPDATA` environment variable to point a run at a different data folder; two libraries can run side by side this way.

### Network use

Everything works offline except name resolution for unknown targets (SIMBAD and Sesame), the Sky view images (CDS hips2fits, switchable off under Settings, General), update checks (GitHub), the daily anonymous usage report when telemetry is on (`ninadash.challa.co`), and the N.I.N.A. and Stellarium instances you configure yourself. GalactiLog opens no listening ports unless you turn on the [local API](#local-api), which is off by default.

## Command line

The same executable serves as a command line tool when given an argument. From an installed build:

```
%LOCALAPPDATA%\GalactiLog\current\GalactiLog.exe <command> [options]
```

| Command | Description |
| --- | --- |
| `scan [<path>...]` | Scan the configured roots, or the given directories, for new or changed files. Ctrl+C cancels. |
| `resolve <name>` | Look up a target name in the catalogues and online services and print which source matched. Never creates a target. |
| `inspect <file>` | Print the extracted metadata for one FITS or XISF file, and where each value came from. |
| `dump-headers <file>` | Print every raw header card of one FITS or XISF file. |

`--json` emits one JSON object on stdout. `--quiet` suppresses progress but never the result. `inspect` and `dump-headers` do not open the database, so they work while the desktop application is running. Exit codes: 0 success, 1 nothing resolved, 2 bad arguments, 3 input error, 4 database error, 5 cancelled, 6 data location unavailable, 70 unhandled error.

A second launch of the desktop application while one is running brings the existing window forward and exits. `--minimized` starts it in the notification area, which is how the Start with Windows shortcut launches it.

## Local API

GalactiLog can serve its catalogue to your own scripts, dashboards and AI assistants over HTTP. It is off by default; turn it on under Settings, External Tools, Local API. The server runs inside the desktop application, so it answers while GalactiLog is open or in the notification area and not after it exits.

- **Address.** `http://127.0.0.1:8473` by default. The port is configurable. To reach it from other devices, pick one of this PC's network addresses under "Reachable from"; the server then listens on that address as well. Connections are plain HTTP, so only choose a network you trust. Clients must connect by IP address, not by host name.
- **Keys.** Every request needs an API key, sent as `Authorization: Bearer glg_...`. Create keys in the same settings section; a key is shown once and only its hash is stored. A key is read-only unless "Can make changes" is ticked. Revoke a key to stop it working.
- **Limits.** 120 requests a minute per key.

### REST

The routes under `/api/v1` use the same paths and field names as the GalactiLog web application's API, so a client written for one works with the other. A field the desktop has no data for is `null`.

| Route | Returns |
| --- | --- |
| `GET /targets` | Targets, paged (`page`, `page_size`, `sort_by`, `sort_dir`) |
| `GET /targets/{id}` | One target with its totals and averages |
| `GET /targets/{id}/sessions` | The target's nights |
| `GET /targets/{id}/sessions/{date}` | One night in detail |
| `GET /targets/{id}/frames` | Light frames, paged |
| `GET /targets/{id}/export` | Acquisition rows in AstroBin's shape (`sessions` narrows the nights) |
| `GET /targets/{id}/thumbnail` | A JPEG |
| `GET /search?q=` | Targets matching a name |
| `GET /nights` | Imaging nights for `year`, or the last 365 days |
| `GET /stats`, `GET /guiding` | Library totals and guiding statistics |
| `GET /mosaics`, `GET /mosaics/{id}` | Mosaics and their panels |
| `GET /scan/status` | The current or last scan |
| `POST /scan` | Starts a scan (write key) |
| `PUT /targets/{id}/notes`, `PUT /targets/{id}/sessions/{date}/notes` | Replaces a note with `{"notes": "..."}` (write key) |

```
curl -H "Authorization: Bearer glg_..." http://127.0.0.1:8473/api/v1/stats
```

Errors are `{"detail": "..."}` with the usual status codes. Targets the catalogue has not matched to a known object are not served.

### MCP

The same server offers a [Model Context Protocol](https://modelcontextprotocol.io) endpoint at `/mcp` (Streamable HTTP), so an AI assistant can answer questions about your imaging log. It uses the same keys. "Copy client configuration" in the settings section copies a ready entry; for Claude Code it looks like this:

```json
{
  "mcpServers": {
    "galactilog": {
      "type": "http",
      "url": "http://127.0.0.1:8473/mcp",
      "headers": { "Authorization": "Bearer glg_..." }
    }
  }
}
```

The assistant gets read-only tools for searching and listing targets, sessions, frames, nights, statistics, guiding, mosaics and scan status. Two further tools, editing notes and starting a scan, exist only when you tick their boxes in the settings section, and then only for a key that can make changes.

## Telemetry

GalactiLog can send an anonymous usage and crash report to the maintainer. Every collected statistic is published on a public statistics page, so users see exactly what the maintainer sees.

- A random install ID. It is created when telemetry is turned on, deleted when it is turned off, and replaced by a new one when it is turned on again. The report schema version number.
- Application version, commit and update channel.
- Windows version, processor architecture, .NET and Avalonia versions, display scaling, and the selected theme, text size and font.
- Time since the application started.
- Counts of target name lookups that hit the cache, missed it, or failed on a network error.
- Up to 20 warning, error and fatal log message templates, each with the name of the class that logged it, its level and its count. The template is the fixed text in the source code, never the values filled into it.
- After a crash: the time of the crash (UTC), the version and commit that crashed, which handler caught it, the exception type and inner exception types, the HRESULT, up to 12 method names from the stack trace, the open page and the time since start. The exception message is included only for a fixed list of exception types (file I/O, invalid operation, null reference, null or out-of-range argument, invalid cast, out of memory, timeout, SQLite and JSON errors and a few others) and never for exceptions raised by GalactiLog's own code, and file paths and URLs in it are replaced by `<path>` and `<url>`.

Never sent: file paths, folder names, target names, equipment names, instance names, URLs, coordinates, location, time zone, user name, machine name or catalogue row counts. The ingest server does not store IP addresses.

Defaults: telemetry is off until the user answers. Installations updated from an earlier version show a one-time prompt with the box checked; closing the prompt with X or Escape counts as no.

## Building from source

Requirements: Windows x64 and the .NET SDK 10.0.

```
git clone https://github.com/chvvkumar/GalactiLog-Desktop.git
cd GalactiLog-Desktop
dotnet build -c Release
dotnet test --no-build -c Release
```

Run against a throwaway data folder so a development build never touches your real catalogue:

```powershell
$env:GALACTILOG_APPDATA = "$env:TEMP\galactilog-dev"
dotnet run --project src/GalactiLog.App -c Release
```

The solution has five source projects and five test projects:

| Project | Role |
| --- | --- |
| `GalactiLog.Core` | FITS and XISF readers, PHD2 parser, metrics, catalogues, resolver, integrations. No UI, no database. |
| `GalactiLog.Data` | SQLite catalogue through EF Core: entities, migrations, ingest, queries, maintenance. |
| `GalactiLog.Cli` | The command line commands and their exit codes. |
| `GalactiLog.Api` | The local HTTP server: the REST routes, the MCP tools, API keys and rate limits. No UI. |
| `GalactiLog.App` | The Avalonia desktop application: views, view models, tray, updates, host. |

Tests use xunit; the App tests render views with Avalonia.Headless. Warnings are errors and Avalonia bindings are compiled, so a binding path typo fails the build.

Packaging and installer builds use Velopack. Pushes to `snd`, `dev` and `main` build, test, pack and publish a release automatically on a self-hosted runner; a script derives the version from git tags, so there is no version field to edit.

## More screenshots

| Mosaics | Activity |
| --- | --- |
| ![Mosaics](docs/screenshots/mosaics.png) | ![Activity](docs/screenshots/activity.png) |

| Analysis, Distributions | Analysis, Matrix |
| --- | --- |
| ![Distributions](docs/screenshots/analysis-distributions.png) | ![Matrix](docs/screenshots/analysis-matrix.png) |

| Analysis, Time Series | Settings, About |
| --- | --- |
| ![Time Series](docs/screenshots/analysis-time-series.png) | ![Settings](docs/screenshots/settings.png) |
