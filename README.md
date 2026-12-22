# DataMeter

Lightweight, read-only Windows 10/11 desktop network data usage tracker built for limited mobile hotspots (Wi-Fi hotspot and USB tethering).

- **Platform:** Windows 10 (19041+) / Windows 11 x64
- **Runtime:** .NET 10 LTS (WPF Fluent Dark)
- **License:** [MIT](LICENSE)

## Overview

When unstable Wi-Fi forces a switch to a metered mobile hotspot for gaming or work, background Windows services and high-bandwidth apps can quietly burn gigabytes of quota. DataMeter provides explicit Start/Pause/Stop logging sessions, real-time per-application throughput, a full post-session report, passive attribution of *what action* used your data, and low-overhead background alerts.

## Key Features

- **Explicit Logging Sessions:** Start, Pause, Resume, and Stop sessions. Paused intervals exclude traffic and elapsed time; Stop freezes and saves the full report.
- **Per-Application Monitoring:** Live per-second download/upload rates and cumulative totals, with multi-process grouping (browsers, Electron) expandable per PID and exited-process retention.
- **`svchost.exe` Unmasking:** Resolves hosted Windows Services via the Service Control Manager (`EnumServicesStatusEx`).
- **Adapter & Hotspot Filtering:** Detects Wi-Fi hotspots (with SSID), USB tethering (RNDIS), and Ethernet adapters, with an `All Internet Adapters` default and live Windows Metered Connection badge. Survives mid-session DHCP IP renewals and adapter switches.
- **3-Signal Passive Action Attribution:** Combines (1) ETW DNS domain events with warm-start cache, (2) 1 Hz active foreground window titles (with privacy modes), and (3) TCP/UDP bitrate & foreground/background heuristics to rank what drained the most data.
- **Interactive Timeline & Stop Reports:** Full-session ScottPlot 5 1-second graph with spike highlights; click or drag any region to inspect exact apps, domains, and window titles. Export summaries to Markdown, CSV, or JSON.
- **Background Watchdog, System Tray & Gaming Mode:** Configurable alerts for background app spikes, session data budget (80% warning / 100% alert), and sustained background uploads (ping-killer guard). Alerts deliver via tray toast, optional audio chime (cuts through fullscreen Do Not Disturb), and an in-app Alert Log. Minimizing to tray engages Gaming Mode, suspending UI updates and chart redraws while ETW, watchdog, and batched SQLite logging continue.
- **Session History & Side-by-Side Comparison:** Browse saved and crash-recovered sessions, edit notes, delete or vacuum storage, and compare two sessions side by side (totals and normalized MB/hour rates).
- **Display Units & Settings:** Defaults to Decimal MB (`1,000,000 B`, matching mobile carriers) with a Binary MiB (`1,048,576 B`) toggle. Settings persist in JSON with automatic recovery to defaults if corrupted.

## Why Administrator Rights Are Required & Anti-Cheat Safety

DataMeter uses Windows **Event Tracing for Windows (ETW)** in a dedicated named session (`DataMeter-EtwSession`) to observe:

- `Microsoft-Windows-Kernel-Network` (TCP/UDP IPv4 & IPv6 send/receive counters)
- `Microsoft-Windows-Kernel-Process` (process start/stop for short-lived updaters)
- `Microsoft-Windows-DNS-Client` (events `3008` / `3020` for IP-to-domain correlation)

Creating a kernel ETW session on Windows requires Administrator privileges, so the application requests elevation via its UAC manifest (`requireAdministrator`). Because it uses a named session rather than the singleton `NT Kernel Logger`, it does not conflict with Resource Monitor or PerfMon.

DataMeter is strictly **read-only**:

- Zero third-party kernel drivers (no Npcap or WinDivert).
- Zero DLL injection or process tampering.
- Never kills, suspends, throttles, or firewall-blocks any process.

## Browser DNS-over-HTTPS (DoH) Note

When a browser uses built-in DNS-over-HTTPS, DNS lookups bypass the Windows DNS client service (`Microsoft-Windows-DNS-Client`). Rather than guessing or intercepting TLS traffic, DataMeter transparently labels unresolved remote IPs as **`Unresolved (Direct IP / Browser DoH)`** and relies on the active foreground window title and traffic behavior heuristics to classify the activity.

## Usage Guide

1. **Start a Session:** Pick `All Internet Adapters` (default) or a specific Wi-Fi/USB tethering adapter, then click **Start**. Check the Metered badge in the top bar (click it to jump straight to Windows network settings).
2. **Gaming Mode:** Minimize the window (or click **X** when Close to Tray is enabled) to hide DataMeter in the system tray. UI redraws stop completely while capture, watchdog alerts, and 5-second batched SQLite writes continue. Click the tray icon to restore instantaneously.
3. **Stop & Inspect:** Click **Stop** (or choose **Stop Session** from the tray menu) to open the post-session report, inspect top draining actions and timeline spikes, add a note, or export Markdown/CSV/JSON.
4. **History & Compare:** Use **History** to reopen past or crash-recovered sessions, and **Compare** to inspect total MB and MB/hour deltas between any two sessions.
5. **Local Data Locations:**
   - SQLite database (WAL mode): `%LocalAppData%\DataMeter\datameter.db`
   - Settings JSON: `%LocalAppData%\DataMeter\settings.json`
   - Crash logs (if any): `%LocalAppData%\DataMeter\logs\`

## Download & Verification

Download the portable `win-x64` ZIP archive and `.sha256` checksum from the [GitHub Releases](https://github.com/z0orb/datameter-tool/releases) page, extract to any folder, and run `DataMeter.App.exe`.

Verify the checksum in PowerShell:

```powershell
Get-FileHash .\DataMeter-v1.0.0-win-x64.zip -Algorithm SHA256
```

> **Note:** Unsigned open-source binaries may trigger a Windows SmartScreen prompt. Verify the SHA-256 checksum against the release asset, or build directly from source below.

## Building & Testing from Source

### Prerequisites

- Windows 10 (19041+) or Windows 11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Commands

```powershell
dotnet restore DataMeter.sln
dotnet format DataMeter.sln --verify-no-changes
dotnet build DataMeter.sln -c Release --no-restore
dotnet test DataMeter.sln -c Release --no-build
```

## Architecture

One-way project dependency graph:

```text
DataMeter.App      (WPF Fluent Dark UI, ScottPlot 5, Tray, Gaming Mode)
   ├─► DataMeter.Core     (pure models, aggregator, attribution, watchdog, exporter — zero WPF/Win32)
   ├─► DataMeter.Capture  (ETW sessions, SCM svchost resolver, Win32 foreground, WinRT adapters)
   └─► DataMeter.Storage  (raw SQLite WAL persistence, schema migrations, JSON settings)
```

## License

Licensed under the [MIT License](LICENSE).

Runtime dependencies (all MIT-licensed): `.NET 10 WPF`, `ScottPlot 5`, `Microsoft.Diagnostics.Tracing.TraceEvent`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Data.Sqlite`, and `H.NotifyIcon.Wpf`.
