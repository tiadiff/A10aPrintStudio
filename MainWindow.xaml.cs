using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    private readonly ObservableCollection<RecentPrintRecord> _recentPrints;
    private readonly PrintLayoutOptions _layout = new();

    private readonly DispatcherTimer _telemetryTimer;
    private readonly DispatcherTimer _previewDebounce;

    private int _currentStep;
    private bool _suppressUiEvents = true;
    private bool _isPrinting;
    private int _previewJobIndex;
    private int _repeatRuns = 1;
    private int _resumeJobFlatIndex = -1;
    private int _resumeTotalRuns = 1;
    private List<RenderedPrintJob> _renderedJobs = [];
    private CancellationTokenSource? _printCts;
    private TaskCompletionSource<bool>? _duplexGate;

    public MainWindow()
    {
        InitializeComponent();

        _settings = ProfileStore.Load();
        _profiles = new ObservableCollection<PaperProfile>(_settings.Profiles);
        _recentPrints = new ObservableCollection<RecentPrintRecord>(_settings.RecentPrints);

        _layout.Density = Math.Clamp(_settings.DefaultDensity, 0, 4);
        _layout.Threshold = Math.Clamp(_settings.DefaultThreshold, 80, 235);

        ProfilesStrip.ItemsSource = _profiles;
        QueueListBox.ItemsSource = _queue;
        RecentPrintsList.ItemsSource = _recentPrints;

        KeepAliveSwitch.IsChecked = _settings.KeepAliveEnabled;
        SoundSwitch.IsChecked = _settings.SoundFeedbackEnabled;
        ThresholdSlider.Value = _layout.Threshold;
        SetDensityRadio(_layout.Density);
        UpdateThermalLabels();
        UpdateDailyCounterLabel();
        UpdateRecentUi();

        var initialProfile = _profiles.FirstOrDefault(p => p.Id == _settings.SelectedProfileId) ?? _profiles.First();
        ProfilesStrip.SelectedItem = initialProfile;
        LoadProfileIntoFields(initialProfile);
        HardwareSim.UpdateFromProfile(initialProfile);

        HardwareSim.GeometryChanged += HardwareSim_GeometryChanged;
        ThermalPreview.HorizontalOffsetChanged += ThermalPreview_HorizontalOffsetChanged;
        ThermalPreview.SimulationStateChanged += ThermalPreview_SimulationStateChanged;

        _previewDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _previewDebounce.Tick += async (_, _) =>
        {
            _previewDebounce.Stop();
            await RebuildPreviewAsync();
        };

        _telemetryTimer = new DispatcherTimer
        {
            Interval = _settings.KeepAliveEnabled ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(12)
        };
        _telemetryTimer.Tick += async (_, _) =>
        {
            if (!_isPrinting)
            {
                await RefreshTelemetryAsync(lightweight: DiagnosticsDrawer.Visibility != Visibility.Visible);
            }
        };

        _suppressUiEvents = false;
        Loaded += MainWindow_Loaded;
        UpdateQueueUi();
        UpdateBatchCardsVisual();
        GoToStep(0);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshTelemetryAsync(lightweight: false);
        _telemetryTimer.Start();

        string[] args = Environment.GetCommandLineArgs().Skip(1).Where(File.Exists).ToArray();
        if (args.Length > 0)
        {
            await AddFilesToQueueAsync(args);
            if (_queue.Count > 0) GoToStep(2); // Jump straight to Layout & Interactive Preview
        }
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _telemetryTimer.Stop();
        _previewDebounce.Stop();
        ThermalPreview.StopSimulation();
        _printCts?.Cancel();
        _duplexGate?.TrySetCanceled();
        SaveCurrentSettings();
        _transport.Dispose();
    }

    private PaperProfile ActiveProfile =>
        (ProfilesStrip.SelectedItem as PaperProfile) ?? _profiles.First();

    private void SaveCurrentSettings()
    {
        _settings.Profiles = _profiles.ToList();
        _settings.SelectedProfileId = ActiveProfile.Id;
        _settings.DefaultDensity = _layout.Density;
        _settings.DefaultThreshold = _layout.Threshold;
        _settings.KeepAliveEnabled = KeepAliveSwitch.IsChecked == true;
        _settings.SoundFeedbackEnabled = SoundSwitch.IsChecked == true;
        ProfileStore.Save(_settings);
    }

    private void UpdateDailyCounterLabel()
    {
        DailyCounterText.Text = _settings.PrintedTodayCount > 0
            ? $"203 DPI · Stampate oggi: {_settings.PrintedTodayCount}"
            : "203 DPI · Zero Spooler";
    }

    // =========================================================================
    // 4-STEP NAVIGATION
    // =========================================================================
    private void GoToStep(int step)
    {
        step = Math.Clamp(step, 0, 3);
        if (step >= 2 && _queue.Count == 0)
        {
            MessageBox.Show(this, "Aggiungi almeno un'etichetta o un PDF (oppure premi Ctrl+V) prima di aprire l'anteprima.", "Coda vuota", MessageBoxButton.OK, MessageBoxImage.Information);
            step = 1;
        }

        if (_currentStep == 2 && step != 2) ThermalPreview.StopSimulation();

        _currentStep = step;
        StepView0.Visibility = step == 0 ? Visibility.Visible : Visibility.Collapsed;
        StepView1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        StepView2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        StepView3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;

        UpdateStepperVisuals();
        UpdateFooterControls();

        if (step == 0) HardwareSim.UpdateFromProfile(ActiveProfile);
        else if (step == 2) SchedulePreviewRebuild();
        else if (step == 3) _ = PrepareStep4Async();
    }

    private void UpdateStepperVisuals()
    {
        Border[] pills = [NavPill0, NavPill1, NavPill2, NavPill3];
        TextBlock[] nums = [NavNum0, NavNum1, NavNum2, NavNum3];
        TextBlock[] lbls = [NavLbl0, NavLbl1, NavLbl2, NavLbl3];

        var inkPrimary = (Brush)FindResource("InkPrimaryBrush");
        var inkMuted = (Brush)FindResource("InkMutedBrush");
        var orange = (Brush)FindResource("SignalOrangeBrush");
        var green = (Brush)FindResource("LedGreenBrush");

        for (int i = 0; i < 4; i++)
        {
            if (i == _currentStep)
            {
                pills[i].Background = Brushes.White;
                nums[i].Text = $"0{i + 1}";
                nums[i].Foreground = orange;
                lbls[i].Foreground = inkPrimary;
            }
            else if (i < _currentStep)
            {
                pills[i].Background = Brushes.Transparent;
                nums[i].Text = "✓";
                nums[i].Foreground = green;
                lbls[i].Foreground = inkPrimary;
            }
            else
            {
                pills[i].Background = Brushes.Transparent;
                nums[i].Text = $"0{i + 1}";
                nums[i].Foreground = inkMuted;
                lbls[i].Foreground = inkMuted;
            }
        }
    }

    private void UpdateFooterControls()
    {
        BackStepBtn.IsEnabled = _currentStep > 0 && !_isPrinting;
        NextStepBtn.Visibility = _currentStep < 3 ? Visibility.Visible : Visibility.Collapsed;
        NextStepBtn.IsEnabled = !_isPrinting && (_currentStep != 1 || _queue.Count > 0);
        NextStepBtn.Content = _currentStep switch
        {
            0 => "Scegli File →",
            1 => "Studio & Anteprima →",
            2 => "Vai alla Stampa →",
            _ => "Avanti →"
        };

        FooterHintText.Text = _currentStep switch
        {
            0 => $"Carta attiva: {ActiveProfile.Name} · Centro X = {ActiveProfile.CenterXMm:0.#} mm ({ActiveProfile.PaperLeftMm:0.#}–{ActiveProfile.PaperRightMm:0.#} mm)",
            1 => _queue.Count == 0 ? "Trascina file PNG/JPG/PDF o premi Ctrl+V per incollare." : $"{_queue.Count} file in coda ({_queue.Sum(i => i.ResolvePageIndices().Count * i.Copies)} stampe base).",
            2 => "Trascina l'etichetta nell'anteprima per spostarla · usa ▶ Simula Uscita Carta per verificare prima di stampare.",
            3 => "Invio diretto USB a blocchi da 4 KB · verifica automatica 0x00 prima e dopo ogni copia.",
            _ => string.Empty
        };
    }

    private void StepNav_Click(object sender, RoutedEventArgs e)
    {
        if (_isPrinting) return;
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out int target)) GoToStep(target);
    }

    private void BackStep_Click(object sender, RoutedEventArgs e) => GoToStep(_currentStep - 1);
    private void NextStep_Click(object sender, RoutedEventArgs e) => GoToStep(_currentStep + 1);

    // =========================================================================
    // LIVE HARDWARE TELEMETRY & DIAGNOSTICS DRAWER
    // =========================================================================
    private void ToggleDiagnosticsDrawer_Click(object sender, RoutedEventArgs e)
    {
        DiagnosticsDrawer.Visibility = DiagnosticsDrawer.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (DiagnosticsDrawer.Visibility == Visibility.Visible && !_isPrinting)
        {
            _ = RefreshTelemetryAsync(lightweight: false);
        }
    }

    private async void RefreshTelemetry_Click(object sender, RoutedEventArgs e) =>
        await RefreshTelemetryAsync(lightweight: false);

    private void SettingSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _telemetryTimer == null) return;
        _telemetryTimer.Interval = KeepAliveSwitch.IsChecked == true
            ? TimeSpan.FromSeconds(4)
            : TimeSpan.FromSeconds(12);
        SaveCurrentSettings();
    }

    private async Task RefreshTelemetryAsync(bool lightweight)
    {
        var tel = await _transport.ProbeAsync(lightweight: lightweight);
        ApplyTelemetryToUi(tel);
    }

    private void ApplyTelemetryToUi(A10aTelemetry tel)
    {
        Brush dotBrush;
        Brush pillBg;
        string shortText;

        if (tel.IsReady)
        {
            dotBrush = (Brush)FindResource("LedGreenBrush");
            pillBg = (Brush)FindResource("LedGreenBgBrush");
            shortText = "A10a PRONTA";
        }
        else if (tel.IsBusy)
        {
            dotBrush = (Brush)FindResource("LedAmberBrush");
            pillBg = (Brush)FindResource("LedAmberBgBrush");
            shortText = tel.StatusTitle;
        }
        else if (tel.HasHardwareError)
        {
            dotBrush = (Brush)FindResource("LedRedBrush");
            pillBg = (Brush)FindResource("LedRedBgBrush");
            shortText = tel.StatusTitle;
        }
        else
        {
            dotBrush = new SolidColorBrush(Color.FromRgb(156, 163, 175));
            pillBg = (Brush)FindResource("WellBgBrush");
            shortText = "Standby / Spenta";
        }

        HardwareLedDot.Fill = dotBrush;
        HardwarePill.Background = pillBg;
        HardwarePillStatus.Text = shortText;
        HardwarePillBattery.Text = tel.BatteryDisplay;

        DiagTitle.Text = tel.IsConnected ? $"{tel.Model} — {tel.StatusTitle}" : tel.StatusTitle;
        DiagMeta.Text = tel.IsConnected ? $"FW {tel.Firmware} · Codice 0x{tel.StatusCode:X2} · Batteria {tel.BatteryDisplay}" : "Dispositivo USB non rilevato";
        DiagDetail.Text = tel.StatusDetail;

        HardwareSim.UpdateHardwareLed(tel.IsConnected, tel.IsReady, tel.IsBusy);
    }

    private async void ClearSpooler_Click(object sender, RoutedEventArgs e)
    {
        DiagDetail.Text = "Pulizia coda Windows A10a_USB in corso...";
        string msg = await A10aUsbTransport.ClearLegacyWindowsQueueAsync();
        DiagDetail.Text = msg;
        AppendLog(msg);
    }

    // =========================================================================
    // STEP 1: SCENARIOS, HARDWARE SIMULATOR & PROFILES
    // =========================================================================
    private void ScenarioRoll55_Click(object sender, RoutedEventArgs e)
    {
        SelectProfileById("roll-55-calibrated-green");
        _layout.ScaleMode = ScaleMode.FitToPaperWidth;
        _layout.BatchMode = BatchMode.ContinuousStrip;
        _layout.HorizontalOffsetMm = 0;
        SyncUiFromLayout();
        GoToStep(1);
    }

    private void ScenarioA4Doc_Click(object sender, RoutedEventArgs e)
    {
        SelectProfileById("a4-full");
        _layout.ScaleMode = ScaleMode.FitToPaperWidth;
        _layout.BatchMode = BatchMode.GuidedDuplexA4;
        _layout.HorizontalOffsetMm = 0;
        SyncUiFromLayout();
        GoToStep(1);
    }

    private void ScenarioScaleA4_Click(object sender, RoutedEventArgs e)
    {
        SelectProfileById("a4-full");
        _layout.ScaleMode = ScaleMode.PercentOfNatural;
        _layout.ScalePercent = 100.0;
        _layout.BatchMode = BatchMode.SeparateJobs;
        _layout.HorizontalOffsetMm = 0;
        SyncUiFromLayout();
        GoToStep(1);
    }

    private void SelectProfileById(string id)
    {
        var found = _profiles.FirstOrDefault(p => p.Id == id);
        if (found != null) ProfilesStrip.SelectedItem = found;
    }

    private void HardwareSim_GeometryChanged(double paperWidthMm, double centerXMm, double printableWidthMm)
    {
        var p = ActiveProfile;
        p.PaperWidthMm = paperWidthMm;
        p.CenterXMm = centerXMm;
        p.PrintableWidthMm = printableWidthMm;
        p.IsA4Full = p.PaperWidthMm >= 195.0;

        _suppressUiEvents = true;
        LoadProfileIntoFields(p);
        _suppressUiEvents = false;

        ProfilesStrip.Items.Refresh();
        UpdateFooterControls();
        SaveCurrentSettings();
    }

    private void ProfilesStrip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || ProfilesStrip.SelectedItem is not PaperProfile p) return;
        _suppressUiEvents = true;
        LoadProfileIntoFields(p);
        ExactWidthBox.Text = p.PrintableWidthMm.ToString("0.#", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;

        HardwareSim.UpdateFromProfile(p);
        DeleteProfileBtn.IsEnabled = !p.IsBuiltIn;
        UpdateFooterControls();
        SaveCurrentSettings();
    }

    private void LoadProfileIntoFields(PaperProfile p)
    {
        EdgeLeftBox.Text = p.PaperLeftMm.ToString("0.#", CultureInfo.InvariantCulture);
        EdgeRightBox.Text = p.PaperRightMm.ToString("0.#", CultureInfo.InvariantCulture);
        CenterXBox.Text = p.CenterXMm.ToString("0.#", CultureInfo.InvariantCulture);
        PrintableWidthBox.Text = p.PrintableWidthMm.ToString("0.#", CultureInfo.InvariantCulture);
        GapBox.Text = p.GapMm.ToString("0.#", CultureInfo.InvariantCulture);
        BottomFeedBox.Text = p.BottomFeedMm.ToString("0.#", CultureInfo.InvariantCulture);
        DeleteProfileBtn.IsEnabled = !p.IsBuiltIn;
    }

    private void EdgeBounds_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (!TryParseDouble(EdgeLeftBox.Text, out double left) || !TryParseDouble(EdgeRightBox.Text, out double right)) return;
        if (right <= left + 15.0) return;

        left = Math.Clamp(left, 0.0, MediaRenderer.HeadWidthMm - 20.0);
        right = Math.Clamp(right, left + 20.0, MediaRenderer.HeadWidthMm);

        var p = ActiveProfile;
        p.PaperWidthMm = Math.Round(right - left, 1);
        p.CenterXMm = Math.Round((left + right) / 2.0, 1);
        p.PrintableWidthMm = p.PaperWidthMm >= 195.0 ? 204.0 : Math.Max(15.0, Math.Round(p.PaperWidthMm - 11.0, 1));
        p.IsA4Full = p.PaperWidthMm >= 195.0;

        _suppressUiEvents = true;
        CenterXBox.Text = p.CenterXMm.ToString("0.#", CultureInfo.InvariantCulture);
        PrintableWidthBox.Text = p.PrintableWidthMm.ToString("0.#", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;

        HardwareSim.UpdateFromProfile(p);
        ProfilesStrip.Items.Refresh();
        UpdateFooterControls();
        SaveCurrentSettings();
    }

    private void ProfileNumeric_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var p = ActiveProfile;

        if (TryParseDouble(CenterXBox.Text, out double cx)) p.CenterXMm = Math.Clamp(cx, 10.0, MediaRenderer.HeadWidthMm - 10.0);
        if (TryParseDouble(PrintableWidthBox.Text, out double prw)) p.PrintableWidthMm = Math.Clamp(prw, 10.0, MediaRenderer.HeadWidthMm);
        if (TryParseDouble(GapBox.Text, out double gp)) p.GapMm = Math.Clamp(gp, 0.0, 40.0);
        if (TryParseDouble(BottomFeedBox.Text, out double bf)) p.BottomFeedMm = Math.Clamp(bf, 0.0, 40.0);

        _suppressUiEvents = true;
        EdgeLeftBox.Text = p.PaperLeftMm.ToString("0.#", CultureInfo.InvariantCulture);
        EdgeRightBox.Text = p.PaperRightMm.ToString("0.#", CultureInfo.InvariantCulture);
        _suppressUiEvents = false;

        HardwareSim.UpdateFromProfile(p);
        ProfilesStrip.Items.Refresh();
        UpdateFooterControls();
        SaveCurrentSettings();
    }

    private void NudgeCenterLeft_Click(object sender, RoutedEventArgs e) =>
        CenterXBox.Text = Math.Clamp(ActiveProfile.CenterXMm - 1.0, 10.0, MediaRenderer.HeadWidthMm - 10.0).ToString("0.#", CultureInfo.InvariantCulture);

    private void NudgeCenterRight_Click(object sender, RoutedEventArgs e) =>
        CenterXBox.Text = Math.Clamp(ActiveProfile.CenterXMm + 1.0, 10.0, MediaRenderer.HeadWidthMm - 10.0).ToString("0.#", CultureInfo.InvariantCulture);

    private void SimRulerSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || HardwareSim == null) return;
        HardwareSim.ShowRulerOverlay = ShowSimRulerSwitch.IsChecked == true;
    }

    private void SaveNewProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = ActiveProfile.Clone();
        p.Id = Guid.NewGuid().ToString("N");
        p.IsBuiltIn = false;
        p.Name = $"Rotolo {p.PaperWidthMm:0.#} mm · X={p.CenterXMm:0.#}";
        p.Description = $"Salvato il {DateTime.Now:dd/MM HH:mm}.";
        _profiles.Add(p);
        ProfilesStrip.SelectedItem = p;
        SaveCurrentSettings();
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = ActiveProfile;
        if (p.IsBuiltIn) return;
        _profiles.Remove(p);
        ProfilesStrip.SelectedIndex = 0;
        SaveCurrentSettings();
    }

    private async void PrintCalibrationRuler_Click(object sender, RoutedEventArgs e)
    {
        if (_isPrinting) return;
        _isPrinting = true;
        PrintRulerBtn.IsEnabled = false;
        CalibrationStatusText.Visibility = Visibility.Visible;
        CalibrationStatusText.Text = "Controllo A10a (se è in standby, tieni premuto accensione 2-3 s)...";

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var msgP = new Progress<string>(m => CalibrationStatusText.Text = m);
            await _transport.WaitForReadyAsync(msgP, TimeSpan.FromSeconds(90), cts.Token);

            var ruler = MediaRenderer.BuildCalibrationRulerJob(_layout.Density);
            CalibrationStatusText.Text = $"Invio righello 0–200 mm ({ruler.PacketBytes.Length:N0} byte)...";
            var post = await _transport.SendPacketDirectAsync(ruler.PacketBytes, ct: cts.Token);
            ApplyTelemetryToUi(post);

            HardwareSim.ShowRulerOverlay = true;
            ShowSimRulerSwitch.IsChecked = true;
            CalibrationStatusText.Text = "Righello stampato! Leggi i due numeri ai bordi SX e DX del foglio e trascina i bordi arancioni (o scrivi SX/DX qui sotto).";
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

    // =========================================================================
    // STEP 2: FILE QUEUE, CTRL+V CLIPBOARD & RECENT REPLAY
    // =========================================================================
    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && Keyboard.FocusedElement is not TextBox)
        {
            e.Handled = true;
            await PasteFromClipboardAsync();
        }
    }

    private async void PasteClipboard_Click(object sender, RoutedEventArgs e) => await PasteFromClipboardAsync();

    private async Task PasteFromClipboardAsync()
    {
        if (Clipboard.ContainsImage())
        {
            var bmp = Clipboard.GetImage();
            if (bmp != null)
            {
                var item = MediaRenderer.CreateClipboardQueueItem(bmp);
                item.PropertyChanged += (_, _) =>
                {
                    UpdateQueueUi();
                    if (_currentStep == 2) SchedulePreviewRebuild();
                };
                _queue.Add(item);
                UpdateQueueUi();
                if (_currentStep == 0) GoToStep(1);
                else if (_currentStep == 2) SchedulePreviewRebuild();
                return;
            }
        }

        if (Clipboard.ContainsFileDropList())
        {
            var files = Clipboard.GetFileDropList().Cast<string>().ToArray();
            if (files.Length > 0)
            {
                await AddFilesToQueueAsync(files);
                if (_currentStep == 0) GoToStep(1);
                return;
            }
        }

        MessageBox.Show(this, "Nessuna immagine o file trovato negli appunti. Copia prima uno screenshot o un'immagine.", "Appunti vuoti", MessageBoxButton.OK, MessageBoxImage.Information);
    }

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
            if (_currentStep < 1) GoToStep(1);
            else if (_currentStep == 2) SchedulePreviewRebuild();
        }
    }

    private void DropZone_Click(object sender, MouseButtonEventArgs e) => BrowseFiles_Click(sender, e);

    private async void BrowseFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Seleziona Etichette o PDF",
            Multiselect = true,
            Filter = "Immagini e PDF|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.pdf|Immagini|*.png;*.jpg;*.jpeg;*.bmp;*.webp|PDF|*.pdf|Tutti i file|*.*"
        };
        if (!string.IsNullOrEmpty(_settings.LastBrowseFolder) && Directory.Exists(_settings.LastBrowseFolder))
            dlg.InitialDirectory = _settings.LastBrowseFolder;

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
            if (!File.Exists(path)) continue;
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (!SupportedExtensions.Contains(ext)) continue;

            try
            {
                var item = await MediaRenderer.LoadQueueItemAsync(path);
                item.PropertyChanged += (_, _) =>
                {
                    UpdateQueueUi();
                    if (_currentStep == 2) SchedulePreviewRebuild();
                };
                _queue.Add(item);
                added++;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Impossibile caricare '{System.IO.Path.GetFileName(path)}':\n{ex.Message}", "Errore", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        if (added > 0)
        {
            if (ActiveProfile.IsA4Full && _queue.Any(q => q.IsPdf && q.PageCount >= 2))
            {
                _layout.BatchMode = BatchMode.GuidedDuplexA4;
                UpdateBatchCardsVisual();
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

    private void IncItemCopies_Click(object sender, RoutedEventArgs e) { if (sender is Button b && b.Tag is PrintQueueItem it) it.Copies++; }
    private void DecItemCopies_Click(object sender, RoutedEventArgs e) { if (sender is Button b && b.Tag is PrintQueueItem it) it.Copies--; }

    private void MoveItemUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem it)
        {
            int idx = _queue.IndexOf(it);
            if (idx > 0) _queue.Move(idx, idx - 1);
        }
    }

    private void MoveItemDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem it)
        {
            int idx = _queue.IndexOf(it);
            if (idx >= 0 && idx < _queue.Count - 1) _queue.Move(idx, idx + 1);
        }
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is PrintQueueItem it)
        {
            _queue.Remove(it);
            UpdateQueueUi();
        }
    }

    private void UpdateQueueUi()
    {
        EmptyQueueHint.Visibility = _queue.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        int totalPages = _queue.Sum(i => i.ResolvePageIndices().Count * i.Copies);
        QueueSummaryText.Text = _queue.Count == 0 ? "0 ELEMENTI" : $"{_queue.Count} FILE · {totalPages} STAMPE";
        UpdateFooterControls();
    }

    private void UpdateRecentUi()
    {
        EmptyHistoryHint.Visibility = _recentPrints.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_recentPrints.Count > 0)
        {
            QuickRecentTitle.Text = _recentPrints[0].DisplayTitle;
            QuickRecentSub.Text = _recentPrints[0].Subtitle;
            QuickRecentBtn.IsEnabled = true;
        }
        else
        {
            QuickRecentTitle.Text = "Nessuna recente";
            QuickRecentSub.Text = "Dopo la prima stampa potrai rilanciarla in 1 click";
            QuickRecentBtn.IsEnabled = false;
        }
    }

    private async void QuickReplayLast_Click(object sender, RoutedEventArgs e)
    {
        if (_recentPrints.Count > 0) await LoadRecentRecordAsync(_recentPrints[0], jumpToPrint: true);
    }

    private async void ReplayRecentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is RecentPrintRecord rec)
            await LoadRecentRecordAsync(rec, jumpToPrint: false);
    }

    private async Task LoadRecentRecordAsync(RecentPrintRecord rec, bool jumpToPrint)
    {
        var existing = rec.FilePaths.Where(File.Exists).ToList();
        if (existing.Count == 0)
        {
            MessageBox.Show(this, "I file di questa stampa recente non sono più presenti su disco.", "File non trovati", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectProfileById(rec.ProfileId);
        _layout.ScaleMode = rec.ScaleMode;
        _layout.ScalePercent = rec.ScalePercent;
        _layout.ExactWidthMm = rec.ExactWidthMm;
        _layout.HorizontalOffsetMm = rec.HorizontalOffsetMm;
        _layout.BatchMode = rec.BatchMode;
        _layout.Density = rec.Density;
        _layout.Threshold = rec.Threshold;
        SyncUiFromLayout();

        _queue.Clear();
        await AddFilesToQueueAsync(existing);
        if (_queue.Count > 0) GoToStep(jumpToPrint ? 3 : 2);
    }

    // =========================================================================
    // STEP 3: STUDIO LAYOUT & INTERACTIVE WYSIWYG PREVIEW
    // =========================================================================
    private void SyncUiFromLayout()
    {
        _suppressUiEvents = true;
        ScaleFitRadio.IsChecked = _layout.ScaleMode == ScaleMode.FitToPaperWidth;
        ScalePctRadio.IsChecked = _layout.ScaleMode == ScaleMode.PercentOfNatural;
        ScaleMmRadio.IsChecked = _layout.ScaleMode == ScaleMode.ExactWidthMm;
        ScalePercentBox.Text = _layout.ScalePercent.ToString("0.#", CultureInfo.InvariantCulture);
        ExactWidthBox.Text = _layout.ExactWidthMm.ToString("0.#", CultureInfo.InvariantCulture);
        OffsetSlider.Value = Math.Clamp(_layout.HorizontalOffsetMm, -40, 40);
        OffsetValueLabel.Text = FormatOffset(_layout.HorizontalOffsetMm);
        SetDensityRadio(_layout.Density);
        ThresholdSlider.Value = _layout.Threshold;
        ContrastSlider.Value = _layout.Contrast;
        CutLinesSwitch.IsChecked = _layout.DrawCutLines;
        InvertSwitch.IsChecked = _layout.InvertColors;
        UpdateThermalLabels();
        UpdateBatchCardsVisual();
        _suppressUiEvents = false;
    }

    private void SetDensityRadio(int d)
    {
        Dens0.IsChecked = d == 0;
        Dens1.IsChecked = d == 1;
        Dens2.IsChecked = d == 2;
        Dens3.IsChecked = d == 3;
        Dens4.IsChecked = d == 4;
    }

    private void DensityRadio_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _layout.Density = Dens0.IsChecked == true ? 0 : Dens1.IsChecked == true ? 1 : Dens3.IsChecked == true ? 3 : Dens4.IsChecked == true ? 4 : 2;
        UpdateThermalLabels();
        SaveCurrentSettings();
        SchedulePreviewRebuild();
    }

    private void ScaleChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string pct)
        {
            _suppressUiEvents = true;
            ScalePctRadio.IsChecked = true;
            ScalePercentBox.Text = pct;
            _suppressUiEvents = false;
            LayoutOption_Changed(sender, e);
        }
    }

    private void AlignCenter_Click(object sender, RoutedEventArgs e) => SetHorizontalOffset(0.0);

    private void AlignLeft_Click(object sender, RoutedEventArgs e)
    {
        double w = _renderedJobs.Count > 0 ? _renderedJobs[_previewJobIndex].LabelWidthMm : ActiveProfile.PrintableWidthMm;
        double targetCenter = ActiveProfile.PaperLeftMm + 2.0 + (w / 2.0);
        SetHorizontalOffset(Math.Round(targetCenter - ActiveProfile.CenterXMm, 1));
    }

    private void AlignRight_Click(object sender, RoutedEventArgs e)
    {
        double w = _renderedJobs.Count > 0 ? _renderedJobs[_previewJobIndex].LabelWidthMm : ActiveProfile.PrintableWidthMm;
        double targetCenter = ActiveProfile.PaperRightMm - 2.0 - (w / 2.0);
        SetHorizontalOffset(Math.Round(targetCenter - ActiveProfile.CenterXMm, 1));
    }

    private void OffsetSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        _layout.HorizontalOffsetMm = Math.Round(OffsetSlider.Value * 2.0) / 2.0;
        OffsetValueLabel.Text = FormatOffset(_layout.HorizontalOffsetMm);
        SchedulePreviewRebuild();
    }

    private void ThermalPreview_HorizontalOffsetChanged(double newOffsetMm) => SetHorizontalOffset(newOffsetMm);

    private void SetHorizontalOffset(double offsetMm)
    {
        _layout.HorizontalOffsetMm = Math.Clamp(Math.Round(offsetMm * 2.0) / 2.0, -80.0, 80.0);
        _suppressUiEvents = true;
        OffsetSlider.Value = Math.Clamp(_layout.HorizontalOffsetMm, OffsetSlider.Minimum, OffsetSlider.Maximum);
        OffsetValueLabel.Text = FormatOffset(_layout.HorizontalOffsetMm);
        _suppressUiEvents = false;
        SchedulePreviewRebuild();
    }

    private void LayoutOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        SyncLayoutFromUi();
        UpdateThermalLabels();
        SaveCurrentSettings();
        SchedulePreviewRebuild();
    }

    private void SyncLayoutFromUi()
    {
        _layout.ScaleMode = ScaleFitRadio.IsChecked == true ? ScaleMode.FitToPaperWidth
            : ScalePctRadio.IsChecked == true ? ScaleMode.PercentOfNatural : ScaleMode.ExactWidthMm;

        if (TryParseDouble(ScalePercentBox.Text, out double pct)) _layout.ScalePercent = Math.Clamp(pct, 5.0, 500.0);
        if (TryParseDouble(ExactWidthBox.Text, out double ew)) _layout.ExactWidthMm = Math.Clamp(ew, 5.0, MediaRenderer.HeadWidthMm);

        _layout.OrientationMode = OrientKeepRadio.IsChecked == true ? OrientationMode.KeepOriginal
            : OrientRotRadio.IsChecked == true ? OrientationMode.Rotate90 : OrientationMode.AutoBestFit;

        _layout.BinarizationMode = BinDitherRadio.IsChecked == true
            ? BinarizationMode.FloydSteinbergDither : BinarizationMode.ThresholdSharp;

        _layout.Threshold = (int)Math.Round(ThresholdSlider.Value);
        _layout.Contrast = Math.Round(ContrastSlider.Value, 1);
        _layout.DrawCutLines = CutLinesSwitch.IsChecked == true;
        _layout.InvertColors = InvertSwitch.IsChecked == true;
    }

    private void UpdateThermalLabels()
    {
        DensityLabel.Text = _layout.Density switch
        {
            0 => "0 · Molto chiaro",
            1 => "1 · Chiaro",
            2 => "2 · Standard",
            3 => "3 · Scuro",
            _ => "4 · Massimo"
        };
        ThresholdValText.Text = _layout.Threshold.ToString(CultureInfo.InvariantCulture);
        ContrastValText.Text = $"{_layout.Contrast:0.0}×";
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
            ThermalPreview.UpdatePreview(null, ActiveProfile, 0);
            return;
        }

        SyncLayoutFromUi();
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

        ThermalPreview.UpdatePreview(job, ActiveProfile, _layout.HorizontalOffsetMm);
        PreviewPagerPanel.Visibility = _renderedJobs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PreviewPagerText.Text = $"{_previewJobIndex + 1}/{_renderedJobs.Count}";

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
    }

    private void SimulateFeed_Click(object sender, RoutedEventArgs e) => ThermalPreview.ToggleFeedSimulation();

    private void ThermalPreview_SimulationStateChanged(bool running, string status)
    {
        SimulateFeedBtn.Content = running ? "■ Ferma Simulazione" : "▶ Simula Uscita Carta";
        SimStatusLabel.Text = running ? status : "Trascina l'etichetta a SX/DX per rifinire la posizione";
    }

    private void MaskSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || ThermalPreview == null) return;
        ThermalPreview.ShowPaperMask = MaskSwitch.IsChecked == true;
    }

    private void ZoomPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || ThermalPreview == null) return;
        if (sender is FrameworkElement fe && TryParseDouble(fe.Tag?.ToString() ?? "1", out double z))
            ThermalPreview.ZoomFactor = z;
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
    // STEP 4: PRINT, REPEAT LOOP, GUIDED DUPLEX & AUTO-RECOVERY
    // =========================================================================
    private void SelectBatchContinuous_Click(object sender, RoutedEventArgs e) { _layout.BatchMode = BatchMode.ContinuousStrip; UpdateBatchCardsVisual(); _ = PrepareStep4Async(); }
    private void SelectBatchSeparate_Click(object sender, RoutedEventArgs e) { _layout.BatchMode = BatchMode.SeparateJobs; UpdateBatchCardsVisual(); _ = PrepareStep4Async(); }
    private void SelectBatchDuplex_Click(object sender, RoutedEventArgs e) { _layout.BatchMode = BatchMode.GuidedDuplexA4; UpdateBatchCardsVisual(); _ = PrepareStep4Async(); }

    private void UpdateBatchCardsVisual()
    {
        Border[] cards = [BatchCard0, BatchCard1, BatchCard2];
        int active = _layout.BatchMode switch
        {
            BatchMode.SeparateJobs => 1,
            BatchMode.GuidedDuplexA4 => 2,
            _ => 0
        };
        var orange = (Brush)FindResource("SignalOrangeBrush");
        var orangeSoft = (Brush)FindResource("SignalOrangeSoftBrush");
        var hairline = (Brush)FindResource("HairlineBrush");

        for (int i = 0; i < 3; i++)
        {
            cards[i].BorderBrush = i == active ? orange : hairline;
            cards[i].BorderThickness = i == active ? new Thickness(2) : new Thickness(1);
            cards[i].Background = i == active ? orangeSoft : Brushes.White;
        }
    }

    private void DecRepeatRuns_Click(object sender, RoutedEventArgs e)
    {
        _repeatRuns = Math.Max(1, _repeatRuns - 1);
        RepeatRunsText.Text = _repeatRuns.ToString(CultureInfo.InvariantCulture);
        _ = PrepareStep4Async();
    }

    private void IncRepeatRuns_Click(object sender, RoutedEventArgs e)
    {
        _repeatRuns = Math.Min(99, _repeatRuns + 1);
        RepeatRunsText.Text = _repeatRuns.ToString(CultureInfo.InvariantCulture);
        _ = PrepareStep4Async();
    }

    private async Task PrepareStep4Async()
    {
        await RebuildPreviewAsync();
        double lenMm = _renderedJobs.Sum(j => j.CanvasHeightMm) * _repeatRuns;
        double sec = _renderedJobs.Sum(j => j.EstimatedSeconds) * _repeatRuns;
        PreflightSummaryText.Text =
            $"{ActiveProfile.Name} (X={ActiveProfile.CenterXMm:0.#} mm) · " +
            $"{_renderedJobs.Count * _repeatRuns} invii ({lenMm:0.#} mm carta · ~{sec:0} s) · Densità {_layout.Density}/4";
    }

    private async void StartPrint_Click(object sender, RoutedEventArgs e) =>
        await ExecutePrintRunAsync(runs: _repeatRuns, infiniteLoop: ContinuousLoopSwitch.IsChecked == true, startFlatIndex: 0);

    private async void RepeatOne_Click(object sender, RoutedEventArgs e) =>
        await ExecutePrintRunAsync(runs: 1, infiniteLoop: false, startFlatIndex: 0);

    private async void ResumePrint_Click(object sender, RoutedEventArgs e)
    {
        if (_resumeJobFlatIndex >= 0)
        {
            int startIdx = _resumeJobFlatIndex;
            int runs = _resumeTotalRuns;
            RecoveryBanner.Visibility = Visibility.Collapsed;
            await ExecutePrintRunAsync(runs: runs, infiniteLoop: false, startFlatIndex: startIdx);
        }
    }

    private void CancelPrint_Click(object sender, RoutedEventArgs e)
    {
        _printCts?.Cancel();
        _duplexGate?.TrySetCanceled();
        AppendLog("[STOP] Annullamento richiesto dall'utente.");
    }

    private void ContinueDuplex_Click(object sender, RoutedEventArgs e)
    {
        DuplexPromptBox.Visibility = Visibility.Collapsed;
        _duplexGate?.TrySetResult(true);
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e) => PrintLogBox.Clear();

    private async Task ExecutePrintRunAsync(int runs, bool infiniteLoop, int startFlatIndex)
    {
        if (_isPrinting) return;
        await RebuildPreviewAsync();
        if (_renderedJobs.Count == 0) return;

        if (startFlatIndex == 0 && _renderedJobs.Any(j => j.HasHorizontalOverflow))
        {
            var ans = MessageBox.Show(this, "L'etichetta supera lateralmente i bordi della carta configurata.\nContinuare lo stesso?", "Avviso bordo carta", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ans != MessageBoxResult.Yes) return;
        }

        int tearPauseSec = int.TryParse(TearPauseBox.Text.Trim(), out int tp) ? Math.Clamp(tp, 0, 30) : 2;
        _isPrinting = true;
        RecoveryBanner.Visibility = Visibility.Collapsed;
        _resumeJobFlatIndex = -1;
        SetPrintingUiState(true);
        _printCts = new CancellationTokenSource();
        var ct = _printCts.Token;

        int totalSteps = infiniteLoop ? int.MaxValue : _renderedJobs.Count * runs;
        int currentFlatIndex = startFlatIndex;
        int printedThisSession = 0;

        try
        {
            AppendLog(infiniteLoop
                ? "=== Avvio ciclo continuo diretto USB (premi STOP per terminare) ==="
                : $"=== Avvio stampa diretta USB ({(totalSteps - startFlatIndex)} job da completare) ===");

            while (infiniteLoop || currentFlatIndex < totalSteps)
            {
                ct.ThrowIfCancellationRequested();
                int jIdx = currentFlatIndex % _renderedJobs.Count;
                var job = _renderedJobs[jIdx];
                string stepTag = infiniteLoop ? $"#{currentFlatIndex + 1}" : $"{currentFlatIndex + 1}/{totalSteps}";

                // Guided Duplex prompt between pages
                if (_layout.BatchMode == BatchMode.GuidedDuplexA4 && currentFlatIndex > startFlatIndex)
                {
                    DuplexPromptTitle.Text = $"Pronto per: {job.Title} — gira/inserisci il foglio A4";
                    DuplexPromptBox.Visibility = Visibility.Visible;
                    PrintPhaseText.Text = $"In attesa foglio A4 per '{job.Title}'...";
                    if (SoundSwitch.IsChecked == true) SystemSounds.Asterisk.Play();

                    _duplexGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var reg = ct.Register(() => _duplexGate.TrySetCanceled());
                    await _duplexGate.Task;
                }

                // Wait for USB online + 0x00 Ready
                var waitP = new Progress<string>(msg => PrintPhaseText.Text = $"[{stepTag}] {msg}");
                var readyTel = await _transport.WaitForReadyAsync(waitP, TimeSpan.FromSeconds(150), ct);
                ApplyTelemetryToUi(readyTel);
                AppendLog($"[{stepTag}] PRONTA (0x00) | Batt {readyTel.BatteryDisplay} | Invio '{job.Title}' ({job.PacketBytes.Length:N0} B)");

                var xferP = new Progress<PrintTransferProgress>(p =>
                {
                    PrintPhaseText.Text = $"[{stepTag}] {job.Title} — {p.Phase}";
                    double pct = infiniteLoop ? p.Percent : ((currentFlatIndex + (p.Percent / 100.0)) / totalSteps) * 100.0;
                    PrintProgressBar.Value = pct;
                    PrintPercentText.Text = $"{pct:0}%";
                });

                var postTel = await _transport.SendPacketDirectAsync(job.PacketBytes, 4096, 5, xferP, ct);
                ApplyTelemetryToUi(postTel);

                printedThisSession++;
                currentFlatIndex++;
                AppendLog($"[{stepTag}] Completato! Stato finale: {postTel.StatusTitle} | Batt {postTel.BatteryDisplay}");

                // Countdown tear pause between consecutive jobs
                if ((infiniteLoop || currentFlatIndex < totalSteps) && _layout.BatchMode != BatchMode.GuidedDuplexA4)
                {
                    int pauseMs = Math.Max(800, tearPauseSec * 1000);
                    for (int s = tearPauseSec; s > 0; s--)
                    {
                        PrintPhaseText.Text = $"Copia {stepTag} completata! Strappa l'etichetta — prossima tra {s} s...";
                        await Task.Delay(1000, ct);
                    }
                    if (tearPauseSec == 0) await Task.Delay(pauseMs, ct);
                }
            }

            RecordCompletedSession(printedThisSession);
            PrintPhaseText.Text = $"Completate tutte le stampe ({printedThisSession}) — A10a PRONTA!";
            PrintProgressBar.Value = 100;
            PrintPercentText.Text = "100%";
            if (SoundSwitch.IsChecked == true) SystemSounds.Asterisk.Play();
            AppendLog("=== Sessione completata senza errori ===");
        }
        catch (OperationCanceledException)
        {
            if (printedThisSession > 0) RecordCompletedSession(printedThisSession);
            PrintPhaseText.Text = $"Stampa fermata ({printedThisSession} completate).";
            AppendLog($"Ciclo fermato ({printedThisSession} stampe eseguite).");
        }
        catch (Exception ex)
        {
            if (printedThisSession > 0) RecordCompletedSession(printedThisSession);
            _resumeJobFlatIndex = currentFlatIndex;
            _resumeTotalRuns = runs;
            RecoveryTitle.Text = $"Interruzione USB al job {currentFlatIndex + 1} — nessuna copia persa";
            RecoveryDetail.Text = $"{ex.Message}  ·  Riaccendi la A10a (2-3 s) e premi 'Riprendi da qui'.";
            RecoveryBanner.Visibility = Visibility.Visible;
            PrintPhaseText.Text = $"Interrotto: {ex.Message}";
            AppendLog($"[ERRORE] {ex.Message} (pronto per ripresa dal job #{currentFlatIndex + 1})");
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

    private void RecordCompletedSession(int printedCount)
    {
        var filePaths = _queue.Where(q => !q.IsClipboard && !string.IsNullOrEmpty(q.FilePath)).Select(q => q.FilePath).Distinct().ToList();
        string title = _queue.Count == 1 ? _queue[0].FileName : $"{_queue.Count} file ({_queue[0].FileName}...)";

        var rec = new RecentPrintRecord
        {
            DisplayTitle = title,
            FilePaths = filePaths,
            ProfileId = ActiveProfile.Id,
            ProfileName = ActiveProfile.Name,
            ScaleMode = _layout.ScaleMode,
            ScalePercent = _layout.ScalePercent,
            ExactWidthMm = _layout.ExactWidthMm,
            HorizontalOffsetMm = _layout.HorizontalOffsetMm,
            BatchMode = _layout.BatchMode,
            Density = _layout.Density,
            Threshold = _layout.Threshold,
            PrintedAt = DateTime.Now
        };

        ProfileStore.RecordRecentPrint(_settings, rec, printedCount);
        _recentPrints.Clear();
        foreach (var r in _settings.RecentPrints) _recentPrints.Add(r);
        UpdateDailyCounterLabel();
        UpdateRecentUi();
    }

    private void SetPrintingUiState(bool printing)
    {
        StartPrintBtn.IsEnabled = !printing;
        RepeatOneBtn.IsEnabled = !printing;
        CancelPrintBtn.Visibility = printing ? Visibility.Visible : Visibility.Collapsed;
        BackStepBtn.IsEnabled = !printing && _currentStep > 0;
        NextStepBtn.IsEnabled = !printing && _currentStep < 3;
    }

    private void AppendLog(string message)
    {
        PrintLogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        PrintLogBox.ScrollToEnd();
    }

    private static string FormatOffset(double v) =>
        Math.Abs(v) < 0.05 ? "0.0 mm (Centro)" : $"{(v > 0 ? "+" : "")}{v:0.0} mm";

    private static bool TryParseDouble(string text, out double value) =>
        double.TryParse((text ?? string.Empty).Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
