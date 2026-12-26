using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using A10aPrintStudio.Models;
using A10aPrintStudio.Services;

namespace A10aPrintStudio.Controls;

/// <summary>
/// Interactive WYSIWYG thermal output preview & animated paper-feed simulator.
/// Displays true 1-bit monochrome 203 DPI pixels with mm rulers, shaded out-of-paper zones,
/// direct horizontal drag-to-offset (with magnetic center snap), and animated real-speed feed simulation.
/// </summary>
public sealed class ThermalPreviewControl : FrameworkElement
{
    private const double TopRulerH = 26.0;
    private const double LeftRulerW = 34.0;
    private const double SlotBarH = 16.0;

    private readonly DispatcherTimer _simTimer;
    private RenderedPrintJob? _job;
    private PaperProfile _profile = PaperProfile.CreateDefaults()[0];
    private double _horizontalOffsetMm;
    private double _zoomFactor = 1.0;
    private bool _showPaperMask = true;

    // Live feed simulation state
    private bool _isSimulating;
    private double _simProgress = 1.0; // 0..1

    // Direct horizontal drag state
    private bool _isDragging;
    private double _dragStartX;
    private double _dragStartOffsetMm;
    private double _liveDragDeltaMm;
    private Rect _imageRect;

    public event Action<double>? HorizontalOffsetChanged;
    public event Action<bool, string>? SimulationStateChanged;

