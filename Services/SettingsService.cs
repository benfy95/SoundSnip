using System.IO;
using System.Text.Json;
using SoundSnip.Models;

namespace SoundSnip.Services;

public class SettingsService
{
    private static readonly string PortableConfigPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
    private static readonly string LegacyConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundSnip", "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public AppSettings Load()
    {
        // Prefer settings.json next to SoundSnip.exe; fall back to legacy AppData path if migrating
        string? sourcePath = File.Exists(PortableConfigPath)
            ? PortableConfigPath
            : (File.Exists(LegacyConfigPath) ? LegacyConfigPath : null);

        if (sourcePath != null)
        {
            try
            {
                var json = File.ReadAllText(sourcePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (settings != null)
                {
                    if (string.IsNullOrWhiteSpace(settings.OutputDirectory))
                    {
                        settings.OutputDirectory = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "SoundSnip");
                    }

                    // If loaded from legacy path, save a copy next to the exe
                    if (sourcePath == LegacyConfigPath)
                        Save(settings);

                    return settings;
                }
            }
            catch
            {
                // Fall back to defaults on corrupted config
            }
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        try
        {
            File.WriteAllText(PortableConfigPath, json);
        }
        catch
        {
            // Fallback to AppData only if the exe directory is read-only
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LegacyConfigPath)!);
                File.WriteAllText(LegacyConfigPath, json);
            }
            catch
            {
                // Best-effort save
            }
        }
    }
}
