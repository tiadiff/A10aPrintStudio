using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using A10aPrintStudio.Models;
using A10aPrintStudio.Services;

namespace A10aPrintStudio.Controls;

/// <summary>
/// Interactive physical simulator of the A10a portable thermal printer.
/// Users can directly drag the paper roll horizontally across the 204.2 mm thermal slot,
/// drag the left/right orange edge handles to match physical paper edges or ruler readings,
/// and see real-time optical sensor coverage and LED state.
/// </summary>
public sealed class A10aHardwareSimulator : FrameworkElement
{
    private enum DragMode { None, MoveCenter, ResizeLeft, ResizeRight }

    private DragMode _dragMode = DragMode.None;
    private double _dragStartMouseX;
    private double _dragStartLeftMm;
    private double _dragStartRightMm;

    private double _paperLeftMm = 54.0;
    private double _paperRightMm = 109.0;
    private double _printableWidthMm = 44.0;
    private bool _showRulerOverlay = true;
    private bool _printerConnected;
    private bool _printerReady;
    private bool _printerBusy;

    // Layout geometry cached during OnRender for exact hit-testing
    private Rect _slotRect;
    private Rect _paperRect;
    private Rect _leftHandleRect;
    private Rect _rightHandleRect;

    public event Action<double, double, double>? GeometryChanged; // (paperWidthMm, centerXMm, printableWidthMm)

    public A10aHardwareSimulator()
    {
        MinHeight = 228;
        Cursor = Cursors.Arrow;
    }

    public double PaperLeftMm => _paperLeftMm;
    public double PaperRightMm => _paperRightMm;
    public double PaperWidthMm => Math.Max(20.0, _paperRightMm - _paperLeftMm);
    public double CenterXMm => (_paperLeftMm + _paperRightMm) / 2.0;

    public bool ShowRulerOverlay
    {
        get => _showRulerOverlay;
        set
        {
            if (_showRulerOverlay != value)
            {
                _showRulerOverlay = value;
                InvalidateVisual();
            }
        }
    }

    public void UpdateFromProfile(PaperProfile profile)
    {
        _paperLeftMm = Math.Clamp(profile.PaperLeftMm, 0.0, MediaRenderer.HeadWidthMm - 20.0);
        _paperRightMm = Math.Clamp(profile.PaperRightMm, _paperLeftMm + 20.0, MediaRenderer.HeadWidthMm);
        _printableWidthMm = Math.Clamp(profile.PrintableWidthMm, 10.0, PaperWidthMm);
        InvalidateVisual();
    }

