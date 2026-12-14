using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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

        InitializeExportControls();
        RefreshSummaryState();
    }

    private void OnLanguageChanged()
    {
        RefreshSummaryState();
        if (_selectedTrack == null)
            SelectedTrackTitle.Text = LocalizationService.Instance.T("NoTrackSelected");
        UpdateReadyFooterText();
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

        UpdateTrimReadouts();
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
        // UI triggers bound to RecordingTrack.IsPlaying update automatically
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
            if (_playback.CurrentTrack == track)
                _playback.Stop();

            _tracks.Remove(track);
            AudioCaptureService.TryDeleteFile(track.TempFilePath);
            RefreshSummaryState();
        }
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
        var confirm = System.Windows.MessageBox.Show(
            LocalizationService.Instance.F("ClearAllConfirm", _tracks.Count),
            LocalizationService.Instance.T("ClearAllTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        _playback.Stop();
        var toDelete = _tracks.ToList();
        _tracks.Clear();
        foreach (var t in toDelete)
            AudioCaptureService.TryDeleteFile(t.TempFilePath);

        RefreshSummaryState();
    }

    private void TrimStartMinus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimStart -= TimeSpan.FromMilliseconds(100);
    }

    private void TrimStartPlus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimStart += TimeSpan.FromMilliseconds(100);
    }

    private void TrimEndMinus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimEnd -= TimeSpan.FromMilliseconds(100);
    }

    private void TrimEndPlus_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _selectedTrack.TrimEnd += TimeSpan.FromMilliseconds(100);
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
        _playback.Play(_selectedTrack, trimmedOnly: true, startFrom: startFrom);
    }

    private void PlayFull_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedTrack == null) return;
        _playback.Play(_selectedTrack, trimmedOnly: false, startFrom: TimeSpan.Zero);
    }

    private void PauseResume_Click(object sender, RoutedEventArgs e)
    {
        _playback.PauseOrResume();
    }

    private void StopPlayback_Click(object sender, RoutedEventArgs e)
    {
        _playback.Stop();
        if (_selectedTrack != null)
        {
            WaveformControl.PlayheadPosition = _selectedTrack.TrimStart;
            PlayheadText.Text = RecordingTrack.FormatDuration(_selectedTrack.TrimStart);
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
            System.Windows.MessageBox.Show($"Could not open folder: {ex.Message}", "SoundSnip", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            System.Windows.MessageBox.Show($"Export failed: {ex.Message}", "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
            System.Windows.MessageBox.Show(
                $"Some tracks failed to save:\n\n{string.Join("\n", errors)}",
                "Save All Completed with Errors",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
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
