using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace A10aPrintStudio.Services;

public sealed class A10aTelemetry
{
    public bool IsConnected { get; init; }
    public string DevicePath { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Firmware { get; init; } = string.Empty;
    public string SerialNumber { get; init; } = string.Empty;
    public int BatteryPercent { get; init; } = -1;
    public bool IsCharging { get; init; }
    public byte StatusCode { get; init; } = 0xFF;
    public string StatusTitle { get; init; } = "Non rilevata";
    public string StatusDetail { get; init; } = "La stampante è spenta o in standby USB.";
    public DateTime Timestamp { get; init; } = DateTime.Now;

    public bool IsReady => IsConnected && StatusCode == 0x00;
    public bool IsBusy => IsConnected && (StatusCode == 0x01 || StatusCode == 0x04);
    public bool HasHardwareError => IsConnected && StatusCode != 0x00 && !IsBusy;

    public string BatteryDisplay => BatteryPercent < 0
        ? "—"
        : IsCharging ? $"{BatteryPercent}% (in carica)" : $"{BatteryPercent}%";
}

public sealed class PrintTransferProgress
{
    public int BytesSent { get; init; }
    public int TotalBytes { get; init; }
    public string Phase { get; init; } = string.Empty;
    public double Percent => TotalBytes > 0 ? Math.Clamp(100.0 * BytesSent / TotalBytes, 0.0, 100.0) : 0.0;
}

public sealed class A10aUsbTransport : IDisposable
{
    // GUID_DEVINTERFACE_USBPRINT: {28d78fad-5a12-11d1-ae5b-0000f803a8c2}
    private static readonly Guid GuidDevInterfaceUsbPrint = new("28d78fad-5a12-11d1-ae5b-0000f803a8c2");
    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericReadWrite = 0xC0000000;
    private const uint FileShareReadWrite = 0x00000003;
    private const uint OpenExisting = 3;
    private const uint FileFlagOverlapped = 0x40000000;

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private bool _disposed;

