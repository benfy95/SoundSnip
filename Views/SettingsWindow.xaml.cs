using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SoundSnip.Models;
using SoundSnip.Services;

namespace SoundSnip.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private uint _capturedModifiers;
    private int _capturedVirtualKey;

    public SettingsWindow(
        AppSettings settings,
        List<AudioDeviceItem> devices,
        List<ExportFormatOption> formats)
    {
        InitializeComponent();
        WindowThemeHelper.ApplyDarkTitleBar(this);

        _settings = settings;
        _capturedModifiers = settings.HotkeyModifiers;
        _capturedVirtualKey = settings.HotkeyVirtualKey;

        HotkeyBox.Text = FormatHotkey(_capturedModifiers, _capturedVirtualKey);

        DeviceCombo.ItemsSource = devices;
        var selectedDev = devices.FirstOrDefault(d => d.Id == settings.SelectedDeviceId) ?? devices.FirstOrDefault();
        DeviceCombo.SelectedItem = selectedDev;

        FormatCombo.ItemsSource = formats;
        var selectedFmt = formats.FirstOrDefault(f => f.Format == settings.DefaultFormat) ?? formats.FirstOrDefault();
        FormatCombo.SelectedItem = selectedFmt;

        foreach (ComboBoxItem item in BitrateCombo.Items)
        {
            if (int.TryParse(item.Tag?.ToString(), out int kbps) && kbps == settings.ExportBitrateKbps)
            {
                BitrateCombo.SelectedItem = item;
                break;
            }
        }
        BitrateCombo.SelectedIndex = BitrateCombo.SelectedIndex < 0 ? 1 : BitrateCombo.SelectedIndex;

        var languages = LocalizationService.Instance.GetLanguageOptions();
        LanguageCombo.ItemsSource = languages;
        LanguageCombo.SelectedItem = languages.FirstOrDefault(l =>
            string.Equals(l.Code, settings.Language, StringComparison.OrdinalIgnoreCase)) ?? languages[0];

        OutputDirBox.Text = settings.OutputDirectory;
        AlwaysOnTopCheck.IsChecked = settings.AlwaysOnTop;
        AutoOpenListCheck.IsChecked = settings.AutoOpenListAfterStop;
        ConfirmDeleteTrackCheck.IsChecked = settings.ConfirmDeleteTrack;
    }

    private void HotkeyBox_GotFocus(object sender, RoutedEventArgs e)
    {
        HotkeyHintText.Text = LocalizationService.Instance.T("SettingsShortcutListening");
    }

    private void HotkeyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        HotkeyHintText.Text = LocalizationService.Instance.T("SettingsShortcutHint");
    }

    private void HotkeyBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        e.Handled = true;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.DeadCharProcessed)
        {
            return;
        }

        uint mods = 0;
        var kbMods = Keyboard.Modifiers;
        if (kbMods.HasFlag(ModifierKeys.Control)) mods |= 0x0002;
        if (kbMods.HasFlag(ModifierKeys.Alt)) mods |= 0x0001;
        if (kbMods.HasFlag(ModifierKeys.Shift)) mods |= 0x0004;
        if (kbMods.HasFlag(ModifierKeys.Windows)) mods |= 0x0008;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return;

        _capturedModifiers = mods;
        _capturedVirtualKey = vk;
        HotkeyBox.Text = FormatHotkey(_capturedModifiers, _capturedVirtualKey);
        HotkeyHintText.Text = LocalizationService.Instance.F("SettingsShortcutSet", HotkeyBox.Text);
    }

    private void ResetShortcut_Click(object sender, RoutedEventArgs e)
    {
        _capturedModifiers = 0x0001; // MOD_ALT
        _capturedVirtualKey = KeyInterop.VirtualKeyFromKey(Key.R);
        HotkeyBox.Text = FormatHotkey(_capturedModifiers, _capturedVirtualKey);
        HotkeyHintText.Text = LocalizationService.Instance.T("SettingsShortcutReset");
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = LocalizationService.Instance.T("SelectOutputFolderDesc"),
            SelectedPath = OutputDirBox.Text,
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            OutputDirBox.Text = dialog.SelectedPath;
        }
    }

    private void AboutLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = e.Uri.AbsoluteUri,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore browser launch errors
        }
        e.Handled = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.HotkeyModifiers = _capturedModifiers;
        _settings.HotkeyVirtualKey = _capturedVirtualKey;

        if (DeviceCombo.SelectedItem is AudioDeviceItem dev)
            _settings.SelectedDeviceId = dev.Id;

        if (FormatCombo.SelectedItem is ExportFormatOption fmt)
            _settings.DefaultFormat = fmt.Format;

        if (BitrateCombo.SelectedItem is ComboBoxItem br && int.TryParse(br.Tag?.ToString(), out int kbps))
            _settings.ExportBitrateKbps = kbps;

        if (LanguageCombo.SelectedItem is LanguageOption lang)
            _settings.Language = lang.Code;

        if (!string.IsNullOrWhiteSpace(OutputDirBox.Text))
            _settings.OutputDirectory = OutputDirBox.Text.Trim();

        _settings.AlwaysOnTop = AlwaysOnTopCheck.IsChecked == true;
        _settings.AutoOpenListAfterStop = AutoOpenListCheck.IsChecked == true;
        _settings.ConfirmDeleteTrack = ConfirmDeleteTrackCheck.IsChecked == true;

        DialogResult = true;
        Close();
    }

    private static string FormatHotkey(uint mods, int vk)
    {
        var temp = new AppSettings { HotkeyModifiers = mods, HotkeyVirtualKey = vk };
        return temp.GetHotkeyDisplayString();
    }
}
