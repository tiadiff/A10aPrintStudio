using System.Text.Json.Serialization;

namespace A10aPrintStudio.Models;

public sealed class PaperProfile
{
    // Empirical optical paper sensor sweet-spot zone on A10a (204.2 mm thermal head)
    public const double SensorZoneLeftMm = 74.0;
    public const double SensorZoneRightMm = 128.0;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Nuovo Profilo";
    public string Description { get; set; } = string.Empty;
    public bool IsA4Full { get; set; }
    public double PaperWidthMm { get; set; } = 55.0;
    public double PrintableWidthMm { get; set; } = 44.0;
    public double CenterXMm { get; set; } = 81.5;
    public double TopMarginMm { get; set; } = 2.0;
    public double GapMm { get; set; } = 6.0;
    public double BottomFeedMm { get; set; } = 8.0;
    public bool IsBuiltIn { get; set; }

    [JsonIgnore]
    public double PaperLeftMm => Math.Max(0.0, CenterXMm - (PaperWidthMm / 2.0));

    [JsonIgnore]
    public double PaperRightMm => Math.Min(204.2, CenterXMm + (PaperWidthMm / 2.0));

    [JsonIgnore]
    public bool CoversOpticalSensor =>
        PaperRightMm >= SensorZoneLeftMm && PaperLeftMm <= SensorZoneRightMm;

    [JsonIgnore]
    public string SummaryLine => IsA4Full
        ? $"A4 • {PaperWidthMm:0.#} mm"
        : $"Rotolo {PaperWidthMm:0.#} mm • X={CenterXMm:0.#} mm";

    public PaperProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Description = Description,
        IsA4Full = IsA4Full,
        PaperWidthMm = PaperWidthMm,
        PrintableWidthMm = PrintableWidthMm,
        CenterXMm = CenterXMm,
        TopMarginMm = TopMarginMm,
        GapMm = GapMm,
        BottomFeedMm = BottomFeedMm,
        IsBuiltIn = IsBuiltIn
    };

    public static List<PaperProfile> CreateDefaults() =>
    [
        new PaperProfile
        {
            Id = "roll-55-calibrated-green",
            Name = "Rotolo 55 mm • Calibrato",
            Description = "Posizione sul segno verde (X=81,5 mm, area utile 44 mm).",
            IsA4Full = false,
            PaperWidthMm = 55.0,
            PrintableWidthMm = 44.0,
            CenterXMm = 81.5,
            TopMarginMm = 2.0,
            GapMm = 6.0,
            BottomFeedMm = 8.0,
            IsBuiltIn = true
        },
        new PaperProfile
        {
            Id = "a4-full",
            Name = "Foglio A4 • 204 mm",
            Description = "Tutta la testina termica per documenti, manuali e scale %.",
            IsA4Full = true,
            PaperWidthMm = 204.2,
            PrintableWidthMm = 204.0,
            CenterXMm = 102.1,
            TopMarginMm = 4.0,
            GapMm = 8.0,
            BottomFeedMm = 6.0,
            IsBuiltIn = true
        },
        new PaperProfile
        {
            Id = "roll-55-center",
            Name = "Rotolo 55 mm • Centro",
            Description = "Rotolo 55 mm centrato nella fessura A4 (X=102,1 mm).",
            IsA4Full = false,
            PaperWidthMm = 55.0,
            PrintableWidthMm = 44.0,
            CenterXMm = 102.1,
            TopMarginMm = 2.0,
            GapMm = 6.0,
            BottomFeedMm = 8.0,
            IsBuiltIn = true
        },
        new PaperProfile
        {
            Id = "roll-58-center",
            Name = "Rotolo 58 mm • Scontrini",
            Description = "Rotolo termico 58 mm centrato (area utile 48 mm).",
            IsA4Full = false,
            PaperWidthMm = 58.0,
            PrintableWidthMm = 48.0,
            CenterXMm = 102.1,
            TopMarginMm = 2.0,
            GapMm = 6.0,
            BottomFeedMm = 8.0,
            IsBuiltIn = true
        }
    ];
}
