using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using A10aPrintStudio.Models;
using A10aPrintStudio.Services;
using Microsoft.Win32;

namespace A10aPrintStudio;

public partial class MainWindow : Window
{
    private static readonly string[] SupportedExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif", ".tif", ".tiff", ".pdf"];

    private readonly A10aUsbTransport _transport = new();
    private readonly AppSettings _settings;
    private readonly ObservableCollection<PaperProfile> _profiles;
    private readonly ObservableCollection<PrintQueueItem> _queue = [];
    private readonly PrintLayoutOptions _layout = new();

    private readonly DispatcherTimer _telemetryTimer;
    private readonly DispatcherTimer _previewDebounce;

    private int _currentStep;
    private bool _suppressUiEvents = true;
    private bool _isPrinting;
    private int _previewJobIndex;
    private List<RenderedPrintJob> _renderedJobs = [];
    private A10aTelemetry _lastTelemetry = new();
    private CancellationTokenSource? _printCts;
    private TaskCompletionSource<bool>? _duplexGate;

    public MainWindow()
    {
        InitializeComponent();

        _settings = ProfileStore.Load();
        _profiles = new ObservableCollection<PaperProfile>(_settings.Profiles);
        _layout.Density = Math.Clamp(_settings.DefaultDensity, 0, 4);
        _layout.Threshold = Math.Clamp(_settings.DefaultThreshold, 80, 235);

        ProfilesListBox.ItemsSource = _profiles;
        QueueListBox.ItemsSource = _queue;

        _suppressUiEvents = true;
        KeepAliveCheck.IsChecked = _settings.KeepAliveEnabled;
        DensitySlider.Value = _layout.Density;
        ThresholdSlider.Value = _layout.Threshold;
        UpdateThermalLabels();

        var initialProfile = _profiles.FirstOrDefault(p => p.Id == _settings.SelectedProfileId) ?? _profiles.First();
        ProfilesListBox.SelectedItem = initialProfile;
        LoadProfileIntoFields(initialProfile);
        _suppressUiEvents = false;

        _previewDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _previewDebounce.Tick += async (_, _) =>
        {
            _previewDebounce.Stop();
            await RebuildPreviewAsync();
        };

        // Live telemetry + optional anti-standby heartbeat every 4 seconds when idle
        _telemetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _telemetryTimer.Tick += async (_, _) =>
        {
            if (!_isPrinting)
            {
                await RefreshTelemetryAsync(lightweight: !(_currentStep == 0));
            }
        };

        Loaded += MainWindow_Loaded;
        UpdateQueueUi();
        GoToStep(0);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        RedrawSlotDiagram();
        await RefreshTelemetryAsync(lightweight: false);
        _telemetryTimer.Start();

        // Support launching with files passed via CLI or dragged onto the executable
        string[] args = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToArray();
        if (args.Length > 0)
        {
            await AddFilesToQueueAsync(args);
            if (_queue.Count > 0)
            {
                GoToStep(3); // Jump straight to Layout & Preview!
            }
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _telemetryTimer.Stop();
        _previewDebounce.Stop();
        _printCts?.Cancel();
        _duplexGate?.TrySetCanceled();
        SaveCurrentSettings();
        _transport.Dispose();
    }

    private PaperProfile ActiveProfile =>
        (ProfilesListBox.SelectedItem as PaperProfile) ?? _profiles.First();

    private void SaveCurrentSettings()
    {
        _settings.Profiles = _profiles.ToList();
        _settings.SelectedProfileId = ActiveProfile.Id;
        _settings.DefaultDensity = _layout.Density;
        _settings.DefaultThreshold = _layout.Threshold;
        _settings.KeepAliveEnabled = KeepAliveCheck.IsChecked == true;
        ProfileStore.Save(_settings);
    }

    // =========================================================================
    // WIZARD NAVIGATION
    // =========================================================================
    private void GoToStep(int step)
    {
        step = Math.Clamp(step, 0, 4);
        if (step >= 3 && _queue.Count == 0)
        {
            MessageBox.Show(this, "Aggiungi almeno un'etichetta o un PDF prima di passare all'anteprima e stampa.", "Nessun file selezionato", MessageBoxButton.OK, MessageBoxImage.Information);
            step = 2;
        }

        _currentStep = step;

        StepPanel0.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        StepPanel1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        StepPanel2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        StepPanel3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
        StepPanel4.Visibility = step == 4 ? Visibility.Visible : Visibility.Collapsed;

        UpdateStepperVisuals();
        UpdateFooterControls();

        if (step == 1)
        {
            Dispatcher.BeginInvoke(RedrawSlotDiagram, DispatcherPriority.Loaded);
        }
        else if (step == 3)
        {
            SchedulePreviewRebuild();
        }
        else if (step == 4)
        {
            _ = PrepareStep5Async();
        }
    }

    private void UpdateStepperVisuals()
    {
        Border[] pills = [StepPill0, StepPill1, StepPill2, StepPill3, StepPill4];
        Border[] badges = [StepBadge0, StepBadge1, StepBadge2, StepBadge3, StepBadge4];
        TextBlock[] nums = [StepNum0, StepNum1, StepNum2, StepNum3, StepNum4];
        TextBlock[] lbls = [StepLbl0, StepLbl1, StepLbl2, StepLbl3, StepLbl4];

        var accent = (Brush)FindResource("AccentBrush");
        var accentSoft = (Brush)FindResource("AccentSoftBrush");
        var accentBorder = (Brush)FindResource("AccentBorderBrush");
        var textPrimary = (Brush)FindResource("TextPrimaryBrush");
        var textMuted = (Brush)FindResource("TextMutedBrush");

        for (int i = 0; i < 5; i++)
        {
            if (i == _currentStep)
            {
                pills[i].Background = accentSoft;
                pills[i].BorderBrush = accent;
                badges[i].Background = accent;
                nums[i].Text = (i + 1).ToString(CultureInfo.InvariantCulture);
                nums[i].Foreground = Brushes.White;
                lbls[i].Foreground = accent;
            }
            else if (i < _currentStep)
            {
                pills[i].Background = Brushes.White;
                pills[i].BorderBrush = accentBorder;
                badges[i].Background = (Brush)FindResource("SuccessDotBrush");
                nums[i].Text = "✓";
                nums[i].Foreground = Brushes.White;
                lbls[i].Foreground = textPrimary;
            }
            else
            {
                pills[i].Background = Brushes.Transparent;
                pills[i].BorderBrush = Brushes.Transparent;
                badges[i].Background = new SolidColorBrush(Color.FromRgb(226, 232, 240));
                nums[i].Text = (i + 1).ToString(CultureInfo.InvariantCulture);
                nums[i].Foreground = textMuted;
                lbls[i].Foreground = textMuted;
            }
        }
    }

    private void UpdateFooterControls()
    {
        BackStepBtn.IsEnabled = _currentStep > 0 && !_isPrinting;
        NextStepBtn.Visibility = _currentStep < 4 ? Visibility.Visible : Visibility.Collapsed;
        NextStepBtn.IsEnabled = !_isPrinting && (_currentStep != 2 || _queue.Count > 0);
        NextStepBtn.Content = _currentStep switch
        {
            0 => "Scegli Carta →",
            1 => "Seleziona File →",
            2 => "Anteprima & Layout →",
            3 => "Vai alla Stampa →",
            _ => "Avanti →"
        };

        FooterHintText.Text = _currentStep switch
        {
            0 => "Puoi proseguire anche se la A10a è in standby: al Passo 5 partirà appena la accendi.",
            1 => $"Profilo attivo: {ActiveProfile.Name} ({ActiveProfile.SummaryLine})",
            2 => _queue.Count == 0
                ? "Trascina almeno un file PNG, JPG o PDF per continuare."
                : $"{_queue.Count} file in coda ({_queue.Sum(q => q.Copies)} copie base).",
            3 => "L'anteprima mostra i pixel termici reali (1-bit a 203 DPI) prima di consumare carta.",
            4 => "Connessione USB diretta attiva: ogni stampa verifica 0x00 prima e dopo l'invio.",
            _ => string.Empty
        };
    }

    private void StepNav_Click(object sender, RoutedEventArgs e)
    {
        if (_isPrinting) return;
        if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int target))
        {
            GoToStep(target);
        }
    }

    private void BackStep_Click(object sender, RoutedEventArgs e) => GoToStep(_currentStep - 1);
    private void NextStep_Click(object sender, RoutedEventArgs e) => GoToStep(_currentStep + 1);

    // =========================================================================
    // LIVE USB TELEMETRY & KEEP-ALIVE
    // =========================================================================
    private async void RefreshTelemetry_Click(object sender, RoutedEventArgs e)
    {
        await RefreshTelemetryAsync(lightweight: false);
    }

    private void KeepAliveCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _telemetryTimer == null) return;
        _telemetryTimer.Interval = KeepAliveCheck.IsChecked == true
            ? TimeSpan.FromSeconds(4)
            : TimeSpan.FromSeconds(12);
        SaveCurrentSettings();
    }

    private async Task RefreshTelemetryAsync(bool lightweight)
    {
        var tel = await _transport.ProbeAsync(lightweight: lightweight);
        _lastTelemetry = tel;
        ApplyTelemetryToUi(tel);
    }

    private void ApplyTelemetryToUi(A10aTelemetry tel)
    {
        Brush dotBrush;
        Brush pillBg;
        Brush pillBorder;
        string topLabel;

        if (tel.IsReady)
        {
            dotBrush = (Brush)FindResource("SuccessDotBrush");
            pillBg = (Brush)FindResource("SuccessBgBrush");
            pillBorder = (Brush)FindResource("AccentBorderBrush");
            topLabel = $"A10a PRONTA (0x00)";
        }
        else if (tel.IsBusy)
        {
            dotBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));
            pillBg = (Brush)FindResource("WarnBgBrush");
            pillBorder = (Brush)FindResource("WarnBorderBrush");
            topLabel = tel.StatusTitle;
        }
        else if (tel.HasHardwareError)
        {
            dotBrush = new SolidColorBrush(Color.FromRgb(220, 38, 38));
            pillBg = (Brush)FindResource("DangerBgBrush");
            pillBorder = (Brush)FindResource("DangerBorderBrush");
            topLabel = tel.StatusTitle;
        }
        else
        {
            dotBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            pillBg = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            pillBorder = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            topLabel = "A10a Spenta / Standby";
        }

        TopStatusDot.Fill = dotBrush;
        TopStatusPill.Background = pillBg;
        TopStatusPill.BorderBrush = pillBorder;
        TopStatusText.Text = topLabel;
        TopBatteryText.Text = tel.BatteryDisplay;

        Step1Dot.Fill = dotBrush;
        Step1StatusTitle.Text = tel.IsConnected ? $"{tel.Model} — {tel.StatusTitle}" : tel.StatusTitle;
        Step1StatusDetail.Text = tel.StatusDetail;
        Step1Model.Text = tel.IsConnected ? (string.IsNullOrEmpty(tel.Model) ? "A10a" : tel.Model) : "—";
        Step1Fw.Text = tel.IsConnected ? (string.IsNullOrEmpty(tel.Firmware) ? "V1.0.2" : tel.Firmware) : "—";
        Step1Batt.Text = tel.BatteryDisplay;
        Step1Code.Text = tel.IsConnected ? $"0x{tel.StatusCode:X2}" : "Offline";
    }

    private async void ClearSpooler_Click(object sender, RoutedEventArgs e)
    {
        SpoolerMsgText.Text = "Pulizia coda Windows...";
        string msg = await A10aUsbTransport.ClearLegacyWindowsQueueAsync();
        SpoolerMsgText.Text = msg;
        AppendLog(msg);
    }

    // =========================================================================
    // STEP 2: PAPER PROFILES, VISUAL SLOT DIAGRAM & 1-CLICK CALIBRATION
    // =========================================================================
    private void ProfilesListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || ProfilesListBox.SelectedItem is not PaperProfile p) return;

        _suppressUiEvents = true;
        LoadProfileIntoFields(p);
        ExactWidthBox.Text = p.PrintableWidthMm.ToString("0.#", CultureInfo.InvariantCulture);

        // Helpful smart default: if switching to A4 full and queue has a 2-page PDF, suggest GuidedDuplexA4; on rolls suggest ContinuousStrip
        if (p.IsA4Full && _queue.Any(q => q.IsPdf && q.PageCount >= 2))
        {
            BatchModeCombo.SelectedIndex = 2; // GuidedDuplexA4
        }
        else if (!p.IsA4Full && BatchModeCombo.SelectedIndex == 2)
        {
            BatchModeCombo.SelectedIndex = 0; // ContinuousStrip
        }
        _suppressUiEvents = false;

        DeleteProfileBtn.IsEnabled = !p.IsBuiltIn;
        RedrawSlotDiagram();
        UpdateFooterControls();
        SaveCurrentSettings();
    }

    private void LoadProfileIntoFields(PaperProfile p)
    {
        PaperWidthBox.Text = p.PaperWidthMm.ToString("0.#", CultureInfo.InvariantCulture);
        PrintableWidthBox.Text = p.PrintableWidthMm.ToString("0.#", CultureInfo.InvariantCulture);
        CenterXBox.Text = p.CenterXMm.ToString("0.#", CultureInfo.InvariantCulture);
        TopMarginBox.Text = p.TopMarginMm.ToString("0.#", CultureInfo.InvariantCulture);
        GapBox.Text = p.GapMm.ToString("0.#", CultureInfo.InvariantCulture);
        BottomFeedBox.Text = p.BottomFeedMm.ToString("0.#", CultureInfo.InvariantCulture);
        DeleteProfileBtn.IsEnabled = !p.IsBuiltIn;
    }

    private void ProfileField_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var p = ActiveProfile;

        if (TryParseDouble(PaperWidthBox.Text, out double pw)) p.PaperWidthMm = Math.Clamp(pw, 20.0, MediaRenderer.HeadWidthMm);
        if (TryParseDouble(PrintableWidthBox.Text, out double prw)) p.PrintableWidthMm = Math.Clamp(prw, 10.0, MediaRenderer.HeadWidthMm);
        if (TryParseDouble(CenterXBox.Text, out double cx)) p.CenterXMm = Math.Clamp(cx, 10.0, MediaRenderer.HeadWidthMm - 10.0);
        if (TryParseDouble(TopMarginBox.Text, out double tm)) p.TopMarginMm = Math.Clamp(tm, 0.0, 50.0);
        if (TryParseDouble(GapBox.Text, out double gp)) p.GapMm = Math.Clamp(gp, 0.0, 40.0);
        if (TryParseDouble(BottomFeedBox.Text, out double bf)) p.BottomFeedMm = Math.Clamp(bf, 0.0, 40.0);
        p.IsA4Full = p.PaperWidthMm >= 195.0;

        ProfilesListBox.Items.Refresh();
        RedrawSlotDiagram();
        UpdateFooterControls();
        SaveCurrentSettings();
    }

    private void NudgeCenterLeft_Click(object sender, RoutedEventArgs e)
    {
        double next = Math.Clamp(ActiveProfile.CenterXMm - 1.0, 10.0, MediaRenderer.HeadWidthMm - 10.0);
        CenterXBox.Text = next.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private void NudgeCenterRight_Click(object sender, RoutedEventArgs e)
    {
        double next = Math.Clamp(ActiveProfile.CenterXMm + 1.0, 10.0, MediaRenderer.HeadWidthMm - 10.0);
        CenterXBox.Text = next.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private void SaveNewProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = ActiveProfile.Clone();
        p.Id = Guid.NewGuid().ToString("N");
        p.IsBuiltIn = false;
        p.Name = $"Rotolo {p.PaperWidthMm:0.#} mm (Centro {p.CenterXMm:0.#} mm)";
        p.Description = $"Profilo personalizzato salvato il {DateTime.Now:dd/MM/yyyy HH:mm}.";
        _profiles.Add(p);
        ProfilesListBox.SelectedItem = p;
        SaveCurrentSettings();
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = ActiveProfile;
        if (p.IsBuiltIn) return;
        _profiles.Remove(p);
        ProfilesListBox.SelectedIndex = 0;
        SaveCurrentSettings();
    }

    private void SlotDiagramCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RedrawSlotDiagram();

    private void RedrawSlotDiagram()
    {
        if (SlotDiagramCanvas == null || SlotDiagramCanvas.ActualWidth < 40) return;

        SlotDiagramCanvas.Children.Clear();
        double w = SlotDiagramCanvas.ActualWidth;
        double h = SlotDiagramCanvas.ActualHeight;
        var p = ActiveProfile;

        double pxPerMm = w / MediaRenderer.HeadWidthMm;

        // Full thermal printhead slot background
        var headRect = new Rectangle
        {
            Width = w,
            Height = 46,
            Fill = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            RadiusX = 6,
            RadiusY = 6
        };
        Canvas.SetLeft(headRect, 0);
        Canvas.SetTop(headRect, 14);
        SlotDiagramCanvas.Children.Add(headRect);

        // Physical paper strip zone
        double paperX = p.PaperLeftMm * pxPerMm;
        double paperW = Math.Max(8, (p.PaperRightMm - p.PaperLeftMm) * pxPerMm);
        var paperRect = new Rectangle
        {
            Width = paperW,
            Height = 46,
            Fill = Brushes.White,
            Stroke = new SolidColorBrush(Color.FromRgb(15, 118, 110)),
            StrokeThickness = 2,
            RadiusX = 4,
            RadiusY = 4
        };
        Canvas.SetLeft(paperRect, paperX);
        Canvas.SetTop(paperRect, 14);
        SlotDiagramCanvas.Children.Add(paperRect);

        // Safe printable zone inside paper
        double printLeftMm = Math.Clamp(p.CenterXMm - (p.PrintableWidthMm / 2.0), 0, MediaRenderer.HeadWidthMm);
        double printRightMm = Math.Clamp(p.CenterXMm + (p.PrintableWidthMm / 2.0), 0, MediaRenderer.HeadWidthMm);
        var safeRect = new Rectangle
        {
            Width = Math.Max(4, (printRightMm - printLeftMm) * pxPerMm),
            Height = 34,
            Fill = new SolidColorBrush(Color.FromArgb(85, 20, 184, 166)),
            StrokeDashArray = [3, 2],
            Stroke = new SolidColorBrush(Color.FromRgb(15, 118, 110)),
            StrokeThickness = 1
        };
        Canvas.SetLeft(safeRect, printLeftMm * pxPerMm);
        Canvas.SetTop(safeRect, 20);
        SlotDiagramCanvas.Children.Add(safeRect);

        // Centerline marker
        double centerX = p.CenterXMm * pxPerMm;
        var centerLine = new Line
        {
            X1 = centerX,
            X2 = centerX,
            Y1 = 8,
            Y2 = 66,
            Stroke = new SolidColorBrush(Color.FromRgb(220, 38, 38)),
            StrokeThickness = 1.5,
            StrokeDashArray = [4, 3]
        };
        SlotDiagramCanvas.Children.Add(centerLine);

        // Millimeter ruler ticks along the bottom
        for (int mm = 0; mm <= 200; mm += 20)
        {
            double x = mm * pxPerMm;
            var tick = new Line
            {
                X1 = x,
                X2 = x,
                Y1 = 64,
                Y2 = 71,
                Stroke = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                StrokeThickness = 1
            };
            SlotDiagramCanvas.Children.Add(tick);

            var lbl = new TextBlock
            {
                Text = $"{mm}",
                FontSize = 10,
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105))
            };
            Canvas.SetLeft(lbl, Math.Max(0, Math.Min(w - 22, x - 8)));
            Canvas.SetTop(lbl, 73);
            SlotDiagramCanvas.Children.Add(lbl);
        }

        SlotVisualCaption.Text = $"Carta: {p.PaperLeftMm:0.#}–{p.PaperRightMm:0.#} mm • Stampa: {printLeftMm:0.#}–{printRightMm:0.#} mm (centro {p.CenterXMm:0.#} mm)";
    }

    private async void PrintCalibrationRuler_Click(object sender, RoutedEventArgs e)
    {
        if (_isPrinting) return;
        _isPrinting = true;
        PrintRulerBtn.IsEnabled = false;
        CalibrationStatusText.Text = "Controllo connessione A10a (se è in standby, accendila ora)...";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var msgProgress = new Progress<string>(m => CalibrationStatusText.Text = m);
            await _transport.WaitForReadyAsync(msgProgress, TimeSpan.FromSeconds(90), cts.Token);

            var rulerJob = MediaRenderer.BuildCalibrationRulerJob(_layout.Density);
            CalibrationStatusText.Text = $"Invio righello di calibrazione ({rulerJob.PacketBytes.Length:N0} byte)...";
            var post = await _transport.SendPacketDirectAsync(rulerJob.PacketBytes, ct: cts.Token);
            ApplyTelemetryToUi(post);

            CalibrationStatusText.Text = "Righello stampato! Leggi i due numeri ai bordi SX e DX del rotolo, inseriscili qui sopra e clicca 'Applica Centro'.";
        }
        catch (Exception ex)
        {
            CalibrationStatusText.Text = $"Errore righello: {ex.Message}";
        }
        finally
        {
            _isPrinting = false;
            PrintRulerBtn.IsEnabled = true;
        }
    }

    private void ApplyCalibration_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseDouble(CalLeftBox.Text, out double leftMm) ||
            !TryParseDouble(CalRightBox.Text, out double rightMm) ||
            rightMm <= leftMm + 10)
        {
            CalibrationStatusText.Text = "Inserisci due numeri validi (es. Bordo SX = 54, Bordo DX = 109).";
            return;
        }

        double width = Math.Clamp(rightMm - leftMm, 20.0, MediaRenderer.HeadWidthMm);
        double center = Math.Clamp((leftMm + rightMm) / 2.0, 10.0, MediaRenderer.HeadWidthMm - 10.0);
        double safePrintW = width >= 195.0 ? 204.0 : Math.Max(15.0, Math.Round(width - 10.0, 1));

        _suppressUiEvents = true;
        var p = ActiveProfile;
        p.PaperWidthMm = Math.Round(width, 1);
        p.CenterXMm = Math.Round(center, 1);
        p.PrintableWidthMm = safePrintW;
        p.IsA4Full = p.PaperWidthMm >= 195.0;
        LoadProfileIntoFields(p);
        _suppressUiEvents = false;

        ProfilesListBox.Items.Refresh();
        RedrawSlotDiagram();
        UpdateFooterControls();
        SaveCurrentSettings();

        CalibrationStatusText.Text = $"Calibrazione applicata! Rotolo {p.PaperWidthMm:0.#} mm centrato a X={p.CenterXMm:0.#} mm (area stampa sicura {p.PrintableWidthMm:0.#} mm).";
    }

    // =========================================================================
    // STEP 3: FILE QUEUE & DRAG-AND-DROP
    // =========================================================================
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            await AddFilesToQueueAsync(files);
            if (_currentStep < 2)
            {
                GoToStep(2);
            }
            else if (_currentStep == 3)
            {
                SchedulePreviewRebuild();
            }
        }
    }

    private void DropZone_Click(object sender, MouseButtonEventArgs e) => BrowseFiles_Click(sender, e);

    private async void BrowseFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Seleziona Etichette o PDF da stampare sulla A10a",
            Multiselect = true,
            Filter = "Immagini e PDF|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.pdf|Immagini|*.png;*.jpg;*.jpeg;*.bmp;*.webp|PDF|*.pdf|Tutti i file|*.*"
        };
        if (!string.IsNullOrEmpty(_settings.LastBrowseFolder) && Directory.Exists(_settings.LastBrowseFolder))
        {
            dlg.InitialDirectory = _settings.LastBrowseFolder;
        }

        if (dlg.ShowDialog(this) == true && dlg.FileNames.Length > 0)
        {
            _settings.LastBrowseFolder = System.IO.Path.GetDirectoryName(dlg.FileNames[0]) ?? string.Empty;
            SaveCurrentSettings();
            await AddFilesToQueueAsync(dlg.FileNames);
        }
    }

    private async Task AddFilesToQueueAsync(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (string path in paths)
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (!SupportedExtensions.Contains(ext)) continue;

            try
            {
                var item = await MediaRenderer.LoadQueueItemAsync(path);
                item.PropertyChanged += (_, _) =>
                {
                    UpdateQueueUi();
                    if (_currentStep == 3) SchedulePreviewRebuild();
                };
                _queue.Add(item);
                added++;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Impossibile caricare '{System.IO.Path.GetFileName(path)}':\n{ex.Message}", "Errore caricamento file", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        if (added > 0)
        {
            // Smart default: if user loaded a 2-page PDF and is on A4 profile, auto-select GuidedDuplexA4
            if (ActiveProfile.IsA4Full && _queue.Any(q => q.IsPdf && q.PageCount >= 2))
            {
                _suppressUiEvents = true;
                BatchModeCombo.SelectedIndex = 2;
                _suppressUiEvents = false;
                SyncLayoutOptionsFromUi();
            }
            UpdateQueueUi();
        }
    }

    private void ClearQueue_Click(object sender, RoutedEventArgs e)
    {
        _queue.Clear();
        _renderedJobs.Clear();
        UpdateQueueUi();
    }

    private void IncItemCopies_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem item) item.Copies++;
    }

    private void DecItemCopies_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem item) item.Copies--;
    }

    private void MoveItemUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem item)
        {
            int idx = _queue.IndexOf(item);
            if (idx > 0) _queue.Move(idx, idx - 1);
        }
    }

    private void MoveItemDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem item)
        {
            int idx = _queue.IndexOf(item);
            if (idx >= 0 && idx < _queue.Count - 1) _queue.Move(idx, idx + 1);
        }
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem item)
        {
            _queue.Remove(item);
            UpdateQueueUi();
        }
    }

    private void UpdateQueueUi()
    {
        EmptyQueueHint.Visibility = _queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int totalPages = _queue.Sum(i => i.ResolvePageIndices().Count * i.Copies);
        QueueSummaryText.Text = _queue.Count == 0
            ? "Coda vuota"
            : $"{_queue.Count} file • {totalPages} etichette/pagine totali";
        UpdateFooterControls();
    }

    // =========================================================================
    // STEP 4: LAYOUT OPTIONS & LIVE 1-BIT THERMAL PREVIEW
    // =========================================================================
    private void ScaleChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string pct)
        {
            _suppressUiEvents = true;
            ScalePercentRadio.IsChecked = true;
            ScalePercentBox.Text = pct;
            _suppressUiEvents = false;
            LayoutOption_Changed(sender, e);
        }
    }

    private void DecGlobalRepeat_Click(object sender, RoutedEventArgs e)
    {
        _layout.RepeatAllMultiplier = Math.Max(1, _layout.RepeatAllMultiplier - 1);
        GlobalRepeatText.Text = $"×{_layout.RepeatAllMultiplier}";
        SchedulePreviewRebuild();
    }

    private void IncGlobalRepeat_Click(object sender, RoutedEventArgs e)
    {
        _layout.RepeatAllMultiplier = Math.Min(50, _layout.RepeatAllMultiplier + 1);
        GlobalRepeatText.Text = $"×{_layout.RepeatAllMultiplier}";
        SchedulePreviewRebuild();
    }

    private void LayoutOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        SyncLayoutOptionsFromUi();
        UpdateThermalLabels();
        SaveCurrentSettings();
        SchedulePreviewRebuild();
    }

    private void SyncLayoutOptionsFromUi()
    {
        if (ScaleFitRadio.IsChecked == true) _layout.ScaleMode = ScaleMode.FitToPaperWidth;
        else if (ScalePercentRadio.IsChecked == true) _layout.ScaleMode = ScaleMode.PercentOfNatural;
        else _layout.ScaleMode = ScaleMode.ExactWidthMm;

        if (TryParseDouble(ScalePercentBox.Text, out double pct)) _layout.ScalePercent = Math.Clamp(pct, 5.0, 500.0);
        if (TryParseDouble(ExactWidthBox.Text, out double ew)) _layout.ExactWidthMm = Math.Clamp(ew, 5.0, MediaRenderer.HeadWidthMm);

        _layout.OrientationMode = OrientationCombo.SelectedIndex switch
        {
            1 => OrientationMode.KeepOriginal,
            2 => OrientationMode.Rotate90,
            _ => OrientationMode.AutoBestFit
        };

        _layout.BatchMode = BatchModeCombo.SelectedIndex switch
        {
            1 => BatchMode.SeparateJobs,
            2 => BatchMode.GuidedDuplexA4,
            _ => BatchMode.ContinuousStrip
        };

        _layout.BinarizationMode = BinarizationCombo.SelectedIndex == 1
            ? BinarizationMode.FloydSteinbergDither
            : BinarizationMode.ThresholdSharp;

        _layout.Density = (int)Math.Round(DensitySlider.Value);
        _layout.Threshold = (int)Math.Round(ThresholdSlider.Value);
        _layout.DrawCutLines = CutLinesCheck.IsChecked == true;
    }

    private void UpdateThermalLabels()
    {
        string dDesc = _layout.Density switch
        {
            0 => "0 (Molto chiaro)",
            1 => "1 (Chiaro)",
            2 => "2 (Standard)",
            3 => "3 (Scuro)",
            _ => "4 (Massimo)"
        };
        DensityValText.Text = dDesc;
        ThresholdValText.Text = _layout.Threshold.ToString(CultureInfo.InvariantCulture);
    }

    private void SchedulePreviewRebuild()
    {
        _previewDebounce.Stop();
        _previewDebounce.Start();
    }

    private async Task RebuildPreviewAsync()
    {
        if (_queue.Count == 0)
        {
            _renderedJobs.Clear();
            PreviewImage.Source = null;
            PreviewOverlayCanvas.Children.Clear();
            return;
        }

        SyncLayoutOptionsFromUi();
        try
        {
            _renderedJobs = await MediaRenderer.BuildJobsAsync(_queue, ActiveProfile, _layout);
            _previewJobIndex = Math.Clamp(_previewJobIndex, 0, Math.Max(0, _renderedJobs.Count - 1));
            DisplayCurrentPreviewJob();
        }
        catch (Exception ex)
        {
            OverflowBanner.Visibility = Visibility.Visible;
            OverflowBannerText.Text = $"Errore generazione anteprima: {ex.Message}";
        }
    }

    private void DisplayCurrentPreviewJob()
    {
        if (_renderedJobs.Count == 0) return;

        var job = _renderedJobs[_previewJobIndex];
        PreviewImage.Source = job.PreviewBitmap;

        PreviewPagerPanel.Visibility = _renderedJobs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PreviewPagerText.Text = $"Job {_previewJobIndex + 1} / {_renderedJobs.Count}: {job.Title}";

        MetricXRange.Text = $"{job.ContentLeftMm:0.#}–{job.ContentRightMm:0.#} mm";
        MetricHeight.Text = $"{job.CanvasHeightMm:0.#} mm";
        MetricBytes.Text = $"{job.PacketBytes.Length / 1024.0:0.#} KB";
        MetricTime.Text = $"~{job.EstimatedSeconds:0} s";

        if (job.HasHorizontalOverflow)
        {
            OverflowBanner.Visibility = Visibility.Visible;
            OverflowBannerText.Text = job.OverflowWarning;
        }
        else
        {
            OverflowBanner.Visibility = Visibility.Collapsed;
        }

        // Draw shaded out-of-paper zones on top of the 560px wide preview
        double dispW = PreviewImage.Width;
        double dispH = dispW * (job.PreviewBitmap.PixelHeight / (double)Math.Max(1, job.PreviewBitmap.PixelWidth));
        PreviewOverlayCanvas.Width = dispW;
        PreviewOverlayCanvas.Height = dispH;
        PreviewOverlayCanvas.Children.Clear();

        var p = ActiveProfile;
        double pxPerMm = dispW / MediaRenderer.HeadWidthMm;
        double leftEdgePx = p.PaperLeftMm * pxPerMm;
        double rightEdgePx = p.PaperRightMm * pxPerMm;

        var maskBrush = new SolidColorBrush(Color.FromArgb(110, 71, 85, 105));
        var edgePenBrush = new SolidColorBrush(Color.FromRgb(15, 118, 110));

        if (leftEdgePx > 1)
        {
            var leftMask = new Rectangle { Width = leftEdgePx, Height = dispH, Fill = maskBrush };
            Canvas.SetLeft(leftMask, 0);
            Canvas.SetTop(leftMask, 0);
            PreviewOverlayCanvas.Children.Add(leftMask);

            var leftLine = new Line { X1 = leftEdgePx, X2 = leftEdgePx, Y1 = 0, Y2 = dispH, Stroke = edgePenBrush, StrokeThickness = 1.5, StrokeDashArray = [5, 3] };
            PreviewOverlayCanvas.Children.Add(leftLine);
        }

        if (dispW - rightEdgePx > 1)
        {
            var rightMask = new Rectangle { Width = Math.Max(0, dispW - rightEdgePx), Height = dispH, Fill = maskBrush };
            Canvas.SetLeft(rightMask, rightEdgePx);
            Canvas.SetTop(rightMask, 0);
            PreviewOverlayCanvas.Children.Add(rightMask);

            var rightLine = new Line { X1 = rightEdgePx, X2 = rightEdgePx, Y1 = 0, Y2 = dispH, Stroke = edgePenBrush, StrokeThickness = 1.5, StrokeDashArray = [5, 3] };
            PreviewOverlayCanvas.Children.Add(rightLine);
        }
    }

    private void PrevPreviewJob_Click(object sender, RoutedEventArgs e)
    {
        if (_renderedJobs.Count == 0) return;
        _previewJobIndex = (_previewJobIndex - 1 + _renderedJobs.Count) % _renderedJobs.Count;
        DisplayCurrentPreviewJob();
    }

    private void NextPreviewJob_Click(object sender, RoutedEventArgs e)
    {
        if (_renderedJobs.Count == 0) return;
        _previewJobIndex = (_previewJobIndex + 1) % _renderedJobs.Count;
        DisplayCurrentPreviewJob();
    }

    // =========================================================================
    // STEP 5: DIRECT-USB EXECUTION, GUIDED DUPLEX & INSTANT REPEAT
    // =========================================================================
    private async Task PrepareStep5Async()
    {
        await RebuildPreviewAsync();
        double totalLen = _renderedJobs.Sum(j => j.CanvasHeightMm);
        double totalSec = _renderedJobs.Sum(j => j.EstimatedSeconds);
        string modeDesc = _layout.BatchMode switch
        {
            BatchMode.ContinuousStrip => "Striscia unica continua",
            BatchMode.SeparateJobs => $"Job separati ({_renderedJobs.Count} invii con verifica 0x00)",
            BatchMode.GuidedDuplexA4 => $"Fronte / Retro guidato ({_renderedJobs.Count} facciate)",
            _ => string.Empty
        };

        PreflightSummaryText.Text =
            $"Carta: {ActiveProfile.Name} (X centro {ActiveProfile.CenterXMm:0.#} mm) • " +
            $"Modalità: {modeDesc} • Lunghezza carta: {totalLen:0.#} mm (~{totalSec:0} s) • Densità {_layout.Density}/4.";
    }

    private async void StartPrint_Click(object sender, RoutedEventArgs e) => await ExecutePrintRunAsync(repeatRuns: 1);
    private async void RepeatOne_Click(object sender, RoutedEventArgs e) => await ExecutePrintRunAsync(repeatRuns: 1);

    private async void RepeatN_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(RepeatCountBox.Text.Trim(), out int n) || n < 1 || n > 50)
        {
            MessageBox.Show(this, "Inserisci un numero di ripetizioni tra 1 e 50.", "Numero non valido", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        await ExecutePrintRunAsync(repeatRuns: n);
    }

    private void CancelPrint_Click(object sender, RoutedEventArgs e)
    {
        _printCts?.Cancel();
        _duplexGate?.TrySetCanceled();
        AppendLog("[UTENTE] Richiesto annullamento stampa.");
    }

    private void ContinueDuplex_Click(object sender, RoutedEventArgs e)
    {
        DuplexPromptBox.Visibility = Visibility.Collapsed;
        _duplexGate?.TrySetResult(true);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => PrintLogBox.Clear();

    private async Task ExecutePrintRunAsync(int repeatRuns)
    {
        if (_isPrinting) return;

        await RebuildPreviewAsync();
        if (_renderedJobs.Count == 0)
        {
            MessageBox.Show(this, "La coda è vuota: aggiungi almeno un file al Passo 3.", "Coda vuota", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_renderedJobs.Any(j => j.HasHorizontalOverflow))
        {
            var ans = MessageBox.Show(
                this,
                "Una o più etichette superano lateralmente la larghezza della carta configurata.\nVuoi procedere comunque con la stampa?",
                "Avviso fuori bordo carta",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (ans != MessageBoxResult.Yes) return;
        }

        _isPrinting = true;
        SetPrintingUiState(true);
        _printCts = new CancellationTokenSource();
        var ct = _printCts.Token;

        int totalSteps = _renderedJobs.Count * repeatRuns;
        int completedSteps = 0;

        try
        {
            AppendLog($"=== Avvio sessione stampa diretta USB ({totalSteps} job totali) ===");

            for (int run = 1; run <= repeatRuns; run++)
            {
                for (int jIdx = 0; jIdx < _renderedJobs.Count; jIdx++)
                {
                    ct.ThrowIfCancellationRequested();
                    var job = _renderedJobs[jIdx];
                    int stepNum = completedSteps + 1;

                    // Guided Duplex pause between Front and Back (or subsequent pages)
                    if (_layout.BatchMode == BatchMode.GuidedDuplexA4 && (jIdx > 0 || run > 1))
                    {
                        DuplexPromptTitle.Text = $"Pronto per: {job.Title} — gira/inserisci il foglio A4";
                        DuplexPromptBox.Visibility = Visibility.Visible;
                        PrintPhaseText.Text = $"In attesa del foglio A4 per '{job.Title}'...";
                        AppendLog($"[FRONTE/RETRO] In attesa conferma utente per '{job.Title}'.");

                        _duplexGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                        using var reg = ct.Register(() => _duplexGate.TrySetCanceled());
                        await _duplexGate.Task;
                    }

                    // Step A: Ensure A10a is ON and Ready (0x00), automatically waking/waiting if in standby
                    var waitProgress = new Progress<string>(msg =>
                    {
                        PrintPhaseText.Text = $"[{stepNum}/{totalSteps}] {msg}";
                    });
                    AppendLog($"[{stepNum}/{totalSteps}] Verifica USB e stato 10 FF 40...");
                    var readyTel = await _transport.WaitForReadyAsync(waitProgress, TimeSpan.FromSeconds(150), ct);
                    ApplyTelemetryToUi(readyTel);
                    AppendLog($"[{stepNum}/{totalSteps}] A10a PRONTA (0x00) | Batteria: {readyTel.BatteryDisplay} | Invio '{job.Title}' ({job.PacketBytes.Length:N0} B)...");

                    // Step B: Send direct 4KB chunks and await motor finish (0x00)
                    var transferProgress = new Progress<PrintTransferProgress>(p =>
                    {
                        PrintPhaseText.Text = $"[{stepNum}/{totalSteps}] {job.Title} — {p.Phase}";
                        double overall = ((completedSteps + (p.Percent / 100.0)) / totalSteps) * 100.0;
                        PrintProgressBar.Value = overall;
                        PrintPercentText.Text = $"{overall:0}%";
                    });

                    var postTel = await _transport.SendPacketDirectAsync(
                        job.PacketBytes,
                        chunkSize: 4096,
                        chunkDelayMs: 5,
                        progress: transferProgress,
                        ct: ct);

                    ApplyTelemetryToUi(postTel);
                    completedSteps++;
                    double donePct = (100.0 * completedSteps) / totalSteps;
                    PrintProgressBar.Value = donePct;
                    PrintPercentText.Text = $"{donePct:0}%";

                    AppendLog($"[{stepNum}/{totalSteps}] Completato! Stato post-stampa: {postTel.StatusTitle} | Batteria: {postTel.BatteryDisplay}");

                    // Cooldown between consecutive separate jobs so thermal head & motor stay rock-solid
                    if (completedSteps < totalSteps && _layout.BatchMode != BatchMode.GuidedDuplexA4)
                    {
                        PrintPhaseText.Text = $"Copia {completedSteps}/{totalSteps} completata. Pausa breve prima della prossima...";
                        await Task.Delay(Math.Max(500, _layout.PauseBetweenJobsMs), ct);
                    }
                }
            }

            PrintPhaseText.Text = $"Tutte le stampe completate ({completedSteps}/{totalSteps}) — A10a PRONTA per eventuali ristampe!";
            PrintProgressBar.Value = 100;
            PrintPercentText.Text = "100%";
            AppendLog("=== Sessione completata senza errori ===");
        }
        catch (OperationCanceledException)
        {
            PrintPhaseText.Text = $"Stampa annullata ({completedSteps}/{totalSteps} completate).";
            AppendLog("Sessione annullata.");
        }
        catch (Exception ex)
        {
            PrintPhaseText.Text = $"Errore durante la stampa: {ex.Message}";
            AppendLog($"[ERRORE] {ex.Message}");
            MessageBox.Show(
                this,
                $"Si è verificato un problema durante la comunicazione USB:\n\n{ex.Message}\n\nControlla che la A10a sia accesa (non solo in ricarica) e premi Ristampa.",
                "Errore Stampa USB",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            DuplexPromptBox.Visibility = Visibility.Collapsed;
            _duplexGate = null;
            _printCts?.Dispose();
            _printCts = null;
            _isPrinting = false;
            SetPrintingUiState(false);
            await RefreshTelemetryAsync(lightweight: true);
        }
    }

    private void SetPrintingUiState(bool printing)
    {
        StartPrintBtn.IsEnabled = !printing;
        RepeatOneBtn.IsEnabled = !printing;
        RepeatNBtn.IsEnabled = !printing;
        CancelPrintBtn.Visibility = printing ? Visibility.Visible : Visibility.Collapsed;
        BackStepBtn.IsEnabled = !printing && _currentStep > 0;
        NextStepBtn.IsEnabled = !printing && _currentStep < 4;
    }

    private void AppendLog(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}";
        PrintLogBox.AppendText(line);
        PrintLogBox.ScrollToEnd();
    }

    private static bool TryParseDouble(string text, out double value)
    {
        string normalized = (text ?? string.Empty).Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
