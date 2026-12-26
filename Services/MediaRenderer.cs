using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using A10aPrintStudio.Models;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace A10aPrintStudio.Services;

public sealed class RenderedPrintJob
{
    public string Title { get; init; } = string.Empty;
    public byte[] PacketBytes { get; init; } = [];
    public BitmapSource PreviewBitmap { get; init; } = null!;
    public double CanvasHeightMm { get; init; }
    public double ContentLeftMm { get; init; }
    public double ContentRightMm { get; init; }
    public double LabelWidthMm { get; init; }
    public int ItemCount { get; init; }
    public bool HasHorizontalOverflow { get; init; }
    public string OverflowWarning { get; init; } = string.Empty;
    public double EstimatedSeconds => Math.Max(3.0, CanvasHeightMm / 12.5);
}

public static class MediaRenderer
{
    public const double PrinterDpi = 203.0;
    public const double PxPerMm = PrinterDpi / 25.4;
    public const int HeadWidthBytes = 204;
    public const int HeadWidthPx = HeadWidthBytes * 8; // 1632 px = 204.2 mm
    public const double HeadWidthMm = HeadWidthPx / PxPerMm;

    private sealed class SourcePageImage
    {
        public required string Label { get; init; }
        public required BitmapSource Bitmap { get; init; }
        public double NaturalWidthMm { get; init; }
        public double NaturalHeightMm { get; init; }
    }

    public static PrintQueueItem CreateClipboardQueueItem(BitmapSource clipboardBitmap)
    {
        BitmapSource frozen = clipboardBitmap.IsFrozen ? clipboardBitmap : clipboardBitmap.Clone();
        if (!frozen.IsFrozen) frozen.Freeze();

        double dpiX = frozen.DpiX > 10 ? frozen.DpiX : 96.0;
        double dpiY = frozen.DpiY > 10 ? frozen.DpiY : 96.0;
        return new PrintQueueItem
        {
            CustomDisplayName = $"Appunti_{DateTime.Now:HHmmss}.png",
            InMemoryBitmap = frozen,
            IsPdf = false,
            PageCount = 1,
            SourceWidthPx = frozen.PixelWidth,
            SourceHeightPx = frozen.PixelHeight,
            SourceDpiX = dpiX,
            SourceDpiY = dpiY,
            NaturalWidthMm = frozen.PixelWidth * 25.4 / dpiX,
            NaturalHeightMm = frozen.PixelHeight * 25.4 / dpiY,
            Thumbnail = CreateThumbnail(frozen, 220)
        };
    }

    public static async Task<PrintQueueItem> LoadQueueItemAsync(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".pdf")
        {
            var storageFile = await StorageFile.GetFileFromPathAsync(filePath);
            var pdfDoc = await PdfDocument.LoadFromFileAsync(storageFile);
            int count = (int)pdfDoc.PageCount;

            using var firstPage = pdfDoc.GetPage(0);
            double naturalW = firstPage.Size.Width * 25.4 / 96.0;
            double naturalH = firstPage.Size.Height * 25.4 / 96.0;
            var thumb = await RenderPdfPageToBitmapAsync(firstPage, 220);

            return new PrintQueueItem
            {
                FilePath = filePath,
                IsPdf = true,
                PageCount = Math.Max(1, count),
                SourceWidthPx = (int)Math.Round(naturalW * PxPerMm),
                SourceHeightPx = (int)Math.Round(naturalH * PxPerMm),
                SourceDpiX = PrinterDpi,
                SourceDpiY = PrinterDpi,
                NaturalWidthMm = naturalW,
                NaturalHeightMm = naturalH,
                Thumbnail = thumb
            };
        }

        BitmapSource loaded = LoadImageFile(filePath);
        double dpiX = loaded.DpiX > 10 ? loaded.DpiX : 96.0;
        double dpiY = loaded.DpiY > 10 ? loaded.DpiY : 96.0;

