# DMM Studio

A rebuild of **DMM.EXE** by Henrik "heha" Haftmann (version 1.12, 2014) on the window shell and theme of
[OpenLCR Studio](https://github.com/LokiAnomaly/openlcr-studio). It reads and logs digital multimeters on
Windows 10/11.

© 2026 LokiAnomaly — <https://github.com/LokiAnomaly/DMM-Studio>

> Status: confirmed working on Windows with a UNI-T UT61E on a COM port. Other meters and the USB cable are not yet
> confirmed on hardware.

## Run

Two builds are provided:

- **DMM-Studio-standalone**: unzip and start `DMM-Studio.exe`.
- **DMM-Studio** (smaller): needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64).

 The program is not signed, so Windows SmartScreen may ask before the first start.

1. Choose the meter and the interface (`USB1` = UNI-T USB cable, or a `COM` port). `Demo1`–`Demo4` need no hardware.
2. Press **Connect** and switch on data output at the meter.
3. If nothing appears, open **Details** to see the raw bytes.

`DMM-Studio.exe UT61E@COM2` (or just `UT61E`, or `@USB1`) preselects, as before.

## Meters

UNI-T UT60A/E/F/G, UT61B/C/D/E, UT70B/D, UT71A–E, UT81A/B, UT108, UT109, UT233, UT325, UT803, UT804;
Voltcraft VC-820/840/920/940/960/1008; Vichy VC99; Metex ME-22T, M4650CR; TongHui TH1942; Fluke 8808A.

## Compared with DMM.EXE

Kept: all meters, several readings, scope trace (UT81), trend graph, seven-segment font, logging (including
replay of stored data), DDE server (`=DMM|'UT61E@COM2'!value`), copy, command line, F5 (refresh ports here),
F7 (log), Ctrl+C.

Changed:
- USB cables are accessed directly; `he2325u.dll` and administrator rights are not needed.
  `USB1`, `USB2`, … are numbered in device order, so the numbers can differ from the old program.
- Plugins (`*.dmm`) are now built in.
- UT60F/G, UT70B and UT803: the old source rejects every doubled packet (its check expects a digit where the
  first copy has its CR). Fixed here.
- A damaged or partial packet is skipped byte by byte until the stream is in step again.
- The log's time column is the real elapsed time (the old one counted a fixed interval per reading).

Not carried over: extra log columns pulled from other DDE programs, restart after reboot, flashing icon,
window position (size is remembered), help file, Windows 9x/XP.

## Build

`build.cmd` (needs the .NET 10 SDK), or:

    dotnet publish src/DmmStudio -c Release -r win-x64 --self-contained false -o publish
    dotnet run --project tests/Dmm.Tests

GitHub Actions builds both on every push to `main`. Pushing a tag such as `v1.1.0` also creates a release.

## Licence and origins

GPL v3 (`LICENSE`), because the window shell, theme and serial code come from OpenLCR Studio. The meter protocols
are ported from Henrik Haftmann's C++ sources; the archive states no licence for them. `unit-a2.ttf` is the
seven-segment font from the same archive (font marked © High-Logic). Clarify both before publishing this.
