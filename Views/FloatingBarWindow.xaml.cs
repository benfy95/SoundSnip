using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SoundSnip.Models;
using SoundSnip.Services;
using Forms = System.Windows.Forms;

namespace SoundSnip.Views;

public partial class FloatingBarWindow : Window
{
    private readonly SettingsService _settingsService = new();
    private readonly AudioCaptureService _captureService = new();
    private readonly AudioPlaybackService _playbackService = new();
    private readonly AudioExportService _exportService = new();
    private readonly GlobalHotkeyService _hotkeyService = new();
    private readonly ObservableCollection<RecordingTrack> _tracks = new();
    private readonly DispatcherTimer _uiTimer;

    private AppSettings _settings;
    private RecordingsWindow? _recordingsWindow;
    private TrayMenuWindow? _trayMenu;
    private Forms.NotifyIcon? _trayIcon;
    private float _smoothedLevel;
    private bool _isExiting;
    private bool _isTransitioning;

    private static readonly SolidColorBrush IdleRecBg = new(System.Windows.Media.Color.FromRgb(39, 44, 60));
    private static readonly SolidColorBrush IdleRecBorder = new(System.Windows.Media.Color.FromRgb(66, 75, 100));
    private static readonly SolidColorBrush ActiveRecBg = new(System.Windows.Media.Color.FromRgb(220, 38, 38));
    private static readonly SolidColorBrush ActiveRecBorder = new(System.Windows.Media.Color.FromRgb(248, 113, 113));

    public FloatingBarWindow()
    {
        InitializeComponent();

        _settings = _settingsService.Load();
        LocalizationService.Instance.SetLanguage(_settings.Language);
        Topmost = _settings.AlwaysOnTop;

        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        _tracks.CollectionChanged += OnTracksCollectionChanged;
        _captureService.LevelUpdated += OnCaptureLevelUpdated;
        _captureService.ErrorOccurred += OnCaptureError;
        _hotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _uiTimer.Tick += OnUiTimerTick;

        LoadOutputDevices();
        UpdateRecordButtonVisuals();
        UpdateTrackCountBadge();
        InitializeTrayIcon();
        RestoreWindowPosition();
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        _hotkeyService.Attach(this);
        RegisterConfiguredHotkey(showErrorIfFailed: false);
    }