        return new PrintQueueItem
        {
            FilePath = filePath,
            IsPdf = false,
            PageCount = 1,
            SourceWidthPx = loaded.PixelWidth,
            SourceHeightPx = loaded.PixelHeight,
            SourceDpiX = dpiX,
            SourceDpiY = dpiY,
            NaturalWidthMm = loaded.PixelWidth * 25.4 / dpiX,
            NaturalHeightMm = loaded.PixelHeight * 25.4 / dpiY,
            Thumbnail = CreateThumbnail(loaded, 220)
        };
    }

    public static RenderedPrintJob BuildCalibrationRulerJob(int density = 2)
    {
        int hPx = (int)Math.Round(26.0 * PxPerMm);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, HeadWidthPx, hPx));

            double yTop = 4.0 * PxPerMm;
            double yBot = 20.0 * PxPerMm;
            var thickPen = new Pen(Brushes.Black, 1.3 * PxPerMm);
            var thinPen = new Pen(Brushes.Black, 0.45 * PxPerMm);
            var subPen = new Pen(Brushes.Black, 0.28 * PxPerMm);
            thickPen.Freeze();
            thinPen.Freeze();
            subPen.Freeze();

            dc.DrawLine(thickPen, new Point(0, yTop), new Point(HeadWidthPx, yTop));
            dc.DrawLine(thickPen, new Point(0, yBot), new Point(HeadWidthPx, yBot));

            var tf = new Typeface(new FontFamily("Arial"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            for (int mm = 0; mm <= 200; mm += 5)
            {
                double x = mm * PxPerMm;
                if (mm % 10 == 0)
                {
                    dc.DrawLine(thinPen, new Point(x, yTop), new Point(x, yBot));
                    var ft = new FormattedText(
                        mm.ToString(CultureInfo.InvariantCulture),
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        tf,
                        24,
                        Brushes.Black,
                        1.0);
                    dc.DrawText(ft, new Point(x + 4, 8.2 * PxPerMm));
                }
                else
                {
                    dc.DrawLine(subPen, new Point(x, yTop), new Point(x, yTop + 3.5 * PxPerMm));
                    dc.DrawLine(subPen, new Point(x, yBot - 3.5 * PxPerMm), new Point(x, yBot));
                }
            }
        }

        var rtb = RenderToBitmap(dv, HeadWidthPx, hPx);
        (byte[] packet, BitmapSource monoPreview) = PackToPeriPage(rtb, density, 175, 1.0, false, BinarizationMode.ThresholdSharp);

        return new RenderedPrintJob
        {
            Title = "Righello di Calibrazione (0–200 mm)",
            PacketBytes = packet,
            PreviewBitmap = monoPreview,
            CanvasHeightMm = hPx / PxPerMm,
            ContentLeftMm = 0,
            ContentRightMm = 200,
            LabelWidthMm = 200,
            ItemCount = 1
        };
    }

    public static async Task<List<RenderedPrintJob>> BuildJobsAsync(
        IReadOnlyList<PrintQueueItem> queue,
        PaperProfile profile,
        PrintLayoutOptions options)
    {
        if (queue.Count == 0) return [];

        var expanded = new List<SourcePageImage>();
        int globalMult = Math.Clamp(options.RepeatAllMultiplier, 1, 50);

        for (int m = 0; m < globalMult; m++)
        {
            foreach (var item in queue)
            {
                var pages = await LoadItemPagesAsync(item);
                for (int c = 0; c < item.Copies; c++)
                {
                    foreach (var p in pages) expanded.Add(p);
                }
            }
        }

        if (expanded.Count == 0) return [];

        if (options.BatchMode == BatchMode.ContinuousStrip)
        {
            string title = expanded.Count == 1
                ? expanded[0].Label
                : $"Striscia Continua ({expanded.Count} elementi)";
            return [ComposeSingleJob(expanded, title, profile, options)];
        }

        var jobs = new List<RenderedPrintJob>(expanded.Count);
        for (int i = 0; i < expanded.Count; i++)
        {
            string title = options.BatchMode == BatchMode.GuidedDuplexA4
                ? $"{(i % 2 == 0 ? "FRONTE" : "RETRO")} · {expanded[i].Label}"
                : $"{expanded[i].Label} ({i + 1}/{expanded.Count})";
            jobs.Add(ComposeSingleJob([expanded[i]], title, profile, options));
        }

        return jobs;
    }

    private static RenderedPrintJob ComposeSingleJob(
        List<SourcePageImage> pages,
        string title,
        PaperProfile profile,
        PrintLayoutOptions options)
    {
        var placements = new List<(BitmapSource Bitmap, double XMm, double YMm, double WMm, double HMm)>();
        double curY = Math.Max(0.0, profile.TopMarginMm);
        double minLeft = double.MaxValue;
        double maxRight = double.MinValue;
        double maxWidthUsed = 0.0;

        foreach (var page in pages)
        {
            BitmapSource bmp = page.Bitmap;
            double natW = page.NaturalWidthMm;
            double natH = page.NaturalHeightMm;

            bool shouldRotate = options.OrientationMode switch
            {
                OrientationMode.Rotate90 => true,
                OrientationMode.KeepOriginal => false,
                _ => bmp.PixelWidth > bmp.PixelHeight
            };

            if (shouldRotate)
            {
                bmp = Rotate90(bmp);
                (natW, natH) = (natH, natW);
            }

            double aspect = bmp.PixelHeight / (double)Math.Max(1, bmp.PixelWidth);
            double drawW = options.ScaleMode switch
            {
                ScaleMode.FitToPaperWidth => profile.PrintableWidthMm,
                ScaleMode.PercentOfNatural => Math.Max(5.0, natW * (options.ScalePercent / 100.0)),
                ScaleMode.ExactWidthMm => Math.Clamp(options.ExactWidthMm, 5.0, HeadWidthMm),
                _ => profile.PrintableWidthMm
            };

            drawW = Math.Clamp(drawW, 5.0, HeadWidthMm);
            double drawH = drawW * aspect;
            double targetCenter = profile.CenterXMm + options.HorizontalOffsetMm;
            double xMm = targetCenter - (drawW / 2.0);
            double clampedX = Math.Clamp(xMm, 0.0, Math.Max(0.0, HeadWidthMm - drawW));

            placements.Add((bmp, clampedX, curY, drawW, drawH));
            minLeft = Math.Min(minLeft, clampedX);
            maxRight = Math.Max(maxRight, clampedX + drawW);
            maxWidthUsed = Math.Max(maxWidthUsed, drawW);

            curY += drawH + Math.Max(0.0, profile.GapMm);
        }

        double totalHeightMm = (curY - Math.Max(0.0, profile.GapMm)) + Math.Max(0.0, profile.BottomFeedMm);
        int hPx = Math.Clamp((int)Math.Ceiling(totalHeightMm * PxPerMm), 32, 32000);

        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, HeadWidthPx, hPx));

            Pen? cutPen = null;
            if (options.DrawCutLines && placements.Count > 1 && profile.GapMm >= 3.0)
            {
                cutPen = new Pen(Brushes.Black, 0.35 * PxPerMm)
                {
                    DashStyle = new DashStyle([8, 8], 0)
                };
                cutPen.Freeze();
            }

            for (int i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                dc.DrawImage(p.Bitmap, new Rect(p.XMm * PxPerMm, p.YMm * PxPerMm, p.WMm * PxPerMm, p.HMm * PxPerMm));

                if (cutPen != null && i < placements.Count - 1)
                {
                    double cutY = (p.YMm + p.HMm + (profile.GapMm / 2.0)) * PxPerMm;
                    double x1 = Math.Max(0, profile.PaperLeftMm + 1.5) * PxPerMm;
                    double x2 = Math.Min(HeadWidthMm, profile.PaperRightMm - 1.5) * PxPerMm;
                    dc.DrawLine(cutPen, new Point(x1, cutY), new Point(x2, cutY));
                }
            }
        }

        var rtb = RenderToBitmap(dv, HeadWidthPx, hPx);
        (byte[] packet, BitmapSource monoPreview) = PackToPeriPage(
            rtb, options.Density, options.Threshold, options.Contrast, options.InvertColors, options.BinarizationMode);

        double tol = 0.6;
        bool hasOverflow = minLeft < (profile.PaperLeftMm - tol) || maxRight > (profile.PaperRightMm + tol);
        string warning = hasOverflow
            ? $"Fuori bordo carta: stampa {minLeft:0.#}–{maxRight:0.#} mm vs carta {profile.PaperLeftMm:0.#}–{profile.PaperRightMm:0.#} mm. Trascina l'etichetta al centro o riduci la larghezza."
            : string.Empty;

        return new RenderedPrintJob
        {
            Title = title,
            PacketBytes = packet,
            PreviewBitmap = monoPreview,
            CanvasHeightMm = hPx / PxPerMm,
            ContentLeftMm = minLeft == double.MaxValue ? 0 : minLeft,
            ContentRightMm = maxRight == double.MinValue ? 0 : maxRight,
            LabelWidthMm = maxWidthUsed,
            ItemCount = placements.Count,
            HasHorizontalOverflow = hasOverflow,
            OverflowWarning = warning
        };
    }

    private static async Task<List<SourcePageImage>> LoadItemPagesAsync(PrintQueueItem item)
    {
        if (item.InMemoryBitmap != null)
        {
            return
            [
                new SourcePageImage
                {
                    Label = item.FileName,
                    Bitmap = item.InMemoryBitmap,
                    NaturalWidthMm = item.NaturalWidthMm,
                    NaturalHeightMm = item.NaturalHeightMm
                }
            ];
        }

        if (!item.IsPdf)
        {
            var bmp = LoadImageFile(item.FilePath);
            return
            [
                new SourcePageImage
                {
                    Label = item.FileName,
                    Bitmap = bmp,
                    NaturalWidthMm = item.NaturalWidthMm,
                    NaturalHeightMm = item.NaturalHeightMm
                }
            ];
        }

        var result = new List<SourcePageImage>();
        var storageFile = await StorageFile.GetFileFromPathAsync(item.FilePath);
        var pdfDoc = await PdfDocument.LoadFromFileAsync(storageFile);
        var indices = item.ResolvePageIndices();

        foreach (int idx in indices)
        {
            if (idx < 0 || idx >= pdfDoc.PageCount) continue;
            using var page = pdfDoc.GetPage((uint)idx);
            double natW = page.Size.Width * 25.4 / 96.0;
            double natH = page.Size.Height * 25.4 / 96.0;
            uint targetW = (uint)Math.Clamp(Math.Round(Math.Max(natW, natH) * PxPerMm), 800, 2400);
            var bmp = await RenderPdfPageToBitmapAsync(page, targetW);
            result.Add(new SourcePageImage
            {
                Label = $"{item.FileName} [pag. {idx + 1}]",
                Bitmap = bmp,
                NaturalWidthMm = natW,
                NaturalHeightMm = natH
            });
        }

        return result;
    }

    private static async Task<BitmapSource> RenderPdfPageToBitmapAsync(PdfPage page, uint targetLongEdgePx)
    {
        double w = page.Size.Width;
        double h = page.Size.Height;
        double scale = targetLongEdgePx / Math.Max(w, h);
        uint dstW = Math.Max(1, (uint)Math.Round(w * scale));
        uint dstH = Math.Max(1, (uint)Math.Round(h * scale));

        using var memStream = new InMemoryRandomAccessStream();
        var opts = new PdfPageRenderOptions
        {
            DestinationWidth = dstW,
            DestinationHeight = dstH,
            BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255)
        };
        await page.RenderToStreamAsync(memStream, opts);
        memStream.Seek(0);

        using var netStream = memStream.AsStreamForRead();
        using var copy = new MemoryStream();
        await netStream.CopyToAsync(copy);
        copy.Position = 0;

        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = copy;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    private static BitmapSource LoadImageFile(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(bytes);
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.StreamSource = ms;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }

    private static BitmapSource CreateThumbnail(BitmapSource src, int maxPx)
    {
        double scale = Math.Min(1.0, maxPx / (double)Math.Max(src.PixelWidth, src.PixelHeight));
        if (scale >= 0.99) return src;
        var tb = new TransformedBitmap(src, new ScaleTransform(scale, scale));
        tb.Freeze();
        return tb;
    }

    private static BitmapSource Rotate90(BitmapSource src)
    {
        var tb = new TransformedBitmap(src, new RotateTransform(90));
        tb.Freeze();
        return tb;
    }

    private static RenderTargetBitmap RenderToBitmap(DrawingVisual dv, int widthPx, int heightPx)
    {
        var rtb = new RenderTargetBitmap(widthPx, heightPx, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    public static (byte[] Packet, BitmapSource MonoPreview) PackToPeriPage(
        BitmapSource source,
        int density,
        int threshold,
        double contrast,
        bool invertColors,
        BinarizationMode mode)
    {
        int widthPx = source.PixelWidth;
        int heightPx = source.PixelHeight;
        int widthBytes = widthPx / 8;
        int stride = widthPx * 4;
        byte[] bgra = new byte[stride * heightPx];
        source.CopyPixels(bgra, stride, 0);

        byte[] raster = new byte[widthBytes * heightPx];
        byte[] previewBgra = new byte[stride * heightPx];
        double clampedContrast = Math.Clamp(contrast, 0.5, 2.2);

        if (mode == BinarizationMode.FloydSteinbergDither)
        {
            float[] lum = new float[widthPx * heightPx];
            for (int y = 0; y < heightPx; y++)
            {
                int rowSrc = y * stride;
                int rowLum = y * widthPx;
                for (int x = 0; x < widthPx; x++)
                {
                    int idx = rowSrc + x * 4;
                    lum[rowLum + x] = AdjustLuma(ComputeLuminanceOnWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], bgra[idx + 3]), clampedContrast, invertColors);
                }
            }

            float cutoff = Math.Clamp(threshold, 1, 254);
            for (int y = 0; y < heightPx; y++)
            {
                int rowLum = y * widthPx;
                int rowDst = y * widthBytes;
                int rowPrev = y * stride;
                for (int x = 0; x < widthPx; x++)
                {
                    float oldVal = lum[rowLum + x];
                    bool isBlack = oldVal < cutoff;
                    float err = oldVal - (isBlack ? 0f : 255f);

                    if (isBlack) raster[rowDst + (x >> 3)] |= (byte)(0x80 >> (x & 7));

                    byte pCol = isBlack ? (byte)22 : (byte)255;
                    int pIdx = rowPrev + x * 4;
                    previewBgra[pIdx] = pCol;
                    previewBgra[pIdx + 1] = pCol;
                    previewBgra[pIdx + 2] = pCol;
                    previewBgra[pIdx + 3] = 255;

                    if (x + 1 < widthPx) lum[rowLum + x + 1] += err * (7f / 16f);
                    if (y + 1 < heightPx)
                    {
                        int nextRow = rowLum + widthPx;
                        if (x > 0) lum[nextRow + x - 1] += err * (3f / 16f);
                        lum[nextRow + x] += err * (5f / 16f);
                        if (x + 1 < widthPx) lum[nextRow + x + 1] += err * (1f / 16f);
                    }
                }
            }
        }
        else
        {
            int cutoff = Math.Clamp(threshold, 1, 254);
            for (int y = 0; y < heightPx; y++)
            {
                int rowSrc = y * stride;
                int rowDst = y * widthBytes;
                for (int bx = 0; bx < widthBytes; bx++)
                {
                    byte bOut = 0;
                    int pxStart = bx * 8;
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int idx = rowSrc + (pxStart + bit) * 4;
                        int luma = AdjustLuma(ComputeLuminanceOnWhite(bgra[idx + 2], bgra[idx + 1], bgra[idx], bgra[idx + 3]), clampedContrast, invertColors);
                        bool isBlack = luma < cutoff;
                        if (isBlack) bOut |= (byte)(0x80 >> bit);
                        byte pCol = isBlack ? (byte)22 : (byte)255;
                        previewBgra[idx] = pCol;
                        previewBgra[idx + 1] = pCol;
                        previewBgra[idx + 2] = pCol;
                        previewBgra[idx + 3] = 255;
                    }
                    raster[rowDst + bx] = bOut;
                }
            }
        }

        byte clampedDensity = (byte)Math.Clamp(density, 0, 4);
        byte[] header =
        [
            0x10, 0xFF, 0xFE, 0x01,
            0x10, 0xFF, 0x10, 0x03, 0x01,
            0x1B, 0x40, 0x00,
            0x10, 0xFF, 0x10, 0x00, clampedDensity,
            0x1B, 0x61, 0x01,
            0x1D, 0x76, 0x30, 0x00,
            (byte)(widthBytes & 0xFF),
            (byte)((widthBytes >> 8) & 0xFF),
            (byte)(heightPx & 0xFF),
            (byte)((heightPx >> 8) & 0xFF)
        ];
        byte[] tail = [0x10, 0x50, 0x10, 0xFF, 0xFE, 0x45];

        byte[] packet = new byte[header.Length + raster.Length + tail.Length];
        System.Buffer.BlockCopy(header, 0, packet, 0, header.Length);
        System.Buffer.BlockCopy(raster, 0, packet, header.Length, raster.Length);
        System.Buffer.BlockCopy(tail, 0, packet, header.Length + raster.Length, tail.Length);

        var previewBmp = BitmapSource.Create(widthPx, heightPx, 96, 96, PixelFormats.Bgra32, null, previewBgra, stride);
        previewBmp.Freeze();

        return (packet, previewBmp);
    }

    private static int ComputeLuminanceOnWhite(byte r, byte g, byte b, byte a)
    {
        if (a < 255)
        {
            r = (byte)((r * a + 255 * (255 - a)) / 255);
            g = (byte)((g * a + 255 * (255 - a)) / 255);
            b = (byte)((b * a + 255 * (255 - a)) / 255);
        }
        return (77 * r + 150 * g + 29 * b) >> 8;
    }

    private static int AdjustLuma(int luma, double contrast, bool invert)
    {
        if (Math.Abs(contrast - 1.0) > 0.01)
        {
            luma = (int)Math.Round((luma - 128.0) * contrast + 128.0);
            luma = Math.Clamp(luma, 0, 255);
        }
        return invert ? 255 - luma : luma;
    }
}
