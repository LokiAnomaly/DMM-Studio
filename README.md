<div align="center">

<img src="src/DmmStudio/about.png" alt="DMM Studio icon" width="128">

# DMM Studio

**Read and log digital multimeters on Windows 10/11**

[Features](#features) · [Download and run](#download-and-run) · [Screenshots](#screenshots) · [Supported meters](#supported-meters) · [Build](#build)

</div>

DMM Studio is a rebuild of **DMM.EXE** by Henrik "heha" Haftmann (version 1.12, 2014), using Avalonia UI with
Windows 11 Mica transparency and an opaque fallback when composition is unavailable.

> [!NOTE]
> **Status:** confirmed working with a UNI-T UT61E on a COM port. Other meters and the USB cable are not yet confirmed on hardware.

## Features

- Large reading with optional seven-segment digits
- Live trend graph with time span, pause and hover readout, and a scope trace for the UT81
- Minimum, maximum and average
- Always-on-top mini window, relative (Δ) mode and PC continuity beep (threshold, pitch and volume adjustable)
- Save the graph as CSV or PNG, and reopen logs
- Optional automatic reconnect
- Tolerance pass/fail, and automatic capture of settled values for sorting parts
- Global hotkey (Ctrl+Alt+M) to copy or type the reading
- Low and high limit alarms that also work with swapped probes
- Recording indicator, and logging to CSV or tab-separated files, including replay of data stored in the meter
- DDE server for Excel and other programs
- Direct USB cable access, with no extra DLL or administrator rights
- Demo meters to try it without hardware

## Download and run

Get a build from the [Releases page](https://github.com/LokiAnomaly/DMM-Studio/releases). There are two:

| Build | Requirement |
|---|---|
| **DMM-Studio-standalone** | None. Single-file, self-contained. Unzip and start `DMM-Studio.exe`. |
| **DMM-Studio** (smaller) | [.NET 11 Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) (x64) |

> [!TIP]
> The program is not signed, so Windows SmartScreen may ask before the first start.

1. Choose the meter and the interface (`USB1` = UNI-T USB cable, or a `COM` port). `Demo1`–`Demo4` need no hardware.
2. Press **Connect** and switch on data output at the meter.
3. If nothing appears, open **Details** to see the raw bytes.

To preselect from the command line: `DMM-Studio.exe UT61E@COM2`, or just `UT61E` or `@USB1`.

| Key | Action |
|---|---|
| F5 | Refresh ports |
| F7 | Log |
| Ctrl+C | Copy the reading |

## Screenshots (taken on v1.0.0)

All taken with a UNI-T UT61E on a COM port.

| | |
|:---:|:---:|
| <img src="screenshots/voltage%20-%20volts.png" alt="DC voltage" width="400"><br>DC voltage | <img src="screenshots/voltage%20-%20millivolts.png" alt="DC millivolts" width="400"><br>DC millivolts |
| <img src="screenshots/current.png" alt="DC current" width="400"><br>DC current | <img src="screenshots/resistance.png" alt="Resistance" width="400"><br>Resistance |
| <img src="screenshots/continuity.png" alt="Continuity" width="400"><br>Continuity | <img src="screenshots/diode.png" alt="Diode test" width="400"><br>Diode test |
| <img src="screenshots/capacitance.png" alt="Capacitance" width="400"><br>Capacitance | <img src="screenshots/frequency.png" alt="Frequency" width="400"><br>Frequency |

## Supported meters

| Maker | Models |
|---|---|
| UNI-T | UT60A/E/F/G, UT61B/C/D/E, UT70B/D, UT71A–E, UT81A/B, UT108, UT109, UT233, UT325, UT803, UT804 |
| Voltcraft | VC-820/840/920/940/960/1008 |
| Vichy | VC99 |
| Metex | ME-22T, M4650CR |
| TongHui | TH1942 |
| Fluke | 8808A |

## Compared with DMM.EXE

<details>
<summary>What was kept, changed and left out</summary>

**Kept:** all meters, several readings, scope trace (UT81), trend graph, seven-segment font, logging (including
replay of stored data), DDE server (`=DMM|'UT61E@COM2'!value`), copy, command line, F5 (refresh ports here),
F7 (log), Ctrl+C.

**Changed:**

- USB cables are accessed directly; `he2325u.dll` and administrator rights are not needed.
  `USB1`, `USB2`, … are numbered in device order, so the numbers can differ from the old program.
- Plugins (`*.dmm`) are now built in.
- UT60F/G, UT70B and UT803: the old source rejects every doubled packet (its check expects a digit where the
  first copy has its CR). Fixed here.
- A damaged or partial packet is skipped byte by byte until the stream is in step again.
- The log's time column is the real elapsed time (the old one counted a fixed interval per reading).

**Not carried over:** extra log columns pulled from other DDE programs, restart after reboot, flashing icon,
window position (size is remembered), help file, Windows 9x/XP.

</details>

## Build

You need the .NET 11 SDK. Run `build.cmd` or the command below to make the standalone self-contained single-file
executable. The smaller framework-dependent release is published separately:

```sh
dotnet publish src/DmmStudio -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
dotnet run --project tests/Dmm.Tests
```

GitHub Actions builds both on every push to `main`. Pushing a tag such as `v1.2.0` also creates a release.

## Licence and origins

GPL v3 (`LICENSE`), because the window shell, theme and serial code come from OpenLCR Studio. The meter protocols
are ported from Henrik Haftmann's C++ sources; the archive states no licence for them. The seven-segment font
`dmm-segments.ttf` is original to this project, drawn by `tools/make_font.py`. The terms for the ported protocol code
still need to be clarified.

© 2026 LokiAnomaly — <https://github.com/LokiAnomaly/DMM-Studio>