    public static string? FindPresentDevicePath()
    {
        Guid guid = GuidDevInterfaceUsbPrint;
        IntPtr devInfo = SetupDiGetClassDevsW(ref guid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            string? fallback = null;
            uint index = 0;
            while (true)
            {
                var ifData = new SpDeviceInterfaceData
                {
                    cbSize = (uint)Marshal.SizeOf<SpDeviceInterfaceData>()
                };

                if (!SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref guid, index, ref ifData))
                {
                    break;
                }
                index++;

                SetupDiGetDeviceInterfaceDetailW(devInfo, ref ifData, IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
                if (requiredSize == 0)
                {
                    continue;
                }

                IntPtr detailBuf = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    int cbSize = IntPtr.Size == 8 ? 8 : 6;
                    Marshal.WriteInt32(detailBuf, cbSize);
                    if (SetupDiGetDeviceInterfaceDetailW(devInfo, ref ifData, detailBuf, requiredSize, out _, IntPtr.Zero))
                    {
                        string? path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                        if (string.IsNullOrWhiteSpace(path))
                        {
                            continue;
                        }

                        if (path.Contains("vid_353d&pid_1341", StringComparison.OrdinalIgnoreCase))
                        {
                            return path;
                        }

                        if (fallback == null && path.Contains("a10a", StringComparison.OrdinalIgnoreCase))
                        {
                            fallback = path;
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }

            return fallback;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }
    }

    public async Task<A10aTelemetry> ProbeAsync(bool lightweight = false, CancellationToken ct = default)
    {
        if (!await _ioLock.WaitAsync(lightweight ? 100 : 3000, ct))
        {
            // Lock busy (probably actively printing): return transient busy snapshot without disrupting I/O.
            return new A10aTelemetry
            {
                IsConnected = true,
                StatusCode = 0x01,
                StatusTitle = "Trasferimento USB attivo",
                StatusDetail = "Invio stampa in corso sulla porta USB."
            };
        }

        try
        {
            return await Task.Run(() => ProbeInternal(lightweight), ct);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static A10aTelemetry ProbeInternal(bool lightweight)
    {
        string? devPath = FindPresentDevicePath();
        if (string.IsNullOrEmpty(devPath))
        {
            return new A10aTelemetry
            {
                IsConnected = false,
                StatusCode = 0xFF,
                StatusTitle = "Spenta o in Standby",
                StatusDetail = "Non rilevata su USB (il LED può restare acceso solo per la ricarica). Tieni premuto il tasto accensione per 2-3 secondi."
            };
        }

        using var handle = OpenDevice(devPath);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            return new A10aTelemetry
            {
                IsConnected = false,
                DevicePath = devPath,
                StatusCode = 0xFE,
                StatusTitle = "Porta USB occupata",
                StatusDetail = $"Impossibile aprire la porta USB (Win32 error {err}). Chiudi eventuali altre app o svuota lo Spooler di Windows."
            };
        }

        try
        {
            using var fs = new FileStream(handle, FileAccess.ReadWrite, 4096, isAsync: true);
            byte[] statB = QuerySync(fs, [0x10, 0xFF, 0x40], 450);
            byte[] battB = QuerySync(fs, [0x10, 0xFF, 0x50, 0xF1], 450);

            string model = "A10a";
            string fw = "V1.0.2";
            string sn = string.Empty;

            if (!lightweight)
            {
                byte[] modelB = QuerySync(fs, [0x10, 0xFF, 0x20, 0xF0], 450);
                byte[] fwB = QuerySync(fs, [0x10, 0xFF, 0x20, 0xF1], 450);
                byte[] snB = QuerySync(fs, [0x10, 0xFF, 0x20, 0xF2], 450);

                string m = CleanAscii(modelB);
                string f = CleanAscii(fwB);
                string s = CleanAscii(snB);
                if (!string.IsNullOrEmpty(m)) model = m;
                if (!string.IsNullOrEmpty(f)) fw = f;
                if (!string.IsNullOrEmpty(s)) sn = s;
            }

            byte statusCode = statB.Length > 0 ? statB[0] : (byte)0xFF;
            int batt = battB.Length >= 2 ? Math.Clamp((int)battB[1], 0, 100) : -1;
            bool charging = battB.Length >= 2 && battB[0] == 0x02;

            (string title, string detail) = DecodeStatus(statusCode);
            return new A10aTelemetry
            {
                IsConnected = true,
                DevicePath = devPath,
                Model = model,
                Firmware = fw,
                SerialNumber = sn,
                BatteryPercent = batt,
                IsCharging = charging,
                StatusCode = statusCode,
                StatusTitle = title,
                StatusDetail = detail
            };
        }
        catch (Exception ex)
        {
            return new A10aTelemetry
            {
                IsConnected = false,
                DevicePath = devPath,
                StatusCode = 0xFD,
                StatusTitle = "Comunicazione USB in avvio",
                StatusDetail = $"La stampante si sta inizializzando o è appena andata in standby ({ex.Message})."
            };
        }
    }

    public async Task<A10aTelemetry> WaitForReadyAsync(
        IProgress<string>? statusMessage,
        TimeSpan maxWait,
        CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + maxWait;
        bool sawOffline = false;

        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            string? devPath = FindPresentDevicePath();
            if (string.IsNullOrEmpty(devPath))
            {
                sawOffline = true;
                statusMessage?.Report("A10a in standby/spenta: premi il tasto accensione per 2-3 s (partenza automatica)...");
                await Task.Delay(450, ct);
                continue;
            }

            if (sawOffline)
            {
                statusMessage?.Report("A10a rilevata! Attendo inizializzazione firmware USB (2,5 s)...");
                await Task.Delay(2500, ct);
                sawOffline = false;
            }

            var tel = await ProbeAsync(lightweight: false, ct);
            if (tel.IsReady)
            {
                statusMessage?.Report($"A10a PRONTA (0x00) • Batteria {tel.BatteryDisplay}");
                return tel;
            }

            if (tel.IsConnected)
            {
                statusMessage?.Report($"In attesa stato PRONTA (0x00) — stato attuale: {tel.StatusTitle} ({tel.StatusDetail})");
            }
            else
            {
                statusMessage?.Report(tel.StatusDetail);
            }

            await Task.Delay(600, ct);
        }

        throw new TimeoutException("Timeout in attesa che la A10a sia accesa e PRONTA (0x00).");
    }

    public async Task<A10aTelemetry> SendPacketDirectAsync(
        byte[] packet,
        int chunkSize = 4096,
        int chunkDelayMs = 5,
        IProgress<PrintTransferProgress>? progress = null,
        CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct);
        try
        {
            string? devPath = FindPresentDevicePath();
            if (string.IsNullOrEmpty(devPath))
            {
                throw new IOException("A10a disconnessa o in standby prima dell'invio.");
            }

            using var handle = OpenDevice(devPath);
            if (handle.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Impossibile aprire la porta USB diretta della A10a.");
            }

            using var fs = new FileStream(handle, FileAccess.ReadWrite, 4096, isAsync: true);

            // Final pre-flight status check inside the same handle
            byte[] preStat = await QueryAsync(fs, [0x10, 0xFF, 0x40], 600, ct);
            if (preStat.Length > 0 && preStat[0] != 0x00)
            {
                (string t, string d) = DecodeStatus(preStat[0]);
                throw new InvalidOperationException($"Stampante non pronta prima dell'invio: {t} — {d}");
            }

            int offset = 0;
            while (offset < packet.Length)
            {
                ct.ThrowIfCancellationRequested();
                int count = Math.Min(chunkSize, packet.Length - offset);
                using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                writeCts.CancelAfter(TimeSpan.FromSeconds(12));
                await fs.WriteAsync(packet.AsMemory(offset, count), writeCts.Token);
                offset += count;

                progress?.Report(new PrintTransferProgress
                {
                    BytesSent = offset,
                    TotalBytes = packet.Length,
                    Phase = $"Invio diretto USB: {offset:N0} / {packet.Length:N0} byte"
                });

                if (chunkDelayMs > 0 && offset < packet.Length)
                {
                    await Task.Delay(chunkDelayMs, ct);
                }
            }

            await fs.FlushAsync(ct);

            // Wait for motor / printhead to finish and return to 0x00
            progress?.Report(new PrintTransferProgress
            {
                BytesSent = packet.Length,
                TotalBytes = packet.Length,
                Phase = "Dati ricevuti: attendo fine avanzamento motore (0x00)..."
            });

            await Task.Delay(800, ct);
            var endWait = DateTime.UtcNow.AddSeconds(45);
            byte finalStat = 0x04;
            int finalBatt = -1;
            bool finalCharging = false;

            while (DateTime.UtcNow < endWait)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    byte[] sb = await QueryAsync(fs, [0x10, 0xFF, 0x40], 600, ct);
                    if (sb.Length > 0)
                    {
                        finalStat = sb[0];
                        if (finalStat == 0x00)
                        {
                            byte[] bb = await QueryAsync(fs, [0x10, 0xFF, 0x50, 0xF1], 500, ct);
                            if (bb.Length >= 2)
                            {
                                finalBatt = Math.Clamp((int)bb[1], 0, 100);
                                finalCharging = bb[0] == 0x02;
                            }
                            break;
                        }
                        if (finalStat != 0x01 && finalStat != 0x04)
                        {
                            break;
                        }
                    }
                }
                catch
                {
                    // Brief USB busy during print motor finish; keep polling until timeout.
                }
                await Task.Delay(450, ct);
            }

            (string title, string detail) = DecodeStatus(finalStat);
            return new A10aTelemetry
            {
                IsConnected = true,
                DevicePath = devPath,
                Model = "A10a",
                BatteryPercent = finalBatt,
                IsCharging = finalCharging,
                StatusCode = finalStat,
                StatusTitle = title,
                StatusDetail = detail
            };
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public static async Task<string> ClearLegacyWindowsQueueAsync()
    {
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"Get-PrintJob -PrinterName 'A10a_USB' -ErrorAction SilentlyContinue | Remove-PrintJob -ErrorAction SilentlyContinue; (Get-PrintJob -PrinterName 'A10a_USB' -ErrorAction SilentlyContinue | Measure-Object).Count\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return "Impossibile avviare il controllo coda Windows.";
                string stdout = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit(6000);
                return stdout == "0"
                    ? "Coda Windows A10a_USB pulita (0 job residui)."
                    : $"Pulizia coda completata (risposta: {stdout}).";
            }
            catch (Exception ex)
            {
                return $"Errore pulizia coda Windows: {ex.Message}";
            }
        });
    }

    public static (string Title, string Detail) DecodeStatus(byte code) => code switch
    {
        0x00 => ("PRONTA (0x00)", "Stampante pronta a ricevere la stampa via USB diretto."),
        0x01 => ("Stampa in corso (0x01)", "La stampante sta elaborando un lavoro."),
        0x02 => ("Errore carta / coperchio (0x02)", "Verifica che il coperchio sia chiuso su entrambi gli scatti OPEN e che la carta sia inserita."),
        0x04 => ("Occupata / Sensore carta (0x04)", "Motore in movimento oppure sensore carta / coperchio non agganciato. Se persiste, apri e richiudi bene entrambi i lati OPEN."),
        0x08 => ("Surriscaldamento / Batteria (0x08)", "Lascia raffreddare la testina termica o collega l'alimentazione USB."),
        _ => ($"Stato 0x{code:X2}", "Stato hardware non standard rilevato dal firmware A10a.")
    };

    private static SafeFileHandle OpenDevice(string devicePath) =>
        CreateFileW(devicePath, GenericReadWrite, FileShareReadWrite, IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);

    private static byte[] QuerySync(FileStream fs, byte[] cmd, int timeoutMs)
    {
        var wt = fs.WriteAsync(cmd, 0, cmd.Length);
        if (!wt.Wait(1200))
        {
            throw new TimeoutException("Timeout scrittura comando USB.");
        }
        byte[] buf = new byte[256];
        var rt = fs.ReadAsync(buf, 0, buf.Length);
        if (rt.Wait(timeoutMs) && rt.Result > 0)
        {
            byte[] res = new byte[rt.Result];
            Buffer.BlockCopy(buf, 0, res, 0, rt.Result);
            return res;
        }
        return [];
    }

    private static async Task<byte[]> QueryAsync(FileStream fs, byte[] cmd, int timeoutMs, CancellationToken ct)
    {
        using var writeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        writeCts.CancelAfter(1200);
        await fs.WriteAsync(cmd, writeCts.Token);

        byte[] buf = new byte[256];
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        readCts.CancelAfter(timeoutMs);
        try
        {
            int n = await fs.ReadAsync(buf, readCts.Token);
            if (n > 0)
            {
                byte[] res = new byte[n];
                Buffer.BlockCopy(buf, 0, res, 0, n);
                return res;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Read timeout: device had no immediate reply.
        }
        return [];
    }

    private static string CleanAscii(byte[] data)
    {
        if (data.Length == 0) return string.Empty;
        var sb = new StringBuilder(data.Length);
        foreach (byte b in data)
        {
            if (b >= 32 && b <= 126) sb.Append((char)b);
        }
        return sb.ToString().Trim();
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _ioLock.Dispose();
            _disposed = true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize,
        out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode,
        IntPtr lpSecurityAttributes, uint dwCreationDisposition,
        uint dwFlagsAndAttributes, IntPtr hTemplateFile);
}
