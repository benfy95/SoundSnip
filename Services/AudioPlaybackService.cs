using System.Windows.Threading;
using NAudio.Wave;
using SoundSnip.Models;

namespace SoundSnip.Services;

public sealed class AudioPlaybackService : IDisposable
{
    private readonly DispatcherTimer _positionTimer;
    private WaveOutEvent? _outputDevice;
    private AudioFileReader? _audioFile;
    private GainSampleProvider? _gainProvider;
    private RecordingTrack? _currentTrack;
    private TimeSpan _endBoundary;
    private float _volume = 0.9f;
    private bool _isSelectionMode;

    public RecordingTrack? CurrentTrack => _currentTrack;
    public bool IsPlaying => _outputDevice?.PlaybackState == PlaybackState.Playing;
    public bool IsPaused => _outputDevice?.PlaybackState == PlaybackState.Paused;
    public bool IsSelectionMode => _isSelectionMode;
    public TimeSpan CurrentPosition => _audioFile?.CurrentTime ?? TimeSpan.Zero;

    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_audioFile != null)
                _audioFile.Volume = _volume;
        }
    }

    public event Action<TimeSpan>? PositionChanged;
    public event Action? PlaybackStateChanged;

    public AudioPlaybackService()
    {
        _positionTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _positionTimer.Tick += OnPositionTick;
    }

    public void UpdateActiveGain(double gainDb)
    {
        if (_gainProvider != null)
            _gainProvider.GainDb = gainDb;
    }

    public void TogglePlayPause(RecordingTrack track, bool trimmedOnly, TimeSpan? startFrom = null)
    {
        // If the same track & same mode is already loaded: toggle Pause / Resume
        if (_currentTrack == track && _isSelectionMode == trimmedOnly && _outputDevice != null)
        {
            if (_outputDevice.PlaybackState == PlaybackState.Playing)
            {
                _outputDevice.Pause();
                _currentTrack.IsPlaying = false;
                _positionTimer.Stop();
                PlaybackStateChanged?.Invoke();
                return;
            }
            if (_outputDevice.PlaybackState == PlaybackState.Paused)
            {
                // Update end boundary in case trim handles moved while paused
                _endBoundary = trimmedOnly ? track.TrimEnd : track.TotalDuration;
                if (_gainProvider != null)
                    _gainProvider.GainDb = track.GainDb;

                _outputDevice.Play();
                _currentTrack.IsPlaying = true;
                _positionTimer.Start();
                PlaybackStateChanged?.Invoke();
                return;
            }
        }

        Play(track, trimmedOnly, startFrom);
    }

    public void Play(RecordingTrack track, bool trimmedOnly = true, TimeSpan? startFrom = null)
    {
        if (string.IsNullOrWhiteSpace(track.TempFilePath) || !System.IO.File.Exists(track.TempFilePath))
            return;

        Stop();

        _currentTrack = track;
        _isSelectionMode = trimmedOnly;
        _audioFile = new AudioFileReader(track.TempFilePath)
        {
            Volume = _volume
        };

        TimeSpan start = startFrom ?? (trimmedOnly ? track.TrimStart : TimeSpan.Zero);
        _endBoundary = trimmedOnly ? track.TrimEnd : track.TotalDuration;

        if (start >= _endBoundary)
            start = trimmedOnly ? track.TrimStart : TimeSpan.Zero;

        _audioFile.CurrentTime = start;

        _gainProvider = new GainSampleProvider(_audioFile, track.GainDb);

        _outputDevice = new WaveOutEvent { DesiredLatency = 80 };
        _outputDevice.PlaybackStopped += OnPlaybackStopped;
        _outputDevice.Init(_gainProvider);
        _outputDevice.Play();

        track.IsPlaying = true;
        _positionTimer.Start();
        PositionChanged?.Invoke(start);
        PlaybackStateChanged?.Invoke();
    }

    public void Seek(TimeSpan position)
    {
        if (_audioFile == null || _currentTrack == null) return;
        var clamped = TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds, 0, _currentTrack.TotalDuration.TotalSeconds));
        _audioFile.CurrentTime = clamped;
        PositionChanged?.Invoke(clamped);
    }

    public void Stop()
    {
        _positionTimer.Stop();

        if (_currentTrack != null)
        {
            _currentTrack.IsPlaying = false;
        }

        if (_outputDevice != null)
        {
            _outputDevice.PlaybackStopped -= OnPlaybackStopped;
            try { _outputDevice.Stop(); } catch { }
            try { _outputDevice.Dispose(); } catch { }
            _outputDevice = null;
        }

        _gainProvider = null;

        if (_audioFile != null)
        {
            try { _audioFile.Dispose(); } catch { }
            _audioFile = null;
        }

        _currentTrack = null;
        PlaybackStateChanged?.Invoke();
    }

    private void OnPositionTick(object? sender, EventArgs e)
    {
        if (_audioFile == null || _outputDevice == null) return;

        var pos = _audioFile.CurrentTime;
        PositionChanged?.Invoke(pos);

        if (pos >= _endBoundary)
        {
            Stop();
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        _positionTimer.Dispatcher.BeginInvoke(() =>
        {
            if (_outputDevice != null && _outputDevice.PlaybackState == PlaybackState.Stopped)
            {
                Stop();
            }
        });
    }

    public void Dispose()
    {
        Stop();
    }
}
