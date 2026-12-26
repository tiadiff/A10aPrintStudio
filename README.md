# A10a Print Studio (v2.0)

A Windows desktop WPF studio for **A10a / PeriPage A4 portable thermal printers** (`VID_353D&PID_1341`) styled with a clean **Apple / Braun / Teenage Engineering light minimalist** interface and built around direct-manipulation hardware simulation to eliminate Windows Print Spooler lockups, narrow-roll misalignment, blank prints, standby confusion, and multi-copy stalls.

## Highlights

- **Interactive A10a Physical Hardware Simulator:** Drag the paper roll directly across the simulated 204.2 mm A10a thermal slot, drag the orange left/right edge handles to match physical paper widths or calibration ruler readings, monitor real-time optical paper sensor coverage, and preview the `0-200 mm` calibration ruler right on the emerging strip.
- **Interactive WYSIWYG Thermal Studio & Feed Simulation:** Inspect true 1-bit 203 DPI thermal dots with top/side millimeter rulers, drag labels horizontally with magnetic center snap, adjust thermal density (`0-4`), crisp threshold or Floyd-Steinberg dithering, contrast, and inversion, and run an **animated real-speed paper-feed simulation** before printing.
- **Direct-USB Native Transport (Zero Spooler):** Discovers the A10a via Win32 `SetupDiGetClassDevs` (`GUID_DEVINTERFACE_USBPRINT`) and streams paced 4 KB PeriPage packets (`10 FF FE 01 ... 1D 76 30 ... 10 50 10 FF FE 45`) while verifying live `10 FF 40` hardware status (`0x00 Ready`) before and after every job.
- **Always-On Hardware Telemetry Drawer & Anti-Standby:** Shows true USB online/standby state, battery percentage, charging status, and firmware code in the header capsule, with one-click legacy Windows Spooler cleanup and automatic standby wake waiting.
- **Zero-Friction Workflows:** Quick-start scenario cards (55 mm calibrated roll, full A4 manual, A4 percentage scaling), `Ctrl+V` clipboard image paste, multi-page WinRT PDF rendering, 1-click Recent Print history replay, guided Front/Back A4 duplex prompts, continuous repeat loop with tear-off countdown, and mid-batch USB disconnect resume.

## Build & Run

Requires the **.NET 8 SDK** on Windows 10/11.

```powershell
dotnet build A10aPrintStudio.csproj -c Release
```

Launch via `Launch-A10a-Print-Studio.bat` (or drag PNG/JPG/PDF files directly onto the `.bat` or `.exe` to open straight into the interactive layout preview).
