using System.Text.Json.Serialization;

namespace A10aPrintStudio.Models;

public sealed class PaperProfile
{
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
    public string SummaryLine => IsA4Full
        ? $"A4 intero ({PaperWidthMm:0.#} mm) • Centro {CenterXMm:0.#} mm"
        : $"Rotolo {PaperWidthMm:0.#} mm (area utile {PrintableWidthMm:0.#} mm) • Centro X={CenterXMm:0.#} mm";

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
            Name = "Rotolo Adesivo 55 mm (Posizione Calibrata)",
            Description = "Calibrato sul segno verde della tua A10a: rotolo 55 mm centrato a X=81,5 mm, margine sicuro ~5 mm per lato.",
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
            Name = "Foglio A4 Intero (210 × 297 mm)",
            Description = "Tutta la testina termica da 204 mm per documenti, manuali fronte/retro o stampe in scala percentuale su A4.",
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
            Name = "Rotolo Adesivo 55 mm (Centro Fessura)",
            Description = "Rotolo 55 mm centrato esattamente al centro della fessura A4 (X=102,1 mm).",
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
            Name = "Rotolo Termico 58 mm (Centro)",
            Description = "Classico rotolo scontrini/etichette da 58 mm centrato a X=102,1 mm (area utile 48 mm).",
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
