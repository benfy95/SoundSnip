using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SoundSnip.Models;
using SoundSnip.Services;

namespace SoundSnip.Views;

public partial class RecordingsWindow : Window
{
    private readonly ObservableCollection<RecordingTrack> _tracks;
    private readonly AudioPlaybackService _playback;
    private readonly AudioExportService _exporter;
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;

    private RecordingTrack? _selectedTrack;
    private bool _allowClose;
    private bool _suppressGainSelection;
    private bool _suppressStepSelection;
    private double _trimStepSeconds = 0.1;

    public RecordingsWindow(
        ObservableCollection<RecordingTrack> tracks,
        AudioPlaybackService playback,
        AudioExportService exporter,
        AppSettings settings,
        SettingsService settingsService)
    {
        InitializeComponent();
        WindowThemeHelper.ApplyDarkTitleBar(this);

        _tracks = tracks;
        _playback = playback;
        _exporter = exporter;
        _settings = settings;
        _settingsService = settingsService;

        TracksListView.ItemsSource = _tracks;
        _tracks.CollectionChanged += OnTracksCollectionChanged;

        _playback.PositionChanged += OnPlaybackPositionChanged;
        _playback.PlaybackStateChanged += OnPlaybackStateChanged;

        WaveformControl.SeekRequested += OnWaveformSeekRequested;
        WaveformControl.TrimChanged += OnWaveformTrimChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;

        GainCombo.SelectedIndex = 0;
        InitializeTrimStepControl();
        InitializeExportControls();
        RefreshSummaryState();
        UpdateTransportButtonLabels();
    }

    private void OnLanguageChanged()
    {
        RefreshSummaryState();
        if (_selectedTrack == null)
            SelectedTrackTitle.Text = LocalizationService.Instance.T("NoTrackSelected");
        UpdateReadyFooterText();
        UpdateTransportButtonLabels();
    }

    private void UpdateReadyFooterText()
    {
        StatusFooterText.Text = _exporter.HasFfmpeg
            ? LocalizationService.Instance.T("StatusReadyFfmpeg")
            : LocalizationService.Instance.T("StatusReadyNative");
    }

    public void AllowClose() => _allowClose = true;

    public void SelectLatestTrack()
    {
        if (_tracks.Count > 0)
        {
            TracksListView.SelectedItem = _tracks[^1];
            TracksListView.ScrollIntoView(_tracks[^1]);
        }
    }

    public void SyncSettingsToUi()
    {
        SaveFolderBox.Text = _settings.OutputDirectory;
        if (ExportFormatCombo.ItemsSource is List<ExportFormatOption> formats)
        {
            var match = formats.FirstOrDefault(f => f.Format == _settings.DefaultFormat);
            if (match != null) ExportFormatCombo.SelectedItem = match;
        }
        foreach (ComboBoxItem item in ExportBitrateCombo.Items)
        {
            if (int.TryParse(item.Tag?.ToString(), out int kbps) && kbps == _settings.ExportBitrateKbps)
            {
                ExportBitrateCombo.SelectedItem = item;
                break;
            }
        }
    }

    private void InitializeExportControls()
    {
        var formats = _exporter.GetAvailableFormats();
        ExportFormatCombo.ItemsSource = formats;
        ExportFormatCombo.SelectedItem = formats.FirstOrDefault(f => f.Format == _settings.DefaultFormat) ?? formats.FirstOrDefault();

        foreach (ComboBoxItem item in ExportBitrateCombo.Items)
        {
            if (int.TryParse(item.Tag?.ToString(), out int kbps) && kbps == _settings.ExportBitrateKbps)
            {
                ExportBitrateCombo.SelectedItem = item;
                break;
            }
        }
        if (ExportBitrateCombo.SelectedIndex < 0)
            ExportBitrateCombo.SelectedIndex = 1;

        SaveFolderBox.Text = _settings.OutputDirectory;
        UpdateReadyFooterText();
    }

