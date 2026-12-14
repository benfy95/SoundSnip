using System.Diagnostics;
using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundSnip.Models;

namespace SoundSnip.Services;

public sealed class AudioCaptureService : IDisposable
{
    private readonly string _tempDir;
    private readonly object _syncLock = new();

    private MMDevice? _activeDevice;
    private WasapiLoopbackCapture? _capture;
    private WasapiOut? _silenceKeepAlive;
    private WaveFileWriter? _writer;
    private string? _currentTempPath;
    private string _currentDeviceName = string.Empty;
    private DateTime _startedAt;
    private readonly Stopwatch _stopwatch = new();
    private TaskCompletionSource<bool>? _stopTcs;
    private int _trackCounter;
    private bool _isRecording;

    public bool IsRecording => _isRecording;
    public TimeSpan Elapsed => _isRecording ? _stopwatch.Elapsed : TimeSpan.Zero;

    public event Action<float>? LevelUpdated;
    public event Action<string>? ErrorOccurred;

    public AudioCaptureService()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "SoundSnip", $"session_{Environment.ProcessId}");
        Directory.CreateDirectory(_tempDir);
    }

    public List<AudioDeviceItem> GetOutputDevices()
    {
        var result = new List<AudioDeviceItem>();
        using var enumerator = new MMDeviceEnumerator();

        string? defaultId = null;
        try
        {
            using var defaultDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            defaultId = defaultDevice.ID;
        }
        catch
        {
            // No default render device
        }

        var endpoints = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        foreach (var device in endpoints)
        {
            using (device)
            {
                result.Add(new AudioDeviceItem
                {
                    Id = device.ID,
                    Name = device.FriendlyName,
                    IsDefault = device.ID == defaultId
                });
            }
        }

        // Put default device first for convenience
        return result.OrderByDescending(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    public void StartRecording(string? deviceId)
    {
        lock (_syncLock)
        {
            if (_isRecording) return;

            using var enumerator = new MMDeviceEnumerator();
            MMDevice? targetDevice = null;

            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                try
                {
                    var candidate = enumerator.GetDevice(deviceId);
                    if (candidate.DataFlow == DataFlow.Render && candidate.State == DeviceState.Active)
                    {
                        targetDevice = candidate;
                    }
                    else
                    {
                        candidate.Dispose();
                    }
                }
                catch
                {
                    // Fallback to default below
                }
            }

            targetDevice ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            _activeDevice = targetDevice;
            _currentDeviceName = targetDevice.FriendlyName;
            _currentTempPath = Path.Combine(_tempDir, $"rec_{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid():N}.wav");
            _startedAt = DateTime.Now;
            _stopTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            _capture = new WasapiLoopbackCapture(_activeDevice);
            _writer = new WaveFileWriter(_currentTempPath, _capture.WaveFormat);

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            // Keep WASAPI audio engine active on this render endpoint with pure silence
            // so recording captures exact timing even during silent gaps without affecting playback.
            try
            {
                var silence = new SilenceProvider(_capture.WaveFormat);
                _silenceKeepAlive = new WasapiOut(_activeDevice, AudioClientShareMode.Shared, false, 100);
                _silenceKeepAlive.Init(silence);
                _silenceKeepAlive.Play();
            }
            catch
            {
                _silenceKeepAlive?.Dispose();
                _silenceKeepAlive = null;
            }

            _stopwatch.Restart();
            _isRecording = true;
            _capture.StartRecording();
        }
    }

    public async Task<RecordingTrack?> StopRecordingAsync()
    {
        WasapiLoopbackCapture? captureToStop;
        TaskCompletionSource<bool>? stopTcs;
        string? tempPath;
        string deviceName;
        DateTime startedAt;

        lock (_syncLock)
        {
            if (!_isRecording) return null;
            _isRecording = false;
            _stopwatch.Stop();
            captureToStop = _capture;
            stopTcs = _stopTcs;
            tempPath = _currentTempPath;
            deviceName = _currentDeviceName;
            startedAt = _startedAt;
        }

        try
        {
            captureToStop?.StopRecording();
            if (stopTcs != null)
            {
                await Task.WhenAny(stopTcs.Task, Task.Delay(3000));
            }
        }
        finally
        {
            CleanupCaptureResources();
            LevelUpdated?.Invoke(0f);
        }

        if (string.IsNullOrWhiteSpace(tempPath) || !File.Exists(tempPath))
            return null;

        try
        {
            var fileInfo = new FileInfo(tempPath);
            if (fileInfo.Length <= 44)
            {
                TryDeleteFile(tempPath);
                return null;
            }

            TimeSpan duration;
            int sampleRate;
            int channels;

            using (var reader = new AudioFileReader(tempPath))
            {
                duration = reader.TotalTime;
                sampleRate = reader.WaveFormat.SampleRate;
                channels = reader.WaveFormat.Channels;
            }

            if (duration.TotalMilliseconds < 50)
            {
                TryDeleteFile(tempPath);
                return null;
            }

            var peaks = await Task.Run(() => WaveformService.ComputePeaks(tempPath, 600));
            int num = Interlocked.Increment(ref _trackCounter);

            return new RecordingTrack
            {
                Name = $"Recording_{num:D2}_{startedAt:HHmmss}",
                TempFilePath = tempPath,
                RecordedAt = startedAt,
                SourceDeviceName = deviceName,
                TotalDuration = duration,
                SampleRate = sampleRate,
                Channels = channels,
                TrimStart = TimeSpan.Zero,
                TrimEnd = duration,
                WaveformPeaks = peaks,
                IsSelectedForSave = true,
                Status = "Unsaved"
            };
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke($"Failed to finalize recording: {ex.Message}");
            return null;
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;

        float peak = 0f;
        lock (_syncLock)
        {
            if (_writer == null) return;
            _writer.Write(e.Buffer, 0, e.BytesRecorded);

            // Compute peak for VU meter (WASAPI loopback is 32-bit IEEE float)
            if (_writer.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat && _writer.WaveFormat.BitsPerSample == 32)
            {
                for (int i = 0; i + 3 < e.BytesRecorded; i += 4)
                {
                    float sample = Math.Abs(BitConverter.ToSingle(e.Buffer, i));
                    if (sample > peak) peak = sample;
                }
            }
            else if (_writer.WaveFormat.BitsPerSample == 16)
            {
                for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
                {
                    float sample = Math.Abs(BitConverter.ToInt16(e.Buffer, i) / 32768f);
                    if (sample > peak) peak = sample;
                }
            }
        }

        LevelUpdated?.Invoke(Math.Clamp(peak, 0f, 1f));
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_syncLock)
        {
            try
            {
                _writer?.Flush();
                _writer?.Dispose();
            }
            catch
            {
                // Ignore writer disposal errors
            }
            finally
            {
                _writer = null;
            }
        }

        if (e.Exception != null)
        {
            ErrorOccurred?.Invoke($"Recording stopped with error: {e.Exception.Message}");
        }

        _stopTcs?.TrySetResult(true);
    }

    private void CleanupCaptureResources()
    {
        lock (_syncLock)
        {
            try { _silenceKeepAlive?.Stop(); } catch { }
            try { _silenceKeepAlive?.Dispose(); } catch { }
            _silenceKeepAlive = null;

            if (_capture != null)
            {
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                try { _capture.Dispose(); } catch { }
                _capture = null;
            }

            try { _writer?.Dispose(); } catch { }
            _writer = null;

            try { _activeDevice?.Dispose(); } catch { }
            _activeDevice = null;
        }
    }

    public static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    public void CleanupTempDirectory()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    public void Dispose()
    {
        if (_isRecording)
        {
            try { _capture?.StopRecording(); } catch { }
            _isRecording = false;
        }
        CleanupCaptureResources();
        CleanupTempDirectory();
    }
}
