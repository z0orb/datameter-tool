# DataMeter

Lightweight, read-only Windows desktop network data usage tracker built for limited mobile hotspots (Wi-Fi hotspot and USB tethering).

## Overview

When switching to a metered mobile hotspot for gaming or work, background Windows services and high-bandwidth apps can quietly consume gigabytes of quota. DataMeter provides explicit Start/Pause/Stop logging sessions, real-time per-application throughput, post-session reports, passive action attribution, and low-overhead background alerts.

## Key Features

- **Explicit Logging Sessions:** Start, Pause, Resume, and Stop sessions; paused intervals exclude traffic and elapsed time.
- **Per-Application Monitoring:** Live per-second download/upload rates and cumulative totals, with multi-process grouping (browsers, Electron) and exited-process retention.
- **`svchost.exe` Unmasking:** Resolves hosted Windows Services via the Service Control Manager (`EnumServicesStatusEx`).
- **Adapter & Hotspot Filtering:** Supports Wi-Fi hotspots (with SSID), USB tethering (RNDIS), or all internet adapters, with Windows Metered Connection detection.
- **Passive Action Attribution:** Combines ETW DNS events, foreground window titles, and traffic heuristics to explain what drove data usage.
- **Interactive Timeline & Reports:** ScottPlot 5 1-second throughput graph, complete post-session breakdown, and Markdown/CSV/JSON export.
- **Background Watchdog & Gaming Mode:** Configurable spike, session budget, and upload alerts with tray minimization that suspends UI redraws while logging continues.

## Why Administrator Rights & Anti-Cheat Safety

DataMeter uses Windows **Event Tracing for Windows (ETW)** in a dedicated named session (`DataMeter-EtwSession`) to observe network, process, and DNS events. Creating a kernel ETW session requires Administrator privileges, so the application requests elevation via its UAC manifest.

DataMeter is strictly **read-only**:
- Zero third-party kernel drivers (no Npcap or WinDivert).
- Zero DLL injection or process tampering.
- Never kills, suspends, or throttles any process.

## Building & Testing

### Prerequisites
- Windows 10 (19041+) or Windows 11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Commands
```powershell
dotnet restore DataMeter.sln
dotnet build DataMeter.sln -c Release --no-restore
dotnet test DataMeter.sln -c Release --no-build
```

Check formatting:
```powershell
dotnet format DataMeter.sln --verify-no-changes
```

## License

Licensed under the [MIT License](LICENSE).
