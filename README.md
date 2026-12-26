# A10a Print Studio

A Windows desktop WPF wizard for **A10a / PeriPage A4 portable thermal printers** (`VID_353D&PID_1341`) designed to eliminate Windows Print Spooler lockups, narrow-roll misalignment, blank prints, standby confusion, and multi-copy stalls.

## Key Capabilities

- **Direct-USB Native Transport (Spooler Bypass):** Discovers the A10a via Win32 `GUID_DEVINTERFACE_USBPRINT` (`SetupDiGetClassDevs`) and writes native PeriPage raster packets (`10 FF FE 01 ... 1D 76 30 ... 10 50 10 FF FE 45`) directly in paced 4 KB chunks, bypassing `usbmon.dll`, Windows Print Spooler, and `ShippingPrinterUNI.dll`.
- **Real-Time Firmware Telemetry:** Polls model (`10 FF 20 F0`), firmware (`10 FF 20 F1`), battery/charging state (`10 FF 50 F1`), and hardware status (`10 FF 40`) so you immediately know whether the printer is truly awake (`0x00 Ready`), busy (`0x04`/`0x01`), or in standby even when the USB charging LED stays lit.
- **Standby Auto-Wait & Anti-Standby Heartbeat:** Keeps polling gently while idle and automatically waits for power-on before starting any print job.
- **5-Step Guided Wizard UI:**
  1. **Printer Diagnostics:** Live USB status, battery readout, hardware error guidance, and one-click legacy Windows queue cleanup.
  2. **Paper Profiles & 1-Click Calibration:** Built-in presets for calibrated 55 mm adhesive rolls (`CenterX = 81.5 mm`), full A4 sheets (`204 mm`), 55 mm center, and 58 mm rolls, plus a visual 204 mm thermal head diagram and a one-click 0-200 mm calibration ruler calculator.
  3. **File Queue & Multi-Copy Staging:** Drag-and-drop PNG, JPG, BMP, WEBP, and multi-page PDF files (rendered natively at 203 DPI via Windows WinRT `Windows.Data.Pdf`) with page range selection and per-item copy counters.
  4. **Layout & True 1-Bit Thermal Preview:** Fit-to-paper, physical percentage scaling (`30%`, `50%`, `75%`, `90%`, `100%`, `150%`, `175%`, `250%`), exact width in mm, thermal density (`0-4`), crisp threshold or Floyd-Steinberg dithering, cut lines, and live horizontal overflow warnings.
  5. **Direct Print, Guided A4 Duplex & Instant Repeat:** Supports continuous roll strips, sequential separate jobs with `0x00` confirmation between copies, guided Front/Back A4 duplex prompts, and one-click `+1` / `N`-copy repeat printing.

## Build & Run

Requires the **.NET 8 SDK** on Windows 10/11.

```powershell
dotnet build A10aPrintStudio.csproj -c Release
```

Or double-click `Launch-A10a-Print-Studio.bat` (you can also drag image or PDF files directly onto the `.bat` or `.exe` to jump straight to the preview step).
