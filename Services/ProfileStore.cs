using System.IO;
using System.Text.Json;
using A10aPrintStudio.Models;

namespace A10aPrintStudio.Services;

public static class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "A10aPrintStudio",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null && loaded.Profiles.Count > 0)
                {
                    EnsureDefaultProfilesPresent(loaded);
                    RolloverDailyCounter(loaded);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to clean defaults if settings file is corrupted.
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            RolloverDailyCounter(settings);
            string? dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Non-fatal persistence failure.
        }
    }

    public static void RecordRecentPrint(AppSettings settings, RecentPrintRecord record, int printedItems)
    {
        RolloverDailyCounter(settings);
        settings.PrintedTodayCount += Math.Max(1, printedItems);

        if (record.FilePaths.Count > 0)
        {
            settings.RecentPrints.RemoveAll(r =>
                r.FilePaths.SequenceEqual(record.FilePaths, StringComparer.OrdinalIgnoreCase) &&
                r.ProfileId == record.ProfileId);
            settings.RecentPrints.Insert(0, record);
            if (settings.RecentPrints.Count > 8)
            {
                settings.RecentPrints.RemoveRange(8, settings.RecentPrints.Count - 8);
            }
        }

        Save(settings);
    }

    private static void RolloverDailyCounter(AppSettings settings)
    {
        string today = DateTime.Today.ToString("yyyy-MM-dd");
        if (settings.PrintedTodayDate != today)
        {
            settings.PrintedTodayDate = today;
            settings.PrintedTodayCount = 0;
        }
    }

    private static void EnsureDefaultProfilesPresent(AppSettings settings)
    {
        var defaults = PaperProfile.CreateDefaults();
        foreach (var def in defaults)
        {
            if (!settings.Profiles.Any(p => p.Id == def.Id))
            {
                settings.Profiles.Add(def);
            }
        }
    }
}
