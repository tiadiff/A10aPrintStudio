using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace A10aPrintStudio.Models;

public sealed class PrintQueueItem : INotifyPropertyChanged
{
    private int _copies = 1;
    private string _pageRange = "Tutte";

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string FilePath { get; init; } = string.Empty;
    public string CustomDisplayName { get; init; } = string.Empty;
    public BitmapSource? InMemoryBitmap { get; init; }
    public string FileName => !string.IsNullOrEmpty(CustomDisplayName) ? CustomDisplayName : Path.GetFileName(FilePath);
    public bool IsPdf { get; init; }
    public bool IsClipboard => InMemoryBitmap != null;
    public int PageCount { get; init; } = 1;
    public int SourceWidthPx { get; init; }
    public int SourceHeightPx { get; init; }
    public double SourceDpiX { get; init; } = 96.0;
    public double SourceDpiY { get; init; } = 96.0;
    public double NaturalWidthMm { get; init; }
    public double NaturalHeightMm { get; init; }
    public BitmapSource? Thumbnail { get; init; }

    public int Copies
    {
        get => _copies;
        set
        {
            int clamped = Math.Clamp(value, 1, 99);
            if (_copies != clamped)
            {
                _copies = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MetaSummary));
            }
        }
    }

    public string PageRange
    {
        get => _pageRange;
        set
        {
            string normalized = string.IsNullOrWhiteSpace(value) ? "Tutte" : value.Trim();
            if (_pageRange != normalized)
            {
                _pageRange = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MetaSummary));
            }
        }
    }

    public string TypeBadge => IsClipboard
        ? "APPUNTI"
        : IsPdf ? $"PDF · {PageCount}p" : Path.GetExtension(FilePath).TrimStart('.').ToUpperInvariant();

    public string MetaSummary
    {
        get
        {
            string dim = $"{NaturalWidthMm:0.#} × {NaturalHeightMm:0.#} mm";
            if (IsPdf)
            {
                return $"{PageCount} pag. · {PageRange} · {dim}";
            }
            return $"{dim} · {SourceWidthPx}×{SourceHeightPx} px";
        }
    }

    public List<int> ResolvePageIndices()
    {
        if (!IsPdf || PageCount <= 1) return [0];

        if (string.IsNullOrWhiteSpace(PageRange) ||
            PageRange.Equals("Tutte", StringComparison.OrdinalIgnoreCase) ||
            PageRange.Equals("All", StringComparison.OrdinalIgnoreCase) ||
            PageRange == "*")
        {
            return Enumerable.Range(0, PageCount).ToList();
        }

        var pages = new List<int>();
        foreach (string token in PageRange.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Contains('-'))
            {
                string[] parts = token.Split('-', 2);
                if (int.TryParse(parts[0], out int start) && int.TryParse(parts[1], out int end))
                {
                    int lo = Math.Clamp(Math.Min(start, end), 1, PageCount);
                    int hi = Math.Clamp(Math.Max(start, end), 1, PageCount);
                    for (int p = lo; p <= hi; p++) pages.Add(p - 1);
                }
            }
            else if (int.TryParse(token, out int single))
            {
                pages.Add(Math.Clamp(single, 1, PageCount) - 1);
            }
        }

        return pages.Count > 0 ? pages : [0];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
