<div align="center">

# A10a Print Studio

### Free Open-Source Windows Desktop Software & Direct-USB Driver Alternative for A10a / PeriPage A4 Portable Thermal Printers
**Works with budget inkless A4 & pocket thermal printers from Temu, AliExpress, Wish, Shein & Amazon (`VID_353D&PID_1341`)**

[![Release](https://img.shields.io/github/v/release/tiadiff/A10aPrintStudio?style=for-the-badge&color=ff4f00)](https://github.com/tiadiff/A10aPrintStudio/releases/latest)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows)](https://github.com/tiadiff/A10aPrintStudio/releases/latest)
[![Framework](https://img.shields.io/badge/.NET%208-WPF%20Desktop-512BD4?style=for-the-badge&logo=dotnet)](A10aPrintStudio.csproj)
[![USB Hardware ID](https://img.shields.io/badge/USB-VID__353D%20%26%20PID__1341-111111?style=for-the-badge)](#compatibility--how-to-check-your-printer)
[![Resolution](https://img.shields.io/badge/203%20DPI-Zero%20Spooler-2EA44F?style=for-the-badge)](#why-a10a-print-studio)
[![License: MIT](https://img.shields.io/badge/License-MIT-black?style=for-the-badge)](LICENSE)

<br />

<img src="docs/screenshots/hardware-simulator.png" alt="A10a Print Studio interactive physical hardware simulator for A10a and PeriPage A4 portable thermal printers from Temu, AliExpress, and Wish showing 55mm roll calibration and optical paper sensor indicator" width="100%" />

*Step 1 — Interactive A10a physical hardware simulator: drag your 55 mm, 58 mm, or 204 mm A4 roll across the thermal head, check optical paper sensor coverage in real time, and print a 0–200 mm calibration ruler.*

<br />

<img src="docs/screenshots/thermal-preview.png" alt="A10a Print Studio 203 DPI 1-bit WYSIWYG thermal print preview with millimeter rulers, barcode sharp threshold, Floyd-Steinberg photo dithering, heat density control, and real-speed paper feed simulation" width="100%" />

*Step 3 — True 1-bit 203 DPI WYSIWYG thermal studio: inspect every dot before printing, drag labels with magnetic snapping, switch between sharp barcode threshold and Floyd-Steinberg dithering, and preview an animated real-speed paper feed.*

</div>

---

## Bought a Portable A4 Thermal Printer on Temu, AliExpress, or Wish?

If you purchased an affordable **inkless portable A4 / mini thermal printer** on **Temu, AliExpress, Wish, Shein, or Amazon** — commonly sold under names like **A10a**, **PeriPage A4 / A40 clone**, **Portable Wireless A4 Thermal Printer**, **Mini Pocket Travel Printer**, or **Inkless Tattoo / Shipping / Document Printer** — you have probably already hit the same wall on Windows:

- **Broken, unsigned, or missing Windows 10/11 USB drivers** (or Chinese-only installer links that fail to install)
- **Windows Print Spooler lockups**, stuck print queues, silent failures, or endless blank pages
- **USB Standby confusion** — the printer LED stays on while charging, yet Windows cannot print until woken up
- **Off-center or cropped prints on narrow rolls** (55 mm sticky labels or 58 mm receipt rolls inside the 204 mm A4 slot)
- **Mobile-only companion apps** (PeriPage, iPrint, FunPrint, WalkPrint, Luck Jingle) requiring accounts or offering poor PC support

**A10a Print Studio** replaces the fragile Windows Print Spooler pipeline with a **native, 100% offline, open-source Direct-USB desktop studio** engineered specifically for the `A10a` / PeriPage 203 DPI thermal protocol. No ads, no accounts, no cloud, no Chinese bloatware.

---

## Quick Start (Download Pre-Built Windows App)

1. Go to the **[Latest GitHub Release](https://github.com/tiadiff/A10aPrintStudio/releases/latest)** and download the ZIP file.
2. Extract the archive to any folder on your Windows 10 or Windows 11 PC.
3. Plug your A10a / PeriPage A4 printer into USB and hold the power button for 2–3 seconds to wake it from standby.
4. Run **`A10aPrintStudio.exe`** (requires the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) on Windows).
5. **Pro tip:** Drag and drop any `.png`, `.jpg`, or `.pdf` file directly onto `A10aPrintStudio.exe` (or `Launch-A10a-Print-Studio.bat`) to jump straight into the interactive 203 DPI layout preview.

The interface is in Italian. The buttons named in this page are written as they appear in the app.

---

## Compatibility & How to Check Your Printer

A10a Print Studio is natively built and verified for **203 DPI (1632 px / 204.2 mm printhead) USB portable A4 thermal printers** using the **PeriPage / A10a direct raster protocol**.

### Check Your Hardware ID in 10 Seconds (Windows)

1. Connect the printer to your PC via USB and turn it **ON** (hold power button 2–3 seconds).
2. Open **Device Manager** (`Win + X` -> *Device Manager*).
3. Expand **Universal Serial Bus controllers** -> **USB Printing Support** (or **Printers**).
4. Right-click -> **Properties** -> **Details** tab -> select **Hardware Ids**.
5. Look for:
   - **`USB\VID_353D&PID_1341`** *(primary supported Hardware ID)*, or
   - A device interface path containing **`A10a`**

| Specification | Supported Value |
| :--- | :--- |
| **USB Hardware ID** | `VID_353D&PID_1341` (`GUID_DEVINTERFACE_USBPRINT`) |
| **Printer Models / Listings** | A10a, PeriPage A4 / A40 USB-compatible clones (Temu, AliExpress, Wish, Shein, Amazon) |
| **Printhead Width & DPI** | 203 DPI · 1632 px · 204.2 mm (204 bytes per raster line) |
| **Supported Media** | Full A4 thermal sheets & fanfold paper (204 mm), 55 mm adhesive rolls, 58 mm receipt rolls, custom roll widths |
| **Input Formats** | PDF (native multi-page WinRT rendering), PNG, JPG/JPEG, BMP, WEBP, GIF, TIFF, `Ctrl+V` clipboard images |
| **Operating System** | Windows 10 (19041+) and Windows 11 (x64) |

> **Have a similar Temu / AliExpress / Wish thermal printer with a different `VID` / `PID`?**
> Open a GitHub Issue with your `VID_xxxx&PID_xxxx` hardware ID and model photo — adding detection for compatible PeriPage-protocol variants is straightforward.

---

## Why A10a Print Studio?

### 1. Interactive Physical A10a Hardware Simulator
Stop wasting thermal paper guessing where a narrow roll sits inside a 204 mm A4 slot:
- **Direct manipulation:** Drag the simulated paper roll horizontally across the 204.2 mm thermal slot or pull the orange left/right edge handles to match your exact physical roll.
- **Live optical paper sensor indicator:** Immediately see whether your paper roll covers the A10a optical paper sensor sweet spot (`74–128 mm`), preventing false "Out of Paper / Status 0x04" errors.
- **Real `0–200 mm` calibration ruler:** Preview the ruler right on the simulator or print a physical 0–200 mm calibration strip in one click to read your exact left/right millimeter edges.
- **Built-in & custom paper profiles:** Preloaded presets for **55 mm Calibrated Roll**, **55 mm Centered Roll**, **58 mm Receipt Roll**, and **Full 204 mm A4**, plus saveable custom profiles.

### 2. True 203 DPI 1-Bit WYSIWYG Studio & Feed Simulation
- **Exact thermal dot preview:** See the real 1-bit monochrome bitmap sent to the printhead, framed by top and side millimeter rulers and orange paper boundary masks.
- **Drag-to-position with magnetic center snap:** Nudge labels horizontally right on the preview canvas, scale by percentage (`30%` to `250%`), fit-to-width, or set exact millimeter widths.
- **Thermal quality tuning:** Adjust printhead heat density (`0–4`), switch between **Sharp Threshold** (crisp barcodes, QR codes, shipping labels, text) and **Floyd-Steinberg Dithering** (photos & gradients), plus contrast and inversion controls.
- **Animated real-speed paper-feed simulation:** Preview how your strip or page will emerge from the printer before spending a millimeter of thermal paper.

### 3. Direct-USB Native Transport (Zero Windows Print Spooler)
- **Bypasses Windows Spooler entirely:** Discovers the printer via Win32 `SetupDiGetClassDevs` (`GUID_DEVINTERFACE_USBPRINT`) and writes paced 4 KB packets directly to the USB device handle.
- **Live hardware telemetry:** Polls real-time printer status (`10 FF 40`), battery percentage & charging state (`10 FF 50 F1`), model, firmware, and serial number (`10 FF 20 F0/F1/F2`).
- **Pre-flight & post-print verification:** Confirms `0x00 Ready` before streaming and waits for motor completion (`0x00`) after every job — eliminating silent drops and cut-off pages.
- **One-click legacy Spooler cleaner:** Clears stuck Windows `A10a_USB` print queues straight from the diagnostics drawer.

### 4. Zero-Friction Daily Workflows
- **Quick-start scenario cards:** One click to jump into 55 mm adhesive strips, full A4 documents/manuals, or percentage-scaled labels on A4.
- **Instant `Ctrl+V` clipboard paste:** Screenshot any barcode, shipping label, or diagram and paste it straight into the print queue.
- **Guided Front/Back A4 Duplex:** Step-by-step prompts to print multi-page PDFs double-sided on single A4 sheets.
- **Continuous Repeat Loop & Mid-Batch Resume:** Print multiple copies with a tear-off countdown timer; if the printer disconnects or enters standby mid-batch, resume cleanly from the exact next copy.

---

## Direct-USB Protocol Reference

For developers and tinkerers reverse-engineering cheap PeriPage / A10a USB thermal printers (`VID_353D&PID_1341`), A10a Print Studio implements the following raw USB command set inside [Services/A10aUsbTransport.cs](Services/A10aUsbTransport.cs) and [Services/MediaRenderer.cs](Services/MediaRenderer.cs):

| Command (Hex) | Purpose |
| :--- | :--- |
| `10 FF 40` | Query live hardware status (`0x00` Ready, `0x01` Printing, `0x02` Cover/Paper error, `0x04` Busy/Paper sensor, `0x08` Overheat/Battery) |
| `10 FF 50 F1` | Query battery percentage (`0–100%`) and charging state (`0x02`) |
| `10 FF 20 F0` / `F1` / `F2` | Query ASCII model name, firmware version, and serial number |
| `10 FF FE 01 ... 1D 76 30 ... 10 50 10 FF FE 45` | Paced 4 KB PeriPage / ESC/POS raster print packet with heat density and paper feed |

---

## Troubleshooting & FAQ

<details>
<summary><strong>The printer LED is on, but Windows / A10a Print Studio says "Standby / Offline"</strong></summary>

On A10a and PeriPage A4 clones, the power LED stays lit whenever USB power is connected for charging — even while the USB controller is asleep. **Hold the physical power button for 2–3 seconds** until the printer wakes up. A10a Print Studio automatically detects the wake event and resumes printing.
</details>

<details>
<summary><strong>Printing stops with Status 0x02 or 0x04 (Paper / Cover Sensor Error)</strong></summary>

1. Open and firmly snap **both** left and right `OPEN` latches shut.
2. If you are using a narrow 55 mm or 58 mm roll inside the 204 mm A4 slot, ensure the paper physically covers the central optical sensor zone (`74–128 mm`). Use the built-in **Hardware Simulator** to verify the green `SENSORE CARTA OK` indicator.
</details>

<details>
<summary><strong>My 55 mm / 58 mm labels print off-center or cut off on one side</strong></summary>

Click **"Stampa Righello Reale (0–200 mm)"** in Step 1. Read the left and right millimeter markings printed on your actual roll, enter those two values (or drag the orange handles in the simulator to match), and save your custom paper profile. Every future print will align to the millimeter.
</details>

<details>
<summary><strong>Windows says "USB port busy" or old jobs are stuck</strong></summary>

Open the **Diagnostics Drawer** in the top-right status capsule and click the legacy Windows Print Spooler cleanup button to clear any stalled jobs from the Windows `A10a_USB` queue.
</details>

---

## Build from Source

Requires the **[.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)** on Windows 10/11.

```powershell
git clone https://github.com/tiadiff/A10aPrintStudio.git
cd A10aPrintStudio
dotnet build A10aPrintStudio.csproj -c Release
```

Run directly via:
```powershell
.\Launch-A10a-Print-Studio.bat
```
Or pass files directly to open straight into the interactive 203 DPI preview:
```powershell
.\Launch-A10a-Print-Studio.bat "C:\path\to\label.png" "C:\path\to\document.pdf"
```

---

## Support This Project

If **A10a Print Studio** rescued your budget Temu / AliExpress / Wish portable thermal printer and saved you hours of Windows driver headaches, please consider giving this repository a **Star** so other owners searching for an A10a / PeriPage A4 Windows solution can find it!

---

## License

Released under the [MIT License](LICENSE).