    public ThermalPreviewControl()
    {
        Cursor = Cursors.SizeWE;
        _simTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(22) };
        _simTimer.Tick += SimTimer_Tick;
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            double clamped = Math.Clamp(value, 0.5, 2.5);
            if (Math.Abs(_zoomFactor - clamped) > 0.01)
            {
                _zoomFactor = clamped;
                InvalidateMeasure();
                InvalidateVisual();
            }
        }
    }

    public bool ShowPaperMask
    {
        get => _showPaperMask;
        set
        {
            if (_showPaperMask != value)
            {
                _showPaperMask = value;
                InvalidateVisual();
            }
        }
    }

    public bool IsSimulating => _isSimulating;

    public void UpdatePreview(RenderedPrintJob? job, PaperProfile profile, double horizontalOffsetMm)
    {
        _job = job;
        _profile = profile;
        _horizontalOffsetMm = horizontalOffsetMm;
        _liveDragDeltaMm = 0;
        if (!_isSimulating) _simProgress = 1.0;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void ToggleFeedSimulation()
    {
        if (_job == null) return;
        if (_isSimulating)
        {
            StopSimulation();
            return;
        }

        _isSimulating = true;
        _simProgress = 0.0;
        _simTimer.Start();
        SimulationStateChanged?.Invoke(true, "Simulazione uscita carta...");
        InvalidateVisual();
    }

    public void StopSimulation()
    {
        _simTimer.Stop();
        _isSimulating = false;
        _simProgress = 1.0;
        SimulationStateChanged?.Invoke(false, string.Empty);
        InvalidateVisual();
    }

    private void SimTimer_Tick(object? sender, EventArgs e)
    {
        if (_job == null)
        {
            StopSimulation();
            return;
        }

        // Simulate realistic 2x thermal feed speed (~26 mm/s so even an A4 sheet completes smoothly in ~10s)
        double stepMm = 26.0 * (_simTimer.Interval.TotalSeconds);
        double totalMm = Math.Max(15.0, _job.CanvasHeightMm);
        _simProgress += stepMm / totalMm;

        if (_simProgress >= 1.0)
        {
            _simProgress = 1.0;
            StopSimulation();
            return;
        }

        double currentMm = _simProgress * totalMm;
        SimulationStateChanged?.Invoke(true, $"Uscita simulata: {currentMm:0.#} / {totalMm:0.#} mm");
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double baseW = 540.0 * _zoomFactor;
        double imgH = 260.0;
        if (_job?.PreviewBitmap != null)
        {
            imgH = baseW * (_job.PreviewBitmap.PixelHeight / (double)Math.Max(1, _job.PreviewBitmap.PixelWidth));
        }
        return new Size(LeftRulerW + baseW + 16, TopRulerH + SlotBarH + imgH + 24);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var monoTf = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        double imgW = 540.0 * _zoomFactor;
        if (_job?.PreviewBitmap == null)
        {
            var emptyRect = new Rect(LeftRulerW, TopRulerH + SlotBarH, imgW, 200);
            dc.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(210, 207, 198)), 1), emptyRect, 10, 10);
            var ft = new FormattedText("Nessun file caricato", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTf, 13, new SolidColorBrush(Color.FromRgb(138, 134, 124)), dpiScale);
            dc.DrawText(ft, new Point(emptyRect.X + (emptyRect.Width - ft.Width) / 2, emptyRect.Y + 90));
            return;
        }

        var bmp = _job.PreviewBitmap;
        double imgH = imgW * (bmp.PixelHeight / (double)Math.Max(1, bmp.PixelWidth));
        double x0 = LeftRulerW;
        double y0 = TopRulerH + SlotBarH;
        _imageRect = new Rect(x0, y0, imgW, imgH);
        double pxPerMm = imgW / MediaRenderer.HeadWidthMm;

        // Top Millimeter Ruler (0..200 mm)
        var rulerPen = new Pen(new SolidColorBrush(Color.FromRgb(150, 146, 136)), 1);
        dc.DrawLine(rulerPen, new Point(x0, TopRulerH - 1), new Point(x0 + imgW, TopRulerH - 1));
        for (int mm = 0; mm <= 200; mm += 10)
        {
            double x = x0 + mm * pxPerMm;
            bool major = mm % 20 == 0;
            dc.DrawLine(rulerPen, new Point(x, major ? TopRulerH - 9 : TopRulerH - 5), new Point(x, TopRulerH - 1));
            if (major)
            {
                var ft = new FormattedText(mm.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTf, 9.5, new SolidColorBrush(Color.FromRgb(105, 101, 93)), dpiScale);
                dc.DrawText(ft, new Point(x - ft.Width / 2.0, 3));
            }
        }

        // Sleek A10a Exit Slot Bar right above the emerging paper
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromRgb(28, 28, 30)),
            null,
            new Rect(x0 - 4, TopRulerH + 2, imgW + 8, SlotBarH - 2),
            5, 5);

        // Visible clip height during feed simulation
        double visibleH = Math.Max(4, imgH * _simProgress);
        var visibleRect = new Rect(x0, y0, imgW, visibleH);

        // Left Millimeter Ruler (0..Height mm)
        dc.DrawLine(rulerPen, new Point(x0 - 2, y0), new Point(x0 - 2, y0 + visibleH));
        for (int mm = 0; mm <= (int)_job.CanvasHeightMm; mm += 10)
        {
            double y = y0 + mm * pxPerMm;
            if (y > y0 + visibleH) break;
            bool major = mm % 20 == 0;
            dc.DrawLine(rulerPen, new Point(major ? x0 - 9 : x0 - 6, y), new Point(x0 - 2, y));
            if (major)
            {
                var ft = new FormattedText(mm.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTf, 9, new SolidColorBrush(Color.FromRgb(105, 101, 93)), dpiScale);
                dc.DrawText(ft, new Point(x0 - 12 - ft.Width, y - 5));
            }
        }

        // Soft paper drop shadow
        dc.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(24, 20, 20, 18)),
            null,
            new Rect(x0 + 3, y0 + 3, imgW, visibleH));

        // Thermal 1-bit bitmap (clipped by feed simulation progress and shifted live while dragging!)
        dc.PushClip(new RectangleGeometry(visibleRect));
        dc.DrawRectangle(Brushes.White, null, visibleRect);

        double liveShiftPx = _liveDragDeltaMm * pxPerMm;
        // During feed simulation, paper emerges from the top slot (bottom of printed strip appears first or top scrolls down)
        double drawY = _isSimulating ? y0 - (imgH - visibleH) : y0;
        dc.DrawImage(bmp, new Rect(x0 + liveShiftPx, drawY, imgW, imgH));

        // Shaded out-of-paper zones (shows exact roll boundaries vs unused 204 mm head)
        if (_showPaperMask)
        {
            double leftPaperX = x0 + _profile.PaperLeftMm * pxPerMm;
            double rightPaperX = x0 + _profile.PaperRightMm * pxPerMm;
            var maskBrush = new SolidColorBrush(Color.FromArgb(128, 224, 221, 212));
            var edgePen = new Pen(new SolidColorBrush(Color.FromRgb(232, 80, 26)), 1.5) { DashStyle = DashStyles.Dash };

            if (leftPaperX > x0 + 1)
            {
                dc.DrawRectangle(maskBrush, null, new Rect(x0, y0, leftPaperX - x0, visibleH));
                dc.DrawLine(edgePen, new Point(leftPaperX, y0), new Point(leftPaperX, y0 + visibleH));
            }
            if (x0 + imgW - rightPaperX > 1)
            {
                dc.DrawRectangle(maskBrush, null, new Rect(rightPaperX, y0, (x0 + imgW) - rightPaperX, visibleH));
                dc.DrawLine(edgePen, new Point(rightPaperX, y0), new Point(rightPaperX, y0 + visibleH));
            }

            // Paper center guide
            double centerX = x0 + _profile.CenterXMm * pxPerMm;
            dc.DrawLine(
                new Pen(new SolidColorBrush(Color.FromArgb(90, 16, 185, 129)), 1) { DashStyle = DashStyles.Dot },
                new Point(centerX, y0),
                new Point(centerX, y0 + visibleH));
        }

        // Glowing thermal printhead line at slot mouth while simulating
        if (_isSimulating)
        {
            dc.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(200, 232, 80, 26)),
                null,
                new Rect(x0, y0, imgW, 3));
        }

        dc.Pop();

        // Crisp paper outline border
        dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(190, 186, 176)), 1), visibleRect);

        // Live floating drag badge
        if (_isDragging)
        {
            double previewOffset = _horizontalOffsetMm + _liveDragDeltaMm;
            string txt = Math.Abs(previewOffset) < 0.05
                ? "SNAP CENTRO (0.0 mm)"
                : $"Offset X: {(previewOffset >= 0 ? "+" : "")}{previewOffset:0.0} mm";
            var ft = new FormattedText(txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, monoTf, 11, Brushes.White, dpiScale);
            double bx = x0 + (imgW - ft.Width - 16) / 2.0;
            double by = y0 + 14;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(232, 80, 26)), null, new Rect(bx, by, ft.Width + 16, ft.Height + 8), 7, 7);
            dc.DrawText(ft, new Point(bx + 8, by + 4));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (_job == null || _isSimulating) return;
        Point p = e.GetPosition(this);
        if (_imageRect.Contains(p))
        {
            _isDragging = true;
            _dragStartX = p.X;
            _dragStartOffsetMm = _horizontalOffsetMm;
            _liveDragDeltaMm = 0;
            CaptureMouse();
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging || _imageRect.Width <= 10) return;

        double mmPerPx = MediaRenderer.HeadWidthMm / _imageRect.Width;
        double rawDelta = (e.GetPosition(this).X - _dragStartX) * mmPerPx;
        double candidateOffset = Math.Clamp(_dragStartOffsetMm + rawDelta, -80.0, 80.0);

        // Magnetic center snap within ±1.5 mm
        if (Math.Abs(candidateOffset) < 1.5) candidateOffset = 0.0;
        else candidateOffset = Math.Round(candidateOffset * 2.0) / 2.0;

        _liveDragDeltaMm = candidateOffset - _dragStartOffsetMm;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_isDragging) return;
        _isDragging = false;
        ReleaseMouseCapture();

        double finalOffset = Math.Round((_dragStartOffsetMm + _liveDragDeltaMm) * 2.0) / 2.0;
        _liveDragDeltaMm = 0;
        if (Math.Abs(finalOffset - _horizontalOffsetMm) > 0.01)
        {
            _horizontalOffsetMm = finalOffset;
            HorizontalOffsetChanged?.Invoke(finalOffset);
        }
        InvalidateVisual();
    }
}
