using System.Windows.Input;

namespace SoundSnip.Models;

public class AppSettings
{
    public string? SelectedDeviceId { get; set; }

    // Default shortcut: Alt + R (configurable to anything, e.g. PrintScreen, F9, Ctrl+Shift+R, etc.)
    public uint HotkeyModifiers { get; set; } = 0x0001; // MOD_ALT
    public int HotkeyVirtualKey { get; set; } = KeyInterop.VirtualKeyFromKey(Key.R);

    public ExportFormat DefaultFormat { get; set; } = ExportFormat.M4a;
    public int ExportBitrateKbps { get; set; } = 192;
    public string OutputDirectory { get; set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "SoundSnip");

    public bool AlwaysOnTop { get; set; } = true;
    public bool AutoOpenListAfterStop { get; set; } = false;
    public bool ConfirmDeleteTrack { get; set; } = true;
    public double TrimStepSeconds { get; set; } = 0.1;
    public string Language { get; set; } = "auto";

    public double? BarLeft { get; set; }
    public double? BarTop { get; set; }

    public string GetHotkeyDisplayString()
    {
        var parts = new List<string>();
        if ((HotkeyModifiers & 0x0002) != 0) parts.Add("Ctrl");
        if ((HotkeyModifiers & 0x0001) != 0) parts.Add("Alt");
        if ((HotkeyModifiers & 0x0004) != 0) parts.Add("Shift");
        if ((HotkeyModifiers & 0x0008) != 0) parts.Add("Win");

        var key = KeyInterop.KeyFromVirtualKey(HotkeyVirtualKey);
        string keyName = key switch
        {
            Key.Snapshot => "PrintScreen",
            Key.OemTilde => "`",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            _ => key.ToString()
        };
        parts.Add(keyName);
        return string.Join("+", parts);
    }
}
