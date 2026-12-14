using System.Windows;
using System.Windows.Input;

namespace SoundSnip.Views;

public partial class TrayMenuWindow : Window
{
    private readonly Action _onShowBar;
    private readonly Action _onListAll;
    private readonly Action _onSettings;
    private readonly Action _onToggleRecord;
    private readonly Action _onQuit;

    public TrayMenuWindow(
        bool isRecording,
        Action onShowBar,
        Action onListAll,
        Action onSettings,
        Action onToggleRecord,
        Action onQuit)
    {
        InitializeComponent();

        _onShowBar = onShowBar;
        _onListAll = onListAll;
        _onSettings = onSettings;
        _onToggleRecord = onToggleRecord;
        _onQuit = onQuit;

        var loc = Services.LocalizationService.Instance;
        ShowBarBtn.Content = loc.T("TrayOpenBar");
        ListAllBtn.Content = loc.T("TrayListAll");
        SettingsBtn.Content = loc.T("TraySettings");
        QuitBtn.Content = loc.T("TrayQuit");
        RecordActionBtn.Content = isRecording ? loc.T("TrayStopRec") : loc.T("TrayStartRec");
        if (isRecording)
            RecordActionBtn.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 110, 120));
    }

    public void ShowAtCursor()
    {
        var cursorPos = System.Windows.Forms.Cursor.Position;

        // Convert physical screen pixels to WPF DIPs
        var source = PresentationSource.FromVisual(System.Windows.Application.Current.MainWindow);
        double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double dipX = cursorPos.X * dpiX;
        double dipY = cursorPos.Y * dpiY;

        // Measure to position cleanly above taskbar
        Opacity = 0;
        Show();
        UpdateLayout();

        var workArea = SystemParameters.WorkArea;
        double targetLeft = dipX - ActualWidth + 18;
        double targetTop = dipY - ActualHeight + 8;

        Left = Math.Clamp(targetLeft, workArea.Left + 4, Math.Max(workArea.Left + 4, workArea.Right - ActualWidth - 4));
        Top = Math.Clamp(targetTop, workArea.Top + 4, Math.Max(workArea.Top + 4, workArea.Bottom - ActualHeight - 4));

        Opacity = 1;
        Activate();
        Focus();
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        SafeClose();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            SafeClose();
    }

    private void SafeClose()
    {
        try { Close(); } catch { }
    }

    private void ShowBar_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        _onShowBar();
    }

    private void ListAll_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        _onListAll();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        _onSettings();
    }

    private void ToggleRecord_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        _onToggleRecord();
    }

    private void Quit_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        _onQuit();
    }
}
