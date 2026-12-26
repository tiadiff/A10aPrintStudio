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
    public OrientationMode OrientationMode { get; set; } = OrientationMode.AutoBestFit;
    public BinarizationMode BinarizationMode { get; set; } = BinarizationMode.ThresholdSharp;
    public BatchMode BatchMode { get; set; } = BatchMode.ContinuousStrip;
    public int Density { get; set; } = 2;
    public int Threshold { get; set; } = 175;
    public bool DrawCutLines { get; set; } = true;
    public int PauseBetweenJobsMs { get; set; } = 900;
    public int RepeatAllMultiplier { get; set; } = 1;
}

public sealed class AppSettings
{
    public string SelectedProfileId { get; set; } = "roll-55-calibrated-green";
    public List<PaperProfile> Profiles { get; set; } = PaperProfile.CreateDefaults();
    public int DefaultDensity { get; set; } = 2;
    public int DefaultThreshold { get; set; } = 175;
    public bool KeepAliveEnabled { get; set; } = true;
    public string LastBrowseFolder { get; set; } = string.Empty;
}
