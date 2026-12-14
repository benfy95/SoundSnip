using System.ComponentModel;
using System.Globalization;

namespace SoundSnip.Services;

public class LanguageOption
{
    public string Code { get; init; } = "auto";
    public string DisplayName { get; init; } = string.Empty;

    public override string ToString() => DisplayName;
}

public sealed class LocalizationService : INotifyPropertyChanged
{
    public static LocalizationService Instance { get; } = new();

    private string _configuredCode = "auto";
    private string _resolvedCode = "en";
    private Dictionary<string, string> _current = Translations.English;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    public string ConfiguredCode => _configuredCode;
    public string ResolvedCode => _resolvedCode;

    public List<LanguageOption> GetLanguageOptions() =>
    [
        new() { Code = "auto", DisplayName = T("LangAuto") },
        new() { Code = "en", DisplayName = "English" },
        new() { Code = "zh-CN", DisplayName = "简体中文 (Simplified Chinese)" },
        new() { Code = "zh-TW", DisplayName = "繁體中文 (Traditional Chinese)" },
        new() { Code = "ja", DisplayName = "日本語 (Japanese)" },
        new() { Code = "ko", DisplayName = "한국어 (Korean)" },
        new() { Code = "es", DisplayName = "Español (Spanish)" },
        new() { Code = "de", DisplayName = "Deutsch (German)" },
        new() { Code = "fr", DisplayName = "Français (French)" }
    ];

    public string this[string key] => T(key);

    public string T(string key)
    {
        if (_current.TryGetValue(key, out var val))
            return val;
        if (Translations.English.TryGetValue(key, out var fallback))
            return fallback;
        return key;
    }

    public string F(string key, params object[] args)
    {
        string template = T(key);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }

    public void SetLanguage(string? code)
    {
        _configuredCode = string.IsNullOrWhiteSpace(code) ? "auto" : code.Trim();
        _resolvedCode = ResolveLanguageCode(_configuredCode);
        _current = Translations.GetDictionary(_resolvedCode);

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke();
    }

    private static string ResolveLanguageCode(string code)
    {
        if (!string.Equals(code, "auto", StringComparison.OrdinalIgnoreCase))
            return Translations.NormalizeCode(code);

        var ui = CultureInfo.CurrentUICulture;
        string name = ui.Name;
        string twoLetter = ui.TwoLetterISOLanguageName.ToLowerInvariant();

        if (twoLetter == "zh")
        {
            if (name.Contains("Hant", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-TW", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-HK", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith("-MO", StringComparison.OrdinalIgnoreCase))
            {
                return "zh-TW";
            }
            return "zh-CN";
        }

        return twoLetter switch
        {
            "ja" => "ja",
            "ko" => "ko",
            "es" => "es",
            "de" => "de",
            "fr" => "fr",
            _ => "en"
        };
    }
}