    public void UpdateHardwareLed(bool connected, bool ready, bool busy)
    {
        if (_printerConnected != connected || _printerReady != ready || _printerBusy != busy)
        {
            _printerConnected = connected;
            _printerReady = ready;
            _printerBusy = busy;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 160 || h < 140) return;

        // Warm recessed desk pad
        var deskBrush = new SolidColorBrush(Color.FromRgb(236, 234, 227));
        dc.DrawRoundedRectangle(deskBrush, new Pen(new SolidColorBrush(Color.FromRgb(218, 214, 204)), 1), new Rect(0, 0, w, h), 14, 14);

        // Printer chassis geometry (proportional to A10a ~265 mm body, 204.2 mm active head)
        double sidePad = Math.Max(24.0, w * 0.045);
        double bodyX = sidePad;
        double bodyW = w - sidePad * 2;
        double bodyY = 18;
        double bodyH = 74;

        // Soft ambient shadow under A10a chassis
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(24, 20, 20, 18)),
            null,
            new Rect(bodyX + 2, bodyY + 5, bodyW, bodyH),
            16, 16);

        // White matte A10a body
        var bodyGrad = new LinearGradientBrush(
            Color.FromRgb(255, 255, 255),
            Color.FromRgb(245, 244, 240),
            90);
        dc.DrawRoundedRectangle(
            bodyGrad,
            new Pen(new SolidColorBrush(Color.FromRgb(208, 205, 196)), 1.2),
            new Rect(bodyX, bodyY, bodyW, bodyH),
            14, 14);

        // Top subtle seam line on chassis
        dc.DrawLine(
            new Pen(new SolidColorBrush(Color.FromRgb(232, 230, 224)), 1),
            new Point(bodyX + 14, bodyY + 18),
            new Point(bodyX + bodyW - 14, bodyY + 18));

        // Left & Right OPEN latches
        var monoTf = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var uiTf = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        double dpiScale = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        DrawLatch(dc, bodyX + 12, bodyY + 26, monoTf, dpiScale);
        DrawLatch(dc, bodyX + bodyW - 44, bodyY + 26, monoTf, dpiScale);

        // Model engraving on top-left
        DrawText(dc, "A10a · 203 DPI", bodyX + 16, bodyY + 4, 9.5, monoTf, Color.FromRgb(138, 134, 124), dpiScale);

        // Live Power LED indicator on right side
        Color ledColor = _printerReady
            ? Color.FromRgb(16, 185, 129)
            : _printerBusy
                ? Color.FromRgb(245, 158, 11)
                : _printerConnected
                    ? Color.FromRgb(220, 38, 38)
                    : Color.FromRgb(168, 164, 154);

        double ledX = bodyX + bodyW - 24;
        double ledY = bodyY + 9;
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(55, ledColor.R, ledColor.G, ledColor.B)), null, new Point(ledX, ledY), 7, 7);
        dc.DrawEllipse(new SolidColorBrush(ledColor), null, new Point(ledX, ledY), 3.6, 3.6);

        // Thermal output slot (204.2 mm active width)
        double slotMarginX = 54;
        double slotX = bodyX + slotMarginX;
        double slotW = Math.Max(120, bodyW - slotMarginX * 2);
        double slotY = bodyY + 47;
        double slotH = 12;
        _slotRect = new Rect(slotX, slotY, slotW, slotH);

        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(28, 28, 30)), null, _slotRect, 4, 4);

        double pxPerMm = slotW / MediaRenderer.HeadWidthMm;

        // Optical paper sensor zone indicator (74..128 mm)
        double sensX = slotX + PaperProfile.SensorZoneLeftMm * pxPerMm;
        double sensW = (PaperProfile.SensorZoneRightMm - PaperProfile.SensorZoneLeftMm) * pxPerMm;
        bool sensorCovered = _paperRightMm >= PaperProfile.SensorZoneLeftMm && _paperLeftMm <= PaperProfile.SensorZoneRightMm;
        Color sensCol = sensorCovered ? Color.FromRgb(16, 185, 129) : Color.FromRgb(245, 158, 11);

        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(40, sensCol.R, sensCol.G, sensCol.B)),
            new Pen(new SolidColorBrush(sensCol), 1),
            new Rect(sensX, bodyY + 26, sensW, 16),
            4, 4);
        DrawText(
            dc,
            sensorCovered ? "SENSORE CARTA OK" : "FUORI SENSORE",
            sensX + 6,
            bodyY + 28.5,
            8.5,
            monoTf,
            sensCol,
            dpiScale);

        // Calibrated green reference mark on chassis (~54..109 mm)
        double markX = slotX + 54.0 * pxPerMm;
        double markW = 55.0 * pxPerMm;
        dc.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(140, 16, 185, 129)),
            null,
            new Rect(markX, bodyY + bodyH - 4, markW, 3));

        // Emerging Paper Roll / A4 Sheet coming out of the slot!
        double paperX = slotX + _paperLeftMm * pxPerMm;
        double paperW = Math.Max(16, (_paperRightMm - _paperLeftMm) * pxPerMm);
        double paperY = slotY + 5;
        double paperH = Math.Max(82, h - paperY - 34);
        _paperRect = new Rect(paperX, paperY, paperW, paperH);

        // Paper shadow
        dc.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(26, 20, 20, 18)),
            null,
            new Rect(paperX + 3, paperY + 4, paperW, paperH));

        // Paper body (crisp white adhesive backing + inner printable area)
        dc.DrawRectangle(
            Brushes.White,
            new Pen(new SolidColorBrush(Color.FromRgb(180, 176, 166)), 1.2),
            _paperRect);

        // Safe printable band inside the paper
        double centerMm = CenterXMm;
        double safeHalf = Math.Min(_printableWidthMm, PaperWidthMm) / 2.0;
        double safeLeftX = slotX + Math.Max(_paperLeftMm, centerMm - safeHalf) * pxPerMm;
        double safeRightX = slotX + Math.Min(_paperRightMm, centerMm + safeHalf) * pxPerMm;
        if (safeRightX > safeLeftX + 2)
        {
            dc.DrawRectangle(
                new SolidColorBrush(Color.FromArgb(26, 232, 80, 26)),
                new Pen(new SolidColorBrush(Color.FromArgb(110, 232, 80, 26)), 1) { DashStyle = DashStyles.Dash },
                new Rect(safeLeftX, paperY + 6, safeRightX - safeLeftX, paperH - 12));
        }

        // Interactive simulated Calibration Ruler printed directly on the emerging strip!
        if (_showRulerOverlay)
        {
            double ryTop = paperY + 18;
            double ryBot = paperY + 54;
            dc.PushClip(new RectangleGeometry(_paperRect));
            var barPen = new Pen(new SolidColorBrush(Color.FromRgb(30, 30, 32)), 2);
            var tickPen = new Pen(new SolidColorBrush(Color.FromRgb(50, 50, 55)), 1);
            dc.DrawLine(barPen, new Point(slotX, ryTop), new Point(slotX + slotW, ryTop));
            dc.DrawLine(barPen, new Point(slotX, ryBot), new Point(slotX + slotW, ryBot));

            for (int mm = 0; mm <= 200; mm += 10)
            {
                double x = slotX + mm * pxPerMm;
                dc.DrawLine(tickPen, new Point(x, ryTop), new Point(x, ryBot));
                DrawText(dc, mm.ToString(CultureInfo.InvariantCulture), x + 3, ryTop + 11, 9.5, monoTf, Color.FromRgb(22, 22, 20), dpiScale);
            }
            dc.Pop();
        }

        // Centerline dashed axis
        double cX = slotX + centerMm * pxPerMm;
        dc.DrawLine(
            new Pen(new SolidColorBrush(Color.FromRgb(232, 80, 26)), 1.2) { DashStyle = DashStyles.Dot },
            new Point(cX, paperY),
            new Point(cX, paperY + paperH));

        // Center dimension label inside paper
        string centerCaption = PaperWidthMm >= 195
            ? "FOGLIO A4 INTERO · 204 mm"
            : $"← {PaperWidthMm:0.#} mm →  (X={centerMm:0.#})";
        DrawCenteredText(dc, centerCaption, paperX + paperW / 2.0, paperY + paperH - 22, 10, monoTf, Color.FromRgb(87, 84, 77), dpiScale);

        // Draggable Signal-Orange Left & Right Edge Handles
        double handleH = 34;
        double handleW = 10;
        double handleY = paperY + (paperH - handleH) / 2.0;
        _leftHandleRect = new Rect(paperX - handleW / 2.0, handleY, handleW, handleH);
        _rightHandleRect = new Rect(paperX + paperW - handleW / 2.0, handleY, handleW, handleH);

        DrawHandle(dc, _leftHandleRect, _dragMode == DragMode.ResizeLeft);
        DrawHandle(dc, _rightHandleRect, _dragMode == DragMode.ResizeRight);

        // Floating SX / DX exact mm callout badges near handles
        DrawBadge(dc, $"SX {_paperLeftMm:0.#}", Math.Max(6, paperX - 46), handleY - 22, monoTf, dpiScale);
        DrawBadge(dc, $"DX {_paperRightMm:0.#}", Math.Min(w - 58, paperX + paperW - 4), handleY - 22, monoTf, dpiScale);

        // Full 0..200 mm desk ruler along bottom edge
        double rulerY = h - 24;
        var rulerPen = new Pen(new SolidColorBrush(Color.FromRgb(168, 164, 154)), 1);
        dc.DrawLine(rulerPen, new Point(slotX, rulerY), new Point(slotX + slotW, rulerY));
        for (int mm = 0; mm <= 200; mm += 10)
        {
            double x = slotX + mm * pxPerMm;
            bool major = mm % 20 == 0;
            dc.DrawLine(rulerPen, new Point(x, rulerY), new Point(x, major ? rulerY + 6 : rulerY + 3.5));
            if (major)
            {
                DrawCenteredText(dc, $"{mm}", x, rulerY + 7, 9, monoTf, Color.FromRgb(120, 116, 108), dpiScale);
            }
        }
    }

    private static void DrawLatch(DrawingContext dc, double x, double y, Typeface tf, double dpiScale)
    {
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromRgb(240, 238, 232)),
            new Pen(new SolidColorBrush(Color.FromRgb(208, 204, 194)), 1),
            new Rect(x, y, 32, 16),
            4, 4);
        DrawCenteredText(dc, "OPEN", x + 16, y + 2.5, 7.5, tf, Color.FromRgb(138, 134, 124), dpiScale);
    }

    private static void DrawHandle(DrawingContext dc, Rect r, bool active)
    {
        var fill = new SolidColorBrush(active ? Color.FromRgb(212, 68, 18) : Color.FromRgb(232, 80, 26));
        dc.DrawRoundedRectangle(fill, new Pen(Brushes.White, 1.5), r, 4, 4);
        // Grip lines inside handle
        double midX = r.X + r.Width / 2.0;
        var gripPen = new Pen(Brushes.White, 1);
        dc.DrawLine(gripPen, new Point(midX, r.Y + 9), new Point(midX, r.Y + r.Height - 9));
    }

    private static void DrawBadge(DrawingContext dc, string text, double x, double y, Typeface tf, double dpiScale)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9.5, Brushes.White, dpiScale);
        var rect = new Rect(x, y, ft.Width + 10, ft.Height + 4);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(24, 24, 27)), null, rect, 5, 5);
        dc.DrawText(ft, new Point(x + 5, y + 2));
    }

    private static void DrawText(DrawingContext dc, string text, double x, double y, double size, Typeface tf, Color color, double dpiScale)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, new SolidColorBrush(color), dpiScale);
        dc.DrawText(ft, new Point(x, y));
    }

    private static void DrawCenteredText(DrawingContext dc, string text, double cx, double y, double size, Typeface tf, Color color, double dpiScale)
    {
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, new SolidColorBrush(color), dpiScale);
        dc.DrawText(ft, new Point(cx - ft.Width / 2.0, y));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point pos = e.GetPosition(this);

        if (_dragMode == DragMode.None)
        {
            Rect leftHit = Inflate(_leftHandleRect, 6);
            Rect rightHit = Inflate(_rightHandleRect, 6);
            if (leftHit.Contains(pos) || rightHit.Contains(pos))
                Cursor = Cursors.SizeWE;
            else if (_paperRect.Contains(pos))
                Cursor = Cursors.Hand;
            else
                Cursor = Cursors.Arrow;
            return;
        }

        if (_slotRect.Width <= 10) return;
        double mmPerPx = MediaRenderer.HeadWidthMm / _slotRect.Width;
        double deltaMm = (pos.X - _dragStartMouseX) * mmPerPx;

        if (_dragMode == DragMode.MoveCenter)
        {
            double width = _dragStartRightMm - _dragStartLeftMm;
            double newLeft = Math.Clamp(_dragStartLeftMm + deltaMm, 0.0, MediaRenderer.HeadWidthMm - width);
            double newCenter = newLeft + width / 2.0;

            // Gentle magnetic snap to calibrated 81.5 mm and exact center 102.1 mm
            if (Math.Abs(newCenter - 81.5) < 1.5) newCenter = 81.5;
            else if (Math.Abs(newCenter - 102.1) < 1.5) newCenter = 102.1;
            else newCenter = Math.Round(newCenter * 2.0) / 2.0;

            newLeft = Math.Clamp(newCenter - width / 2.0, 0.0, MediaRenderer.HeadWidthMm - width);
            _paperLeftMm = Math.Round(newLeft, 1);
            _paperRightMm = Math.Round(_paperLeftMm + width, 1);
        }
        else if (_dragMode == DragMode.ResizeLeft)
        {
            double newLeft = Math.Clamp(Math.Round((_dragStartLeftMm + deltaMm) * 2.0) / 2.0, 0.0, _paperRightMm - 20.0);
            _paperLeftMm = newLeft;
            _printableWidthMm = ComputeSafePrintableWidth(PaperWidthMm);
        }
        else if (_dragMode == DragMode.ResizeRight)
        {
            double newRight = Math.Clamp(Math.Round((_dragStartRightMm + deltaMm) * 2.0) / 2.0, _paperLeftMm + 20.0, MediaRenderer.HeadWidthMm);
            _paperRightMm = newRight;
            _printableWidthMm = ComputeSafePrintableWidth(PaperWidthMm);
        }

        InvalidateVisual();
        GeometryChanged?.Invoke(Math.Round(PaperWidthMm, 1), Math.Round(CenterXMm, 1), _printableWidthMm);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Point pos = e.GetPosition(this);
        _dragStartMouseX = pos.X;
        _dragStartLeftMm = _paperLeftMm;
        _dragStartRightMm = _paperRightMm;

        if (Inflate(_leftHandleRect, 6).Contains(pos)) _dragMode = DragMode.ResizeLeft;
        else if (Inflate(_rightHandleRect, 6).Contains(pos)) _dragMode = DragMode.ResizeRight;
        else if (_paperRect.Contains(pos)) _dragMode = DragMode.MoveCenter;
        else return;

        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
            InvalidateVisual();
        }
    }

    private static double ComputeSafePrintableWidth(double paperW) =>
        paperW >= 195.0 ? 204.0 : Math.Max(15.0, Math.Round(paperW - 11.0, 1));

    private static Rect Inflate(Rect r, double px) =>
        new(r.X - px, r.Y - px, r.Width + px * 2, r.Height + px * 2);
}