    private void OnTracksCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefreshSummaryState();
        if (_tracks.Count > 0 && TracksListView.SelectedItem == null)
        {
            TracksListView.SelectedItem = _tracks[^1];
        }
    }

    private void RefreshSummaryState()
    {
        int total = _tracks.Count;
        int checkedCount = _tracks.Count(t => t.IsSelectedForSave);

        TrackCountBadge.Text = $"({total})";
        EmptyStateText.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        SaveAllBtn.Content = LocalizationService.Instance.F("SaveAllCount", checkedCount);
        SaveAllBtn.IsEnabled = checkedCount > 0;
    }

    private void TracksListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_selectedTrack != null)
        {
            _selectedTrack.PropertyChanged -= OnSelectedTrackPropertyChanged;
        }

        _selectedTrack = TracksListView.SelectedItem as RecordingTrack;

        if (_selectedTrack == null)
        {
            EditorPanel.IsEnabled = false;
            SelectedTrackTitle.Text = LocalizationService.Instance.T("NoTrackSelected");
            WaveformControl.Peaks = null;
            WaveformControl.TotalDuration = TimeSpan.Zero;
            WaveformControl.TrimStart = TimeSpan.Zero;
            WaveformControl.TrimEnd = TimeSpan.Zero;
            WaveformControl.PlayheadPosition = TimeSpan.Zero;
            TrimStartText.Text = "00:00.0";
            TrimEndText.Text = "00:00.0";
            SelectionLengthText.Text = "00:00.0";
            PlayheadText.Text = "00:00.0";
            SyncGainCombo(0);
            UpdateTransportButtonLabels();
            return;
        }

        _selectedTrack.PropertyChanged += OnSelectedTrackPropertyChanged;
        EditorPanel.IsEnabled = true;
        SelectedTrackTitle.Text = _selectedTrack.Name;

        WaveformControl.Peaks = _selectedTrack.WaveformPeaks;
        WaveformControl.TotalDuration = _selectedTrack.TotalDuration;
        WaveformControl.TrimStart = _selectedTrack.TrimStart;
        WaveformControl.TrimEnd = _selectedTrack.TrimEnd;
        WaveformControl.PlayheadPosition = _playback.CurrentTrack == _selectedTrack
            ? _playback.CurrentPosition
            : _selectedTrack.TrimStart;

        SyncGainCombo(_selectedTrack.GainDb);
        UpdateTrimReadouts();
        UpdateTransportButtonLabels();
    }

    private void SyncGainCombo(double gainDb)
    {
        _suppressGainSelection = true;
        try
        {
            ComboBoxItem? match = null;
            foreach (ComboBoxItem item in GainCombo.Items)
            {
                if (double.TryParse(item.Tag?.ToString(), out double val) && Math.Abs(val - gainDb) < 0.1)
                {
                    match = item;
                    break;
                }
            }
            GainCombo.SelectedItem = match ?? GainCombo.Items[0];
        }
        finally
        {
            _suppressGainSelection = false;
        }
    }

    private void GainCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressGainSelection || _selectedTrack == null) return;
        if (GainCombo.SelectedItem is ComboBoxItem item && double.TryParse(item.Tag?.ToString(), out double db))
        {
            _selectedTrack.GainDb = db;
            if (_playback.CurrentTrack == _selectedTrack)
            {
                _playback.UpdateActiveGain(db);
            }
        }
    }

    private void OnSelectedTrackPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_selectedTrack == null) return;
        if (e.PropertyName == nameof(RecordingTrack.Name))
        {
            SelectedTrackTitle.Text = _selectedTrack.Name;
        }
        else if (e.PropertyName is nameof(RecordingTrack.TrimStart) or nameof(RecordingTrack.TrimEnd))
        {
            WaveformControl.TrimStart = _selectedTrack.TrimStart;
            WaveformControl.TrimEnd = _selectedTrack.TrimEnd;
            UpdateTrimReadouts();
        }
    }

    private void UpdateTrimReadouts()
    {
        if (_selectedTrack == null) return;
        TrimStartText.Text = RecordingTrack.FormatDuration(_selectedTrack.TrimStart);
        TrimEndText.Text = RecordingTrack.FormatDuration(_selectedTrack.TrimEnd);
        SelectionLengthText.Text = RecordingTrack.FormatDuration(_selectedTrack.TrimmedDuration);
        PlayheadText.Text = RecordingTrack.FormatDuration(WaveformControl.PlayheadPosition);
    }

    private void OnWaveformTrimChanged(TimeSpan start, TimeSpan end)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimStart = start;
        _selectedTrack.TrimEnd = end;
        UpdateTrimReadouts();
    }

    private void OnWaveformSeekRequested(TimeSpan position)
    {
        if (_selectedTrack == null) return;
        PlayheadText.Text = RecordingTrack.FormatDuration(position);

        if (_playback.CurrentTrack == _selectedTrack && (_playback.IsPlaying || _playback.IsPaused))
        {
            _playback.Seek(position);
        }
    }

    private void OnPlaybackPositionChanged(TimeSpan pos)
    {
        if (_selectedTrack != null && _playback.CurrentTrack == _selectedTrack)
        {
            WaveformControl.PlayheadPosition = pos;
            PlayheadText.Text = RecordingTrack.FormatDuration(pos);
        }
    }

    private void OnPlaybackStateChanged()
    {
        UpdateTransportButtonLabels();
    }

    private static readonly System.Windows.Media.Geometry PlayIconGeometry =
        System.Windows.Media.Geometry.Parse("M 0,0 L 8,5 L 0,10 Z");
    private static readonly System.Windows.Media.Geometry PauseIconGeometry =
        System.Windows.Media.Geometry.Parse("M 0,0 H 2.8 V 10 H 0 Z M 5.2,0 H 8 V 10 H 5.2 Z");

    private void UpdateTransportButtonLabels()
    {
        var loc = LocalizationService.Instance;
        bool playingThis = _selectedTrack != null && _playback.CurrentTrack == _selectedTrack && _playback.IsPlaying;
        bool playingSel = playingThis && _playback.IsSelectionMode;
        bool playingFull = playingThis && !_playback.IsSelectionMode;

        PlayTrimmedIcon.Data = playingSel ? PauseIconGeometry : PlayIconGeometry;
        PlayTrimmedLabel.Text = playingSel ? loc.T("PauseSelection") : loc.T("PlaySelection");

        PlayFullIcon.Data = playingFull ? PauseIconGeometry : PlayIconGeometry;
        PlayFullLabel.Text = playingFull ? loc.T("PauseFull") : loc.T("PlayFull");
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Do not hijack keys while user is typing in a TextBox (track rename or folder path)
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox)
            return;

        var mods = Keyboard.Modifiers;
        bool ctrl = mods.HasFlag(ModifierKeys.Control);
        bool shift = mods.HasFlag(ModifierKeys.Shift);
        bool alt = mods.HasFlag(ModifierKeys.Alt);

        if (alt) return;

        if (ctrl && shift && e.Key == Key.S)
        {
            SaveAll_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && !shift && e.Key == Key.S)
        {
            SaveSingleTrack_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && !shift && e.Key == Key.O)
        {
            OpenSaveFolder_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && shift && e.Key == Key.A)
        {
            SelectNone_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && !shift && e.Key == Key.A)
        {
            SelectAll_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }
        if (ctrl && !shift && e.Key == Key.Space)
        {
            PlayFull_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (ctrl || shift) return;

        switch (e.Key)
        {
            case Key.Space:
                PlayTrimmed_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.A:
                SetStartToPlayhead_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.D:
                SetEndToPlayhead_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.S:
                StopPlayback_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.R:
                ResetTrim_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Left:
                NudgePlayhead(-_trimStepSeconds);
                e.Handled = true;
                break;
            case Key.Right:
                NudgePlayhead(_trimStepSeconds);
                e.Handled = true;
                break;
            case Key.Delete:
                if (_selectedTrack != null)
                {
                    DeleteTrackWithConfirm(_selectedTrack);
                    e.Handled = true;
                }
                break;
        }
    }

    private void NudgePlayhead(double deltaSeconds)
    {
        if (_selectedTrack == null) return;
        double nextSec = Math.Clamp(
            WaveformControl.PlayheadPosition.TotalSeconds + deltaSeconds,
            0,
            _selectedTrack.TotalDuration.TotalSeconds);
        var nextPos = TimeSpan.FromSeconds(nextSec);

        WaveformControl.PlayheadPosition = nextPos;
        PlayheadText.Text = RecordingTrack.FormatDuration(nextPos);

        if (_playback.CurrentTrack == _selectedTrack && (_playback.IsPlaying || _playback.IsPaused))
        {
            _playback.Seek(nextPos);
        }
    }

    private void TrackNameBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Escape)
        {
            Keyboard.ClearFocus();
            TracksListView.Focus();
            e.Handled = true;
        }
    }

    private void RowPlayToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is RecordingTrack track)
        {
            TracksListView.SelectedItem = track;
            if (track.IsPlaying)
            {
                _playback.Stop();
            }
            else
            {
                _playback.Play(track, trimmedOnly: true);
            }
        }
    }

    private void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is RecordingTrack track)
        {
            DeleteTrackWithConfirm(track);
        }
    }

    private void DeleteTrackWithConfirm(RecordingTrack track)
    {
        if (_settings.ConfirmDeleteTrack)
        {
            bool confirmed = ModernDialogWindow.Confirm(
                this,
                LocalizationService.Instance.F("DeleteTrackConfirm", track.Name),
                LocalizationService.Instance.T("DeleteTrackTitle"),
                DialogTone.Warning,
                destructive: true);

            if (!confirmed) return;
        }

        int idx = _tracks.IndexOf(track);
        if (_playback.CurrentTrack == track)
            _playback.Stop();

        _tracks.Remove(track);
        AudioCaptureService.TryDeleteFile(track.TempFilePath);

        if (_tracks.Count > 0 && TracksListView.SelectedItem == null)
        {
            TracksListView.SelectedIndex = Math.Clamp(idx, 0, _tracks.Count - 1);
        }

        RefreshSummaryState();
    }

    private void TrackCheckbox_Click(object sender, RoutedEventArgs e)
    {
        RefreshSummaryState();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tracks) t.IsSelectedForSave = true;
        RefreshSummaryState();
    }

    private void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tracks) t.IsSelectedForSave = false;
        RefreshSummaryState();
    }

    private void ClearAll_Click(object sender, RoutedEventArgs e)
    {
        if (_tracks.Count == 0) return;

        bool confirmed = ModernDialogWindow.Confirm(
            this,
            LocalizationService.Instance.F("ClearAllConfirm", _tracks.Count),
            LocalizationService.Instance.T("ClearAllTitle"),
            DialogTone.Warning,
            destructive: true);

        if (!confirmed) return;

        _playback.Stop();
        var toDelete = _tracks.ToList();
        _tracks.Clear();
        foreach (var t in toDelete)
            AudioCaptureService.TryDeleteFile(t.TempFilePath);

        RefreshSummaryState();
    }

    private void InitializeTrimStepControl()
    {
        _suppressStepSelection = true;
        try
        {
            double target = _settings.TrimStepSeconds > 0 ? _settings.TrimStepSeconds : 0.1;
            ComboBoxItem? match = null;
            foreach (ComboBoxItem item in TrimStepCombo.Items)
            {
                if (double.TryParse(item.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double val)
                    && Math.Abs(val - target) < 0.001)
                {
                    match = item;
                    break;
                }
            }
            TrimStepCombo.SelectedItem = match ?? TrimStepCombo.Items[1];
            _trimStepSeconds = target;
            UpdateTrimStepButtonLabels();
        }
        finally
        {
            _suppressStepSelection = false;
        }
    }

    private void TrimStepCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressStepSelection) return;
        if (TrimStepCombo.SelectedItem is ComboBoxItem item &&
            double.TryParse(item.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double val) &&
            val > 0)
        {
            _trimStepSeconds = val;
            _settings.TrimStepSeconds = val;
            _settingsService.Save(_settings);
            UpdateTrimStepButtonLabels();
        }
    }

    private void UpdateTrimStepButtonLabels()
    {
        string label = _trimStepSeconds >= 1
            ? $"{_trimStepSeconds:0.##}s"
            : $"{_trimStepSeconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}s";

        TrimStartMinusBtn.Content = $"-{label}";
        TrimStartPlusBtn.Content = $"+{label}";
        TrimEndMinusBtn.Content = $"-{label}";
        TrimEndPlusBtn.Content = $"+{label}";
    }

    private void TrimStartMinus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimStart -= TimeSpan.FromSeconds(_trimStepSeconds);
    }

    private void TrimStartPlus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimStart += TimeSpan.FromSeconds(_trimStepSeconds);
    }

    private void TrimEndMinus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimEnd -= TimeSpan.FromSeconds(_trimStepSeconds);
    }

    private void TrimEndPlus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimEnd += TimeSpan.FromSeconds(_trimStepSeconds);
    }

    private void SetStartToPlayhead_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimStart = WaveformControl.PlayheadPosition;
    }

    private void SetEndToPlayhead_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimEnd = WaveformControl.PlayheadPosition;
    }

    private void ResetTrim_Click(object sender, RoutedEventArgs e)
    {
        _selectedTrack?.ResetTrim();
    }

    private void PlayTrimmed_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        TimeSpan? startFrom = WaveformControl.PlayheadPosition >= _selectedTrack.TrimStart &&
                              WaveformControl.PlayheadPosition < _selectedTrack.TrimEnd - TimeSpan.FromMilliseconds(100)
            ? WaveformControl.PlayheadPosition
            : _selectedTrack.TrimStart;
        _playback.TogglePlayPause(_selectedTrack, trimmedOnly: true, startFrom: startFrom);
    }

    private void PlayFull_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        TimeSpan? startFrom = WaveformControl.PlayheadPosition < _selectedTrack.TotalDuration - TimeSpan.FromMilliseconds(100)
            ? WaveformControl.PlayheadPosition
            : TimeSpan.Zero;
        _playback.TogglePlayPause(_selectedTrack, trimmedOnly: false, startFrom: startFrom);
    }

    private void StopPlayback_Click(object sender, RoutedEventArgs e)
    {
        _playback.Stop();
        if (_selectedTrack != null)
        {
            WaveformControl.PlayheadPosition = TimeSpan.Zero;
            PlayheadText.Text = RecordingTrack.FormatDuration(TimeSpan.Zero);
        }
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_playback != null)
            _playback.Volume = (float)e.NewValue;
    }

    private void ExportFormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExportFormatCombo.SelectedItem is ExportFormatOption fmt)
        {
            bool isLossless = fmt.Format is ExportFormat.Wav or ExportFormat.Flac;
            ExportBitrateCombo.IsEnabled = !isLossless;
            _settings.DefaultFormat = fmt.Format;
            _settingsService.Save(_settings);
        }
    }

    private int GetSelectedBitrate()
    {
        if (ExportBitrateCombo.SelectedItem is ComboBoxItem item && int.TryParse(item.Tag?.ToString(), out int kbps))
            return kbps;
        return 192;
    }

    private ExportFormat GetSelectedFormat()
    {
        if (ExportFormatCombo.SelectedItem is ExportFormatOption fmt)
            return fmt.Format;
        return ExportFormat.Wav;
    }

    private void BrowseSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = LocalizationService.Instance.T("SelectOutputFolderDesc"),
            SelectedPath = SaveFolderBox.Text,
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            SaveFolderBox.Text = dialog.SelectedPath;
            _settings.OutputDirectory = dialog.SelectedPath;
            _settingsService.Save(_settings);
        }
    }

    private void OpenSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = SaveFolderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder)) return;
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ModernDialogWindow.Alert(this, $"Could not open folder: {ex.Message}", "SoundSnip", DialogTone.Warning);
        }
    }

    private async void SaveSingleTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;

        var format = GetSelectedFormat();
        string ext = AudioExportService.GetExtension(format);
        string safeName = AudioExportService.SanitizeFileName(_selectedTrack.Name);

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationService.Instance.T("SaveSingleDialogTitle"),
            FileName = safeName + ext,
            DefaultExt = ext,
            InitialDirectory = Directory.Exists(SaveFolderBox.Text) ? SaveFolderBox.Text : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Filter = $"{format.ToString().ToUpperInvariant()} Audio (*{ext})|*{ext}|All Files (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            SaveAllBtn.IsEnabled = false;
            StatusFooterText.Text = LocalizationService.Instance.F("StatusExporting", _selectedTrack.Name);
            ExportProgressBar.IsIndeterminate = true;
            ExportProgressBar.Visibility = Visibility.Visible;

            string dir = Path.GetDirectoryName(dialog.FileName) ?? SaveFolderBox.Text;
            await _exporter.ExportTrackAsync(_selectedTrack, dir, format, GetSelectedBitrate(), dialog.FileName);
            _selectedTrack.Status = "Saved";
            StatusFooterText.Text = LocalizationService.Instance.F("StatusSavedFile", dialog.FileName);
        }
        catch (Exception ex)
        {
            ModernDialogWindow.Alert(this, $"Export failed: {ex.Message}", "SoundSnip", DialogTone.Error);
            StatusFooterText.Text = LocalizationService.Instance.T("StatusExportFailed");
        }
        finally
        {
            ExportProgressBar.IsIndeterminate = false;
            ExportProgressBar.Visibility = Visibility.Collapsed;
            RefreshSummaryState();
        }
    }

    private async void SaveAll_Click(object sender, RoutedEventArgs e)
    {
        var selectedTracks = _tracks.Where(t => t.IsSelectedForSave).ToList();
        if (selectedTracks.Count == 0) return;

        string outputDir = SaveFolderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            outputDir = _settings.OutputDirectory;
            SaveFolderBox.Text = outputDir;
        }

        _settings.OutputDirectory = outputDir;
        _settings.ExportBitrateKbps = GetSelectedBitrate();
        _settings.DefaultFormat = GetSelectedFormat();
        _settingsService.Save(_settings);

        var format = GetSelectedFormat();
        int bitrate = GetSelectedBitrate();

        SaveAllBtn.IsEnabled = false;
        ExportProgressBar.Visibility = Visibility.Visible;
        ExportProgressBar.Minimum = 0;
        ExportProgressBar.Maximum = selectedTracks.Count;
        ExportProgressBar.Value = 0;

        int savedCount = 0;
        var errors = new List<string>();

        for (int i = 0; i < selectedTracks.Count; i++)
        {
            var track = selectedTracks[i];
            StatusFooterText.Text = LocalizationService.Instance.F("StatusSavingProgress", i + 1, selectedTracks.Count, track.Name);
            try
            {
                await _exporter.ExportTrackAsync(track, outputDir, format, bitrate);
                track.Status = "Saved";
                savedCount++;
            }
            catch (Exception ex)
            {
                errors.Add($"{track.Name}: {ex.Message}");
            }
            ExportProgressBar.Value = i + 1;
        }

        ExportProgressBar.Visibility = Visibility.Collapsed;
        RefreshSummaryState();

        if (errors.Count == 0)
        {
            StatusFooterText.Text = LocalizationService.Instance.F("StatusSavedAll", savedCount, format.ToString().ToUpperInvariant(), outputDir);
        }
        else
        {
            StatusFooterText.Text = LocalizationService.Instance.F("StatusSavedPartial", savedCount, selectedTracks.Count, errors.Count);
            ModernDialogWindow.Alert(
                this,
                $"Some tracks failed to save:\n\n{string.Join("\n", errors)}",
                "SoundSnip",
                DialogTone.Warning);
        }
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _playback.Stop();
            Hide();
        }
    }
}