    private void RestoreWindowPosition()
    {
        var workArea = SystemParameters.WorkArea;
        if (_settings.BarLeft.HasValue && _settings.BarTop.HasValue)
        {
            Left = Math.Clamp(_settings.BarLeft.Value, workArea.Left, Math.Max(workArea.Left, workArea.Right - 420));
            Top = Math.Clamp(_settings.BarTop.Value, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - 50));
        }
        else
        {
            Left = workArea.Right - 640;
            Top = workArea.Top + 18;
        }
    }

    private void InitializeTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = CreateTrayIcon(isRecording: false),
            Text = $"SoundSnip — Ready ({_settings.GetHotkeyDisplayString()})",
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFloatingBar);
        _trayIcon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Right)
            {
                Dispatcher.Invoke(ShowCustomTrayMenu);
            }
        };
    }

    private void ShowCustomTrayMenu()
    {
        try { _trayMenu?.Close(); } catch { }

        _trayMenu = new TrayMenuWindow(
            isRecording: _captureService.IsRecording,
            onShowBar: ShowFloatingBar,
            onListAll: OpenRecordingsWindow,
            onSettings: OpenSettingsDialog,
            onToggleRecord: () => _ = ToggleRecordingAsync(),
            onQuit: ExitApplication);

        _trayMenu.ShowAtCursor();
    }

    private static Icon CreateTrayIcon(bool isRecording)
    {
        if (!isRecording)
        {
            try
            {
                var uri = new Uri("pack://application:,,,/Assets/soundsnip.ico");
                var streamInfo = System.Windows.Application.GetResourceStream(uri);
                if (streamInfo != null)
                {
                    using var stream = streamInfo.Stream;
                    return new Icon(stream, new System.Drawing.Size(16, 16));
                }
            }
            catch
            {
                // Fallback to drawn icon below
            }
        }

        using var bmp = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(System.Drawing.Color.Transparent);
            using var bgBrush = new SolidBrush(isRecording
                ? System.Drawing.Color.FromArgb(220, 38, 38)
                : System.Drawing.Color.FromArgb(37, 99, 235));
            g.FillEllipse(bgBrush, 1, 1, 14, 14);
            using var dotBrush = new SolidBrush(System.Drawing.Color.White);
            if (isRecording)
                g.FillRectangle(dotBrush, 5, 5, 6, 6);
            else
                g.FillEllipse(dotBrush, 5, 5, 6, 6);
        }
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    private void UpdateTrayStatus()
    {
        if (_trayIcon == null) return;
        string hotkey = _settings.GetHotkeyDisplayString();
        string text = _captureService.IsRecording
            ? LocalizationService.Instance.F("TrayRecording", hotkey)
            : LocalizationService.Instance.F("TrayReady", hotkey);
        _trayIcon.Text = text.Length > 63 ? text[..63] : text;
        _trayIcon.Icon = CreateTrayIcon(_captureService.IsRecording);
    }

    private void RegisterConfiguredHotkey(bool showErrorIfFailed)
    {
        bool ok = _hotkeyService.Register(_settings.HotkeyModifiers, _settings.HotkeyVirtualKey);
        UpdateRecordButtonVisuals();
        UpdateTrayStatus();

        if (!ok && showErrorIfFailed)
        {
            ModernDialogWindow.Alert(
                IsVisible ? this : null,
                LocalizationService.Instance.F("HotkeyRegisterFailed", _settings.GetHotkeyDisplayString()),
                LocalizationService.Instance.T("HotkeyRegisterTitle"),
                DialogTone.Warning);
        }
    }

    private void LoadOutputDevices()
    {
        var devices = _captureService.GetOutputDevices();
        DeviceCombo.ItemsSource = devices;

        var preferred = devices.FirstOrDefault(d => d.Id == _settings.SelectedDeviceId)
                        ?? devices.FirstOrDefault(d => d.IsDefault)
                        ?? devices.FirstOrDefault();

        DeviceCombo.SelectedItem = preferred;
        if (preferred != null)
        {
            _settings.SelectedDeviceId = preferred.Id;
            DeviceCombo.ToolTip = LocalizationService.Instance.F("DeviceTooltip", preferred.DisplayName);
        }
    }

    private void OnGlobalHotkeyPressed()
    {
        Dispatcher.BeginInvoke(() => _ = ToggleRecordingAsync());
    }

    private async void RecordToggle_Click(object sender, RoutedEventArgs e)
    {
        await ToggleRecordingAsync();
    }

    private async Task ToggleRecordingAsync()
    {
        if (_isTransitioning) return;
        _isTransitioning = true;

        try
        {
            if (!_captureService.IsRecording)
            {
                // Stop preview playback if running so it doesn't bleed into the recording
                _playbackService.Stop();

                var selectedDevice = DeviceCombo.SelectedItem as AudioDeviceItem;
                _captureService.StartRecording(selectedDevice?.Id ?? _settings.SelectedDeviceId);

                DeviceCombo.IsEnabled = false;
                _uiTimer.Start();
                UpdateRecordButtonVisuals();
                UpdateTrayStatus();
            }
            else
            {
                _uiTimer.Stop();
                var track = await _captureService.StopRecordingAsync();

                DeviceCombo.IsEnabled = true;
                _smoothedLevel = 0;
                LevelFill.Width = 0;
                UpdateRecordButtonVisuals();
                UpdateTrayStatus();

                if (track != null)
                {
                    _tracks.Add(track);
                    if (_settings.AutoOpenListAfterStop)
                    {
                        OpenRecordingsWindow();
                        _recordingsWindow?.SelectLatestTrack();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            DeviceCombo.IsEnabled = true;
            _uiTimer.Stop();
            UpdateRecordButtonVisuals();
            UpdateTrayStatus();
            ModernDialogWindow.Alert(
                IsVisible ? this : null,
                $"Audio capture error: {ex.Message}",
                "SoundSnip",
                DialogTone.Error);
        }
        finally
        {
            _isTransitioning = false;
        }
    }

    private void OnCaptureLevelUpdated(float level)
    {
        // Smooth decay for clean visual VU response
        _smoothedLevel = Math.Max(level, _smoothedLevel * 0.72f);
    }

    private void OnCaptureError(string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            ModernDialogWindow.Alert(
                IsVisible ? this : null,
                message,
                "SoundSnip",
                DialogTone.Warning);
        });
    }

    private void OnUiTimerTick(object? sender, EventArgs e)
    {
        if (!_captureService.IsRecording) return;

        var elapsed = _captureService.Elapsed;
        RecBtnText.Text = elapsed.TotalHours >= 1
            ? elapsed.ToString(@"hh\:mm\:ss")
            : elapsed.ToString(@"mm\:ss\.f");

        double levelWidth = Math.Clamp(_smoothedLevel * 42.0, 0, 42.0);
        LevelFill.Width = levelWidth;
        LevelFill.Background = _smoothedLevel > 0.85f
            ? (System.Windows.Media.Brush)FindResource("AccentRedBrush")
            : _smoothedLevel > 0.6f
                ? (System.Windows.Media.Brush)FindResource("AccentAmberBrush")
                : (System.Windows.Media.Brush)FindResource("AccentGreenBrush");

        _smoothedLevel *= 0.82f;
    }

    private void UpdateRecordButtonVisuals()
    {
        string hotkey = _settings.GetHotkeyDisplayString();
        if (_captureService.IsRecording)
        {
            RecordToggleBtn.Background = ActiveRecBg;
            RecordToggleBtn.BorderBrush = ActiveRecBorder;
            RecDot.Visibility = Visibility.Collapsed;
            StopSquare.Visibility = Visibility.Visible;
            RecBtnText.Text = "00:00.0";
            RecordToggleBtn.ToolTip = LocalizationService.Instance.F("StopRecTooltip", hotkey);
        }
        else
        {
            RecordToggleBtn.Background = IdleRecBg;
            RecordToggleBtn.BorderBrush = IdleRecBorder;
            RecDot.Visibility = Visibility.Visible;
            StopSquare.Visibility = Visibility.Collapsed;
            RecBtnText.Text = LocalizationService.Instance.T("Rec");
            RecordToggleBtn.ToolTip = LocalizationService.Instance.F("StartRecTooltip", hotkey);
        }
    }

    private void OnLanguageChanged()
    {
        UpdateRecordButtonVisuals();
        UpdateTrayStatus();
        if (DeviceCombo.SelectedItem is AudioDeviceItem dev)
        {
            DeviceCombo.ToolTip = LocalizationService.Instance.F("DeviceTooltip", dev.DisplayName);
        }
    }

    private void OnTracksCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateTrackCountBadge();
    }

    private void UpdateTrackCountBadge()
    {
        CountText.Text = _tracks.Count.ToString();
    }

    private void DeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is AudioDeviceItem dev)
        {
            _settings.SelectedDeviceId = dev.Id;
            DeviceCombo.ToolTip = LocalizationService.Instance.F("DeviceTooltip", dev.DisplayName);
            _settingsService.Save(_settings);
        }
    }

    private void RefreshDevices_Click(object sender, RoutedEventArgs e)
    {
        if (!_captureService.IsRecording)
            LoadOutputDevices();
    }

    private void ListAll_Click(object sender, RoutedEventArgs e)
    {
        OpenRecordingsWindow();
    }

    private void OpenRecordingsWindow()
    {
        if (_recordingsWindow == null)
        {
            _recordingsWindow = new RecordingsWindow(
                _tracks, _playbackService, _exportService, _settings, _settingsService);
        }

        _recordingsWindow.SyncSettingsToUi();
        if (!_recordingsWindow.IsVisible)
            _recordingsWindow.Show();

        if (_recordingsWindow.WindowState == WindowState.Minimized)
            _recordingsWindow.WindowState = WindowState.Normal;

        _recordingsWindow.Activate();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        OpenSettingsDialog();
    }

    private void OpenSettingsDialog()
    {
        // Temporarily unregister hotkey so user can re-press the same key inside Settings
        _hotkeyService.Unregister();

        var devices = _captureService.GetOutputDevices();
        var formats = _exportService.GetAvailableFormats();

        var dlg = new SettingsWindow(_settings, devices, formats)
        {
            Owner = IsVisible ? this : null
        };

        bool? saved = dlg.ShowDialog();
        if (saved == true)
        {
            Topmost = _settings.AlwaysOnTop;
            LocalizationService.Instance.SetLanguage(_settings.Language);
            LoadOutputDevices();
            _recordingsWindow?.SyncSettingsToUi();
            _settingsService.Save(_settings);
        }

        RegisterConfiguredHotkey(showErrorIfFailed: saved == true);
    }

    private void ShowFloatingBar()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void HideToTray_Click(object sender, RoutedEventArgs e)
    {
        SaveWindowPosition();
        Hide();
    }

    private void Bar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
                SaveWindowPosition();
            }
            catch
            {
                // Ignore if mouse released before DragMove started
            }
        }
    }

    private void SaveWindowPosition()
    {
        _settings.BarLeft = Left;
        _settings.BarTop = Top;
        _settingsService.Save(_settings);
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        ExitApplication();
    }

    private void ExitApplication()
    {
        int unsavedCount = _tracks.Count(t => t.Status != "Saved");
        if (unsavedCount > 0)
        {
            bool confirmed = ModernDialogWindow.Confirm(
                IsVisible ? this : null,
                LocalizationService.Instance.F("ExitUnsavedConfirm", unsavedCount),
                LocalizationService.Instance.T("ExitTitle"),
                DialogTone.Warning,
                destructive: true);
            if (!confirmed) return;
        }

        _isExiting = true;
        SaveWindowPosition();

        _uiTimer.Stop();
        _hotkeyService.Dispose();
        _playbackService.Dispose();
        _captureService.Dispose();

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        if (_recordingsWindow != null)
        {
            _recordingsWindow.AllowClose();
            _recordingsWindow.Close();
        }

        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
