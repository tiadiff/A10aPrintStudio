namespace A10aPrintStudio.Models;

public enum ScaleMode
{
    FitToPaperWidth,
    PercentOfNatural,
    ExactWidthMm
}

public enum OrientationMode
{
    AutoBestFit,
    KeepOriginal,
    Rotate90
}

public enum BinarizationMode
{
    ThresholdSharp,
    FloydSteinbergDither
}

public enum BatchMode
{
    ContinuousStrip,
    SeparateJobs,
    GuidedDuplexA4
}

public sealed class PrintLayoutOptions
{
    public ScaleMode ScaleMode { get; set; } = ScaleMode.FitToPaperWidth;
    public double ScalePercent { get; set; } = 100.0;
    public double ExactWidthMm { get; set; } = 44.0;
    public double HorizontalOffsetMm { get; set; } = 0.0;
    public OrientationMode OrientationMode { get; set; } = OrientationMode.AutoBestFit;
    public BinarizationMode BinarizationMode { get; set; } = BinarizationMode.ThresholdSharp;
    public BatchMode BatchMode { get; set; } = BatchMode.ContinuousStrip;
    public int Density { get; set; } = 2;
    public int Threshold { get; set; } = 175;
    public double Contrast { get; set; } = 1.0; // 0.6 .. 1.8
    public bool InvertColors { get; set; }
    public bool DrawCutLines { get; set; } = true;
    public int TearPauseSeconds { get; set; } = 2;
    public int RepeatAllMultiplier { get; set; } = 1;
}

public sealed class RecentPrintRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DisplayTitle { get; set; } = string.Empty;
    public List<string> FilePaths { get; set; } = [];
    public string ProfileId { get; set; } = string.Empty;
    public string ProfileName { get; set; } = string.Empty;
    public ScaleMode ScaleMode { get; set; }
    public double ScalePercent { get; set; } = 100.0;
    public double ExactWidthMm { get; set; } = 44.0;
    public double HorizontalOffsetMm { get; set; }
    public BatchMode BatchMode { get; set; }
    public int Density { get; set; } = 2;
    public int Threshold { get; set; } = 175;
    public DateTime PrintedAt { get; set; } = DateTime.Now;

    public string Subtitle => $"{ProfileName} • {PrintedAt:dd/MM HH:mm}";
}

public sealed class AppSettings
{
    public string SelectedProfileId { get; set; } = "roll-55-calibrated-green";
    public List<PaperProfile> Profiles { get; set; } = PaperProfile.CreateDefaults();
    public List<RecentPrintRecord> RecentPrints { get; set; } = [];
    public int DefaultDensity { get; set; } = 2;
    public int DefaultThreshold { get; set; } = 175;
    public bool KeepAliveEnabled { get; set; } = true;
    public bool SoundFeedbackEnabled { get; set; } = true;
    public int PrintedTodayCount { get; set; }
    public string PrintedTodayDate { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
    public string LastBrowseFolder { get; set; } = string.Empty;
}
