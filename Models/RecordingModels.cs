using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SoundSnip.Models;

public class AudioDeviceItem
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }

    public string DisplayName => IsDefault ? $"{Name} (Default)" : Name;

    public override string ToString() => DisplayName;
}

public enum ExportFormat
{
    Wav,
    M4a,
    Mp3,
    Flac,
    Ogg,
    Wma
}

public class ExportFormatOption
{
    public ExportFormat Format { get; init; }
    public string Label { get; init; } = string.Empty;
    public string Extension { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public bool RequiresFfmpeg { get; init; }

    public override string ToString() => Label;
}

public class RecordingTrack : INotifyPropertyChanged
{
    private string _name = string.Empty;
    private TimeSpan _trimStart;
    private TimeSpan _trimEnd;
    private bool _isSelectedForSave = true;
    private bool _isPlaying;
    private string _status = "Unsaved";
    private double _gainDb;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string TempFilePath { get; init; } = string.Empty;
    public DateTime RecordedAt { get; init; } = DateTime.Now;
    public string SourceDeviceName { get; init; } = string.Empty;
    public TimeSpan TotalDuration { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public float[] WaveformPeaks { get; set; } = Array.Empty<float>();

    public string Name
    {
        get => _name;
        set
        {
            if (_name != value)
            {
                _name = value;
                OnPropertyChanged();
            }
        }
    }

    public TimeSpan TrimStart
    {
        get => _trimStart;
        set
        {
            var clamped = TimeSpan.FromSeconds(Math.Clamp(value.TotalSeconds, 0, Math.Max(0, _trimEnd.TotalSeconds - 0.05)));
            if (_trimStart != clamped)
            {
                _trimStart = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TrimmedDuration));
                OnPropertyChanged(nameof(TrimmedDurationText));
                OnPropertyChanged(nameof(IsTrimmed));
            }
        }
    }

    public TimeSpan TrimEnd
    {
        get => _trimEnd;
        set
        {
            var clamped = TimeSpan.FromSeconds(Math.Clamp(value.TotalSeconds, Math.Min(TotalDuration.TotalSeconds, _trimStart.TotalSeconds + 0.05), TotalDuration.TotalSeconds));
            if (_trimEnd != clamped)
            {
                _trimEnd = clamped;
                OnPropertyChanged();
                OnPropertyChanged(nameof(TrimmedDuration));
                OnPropertyChanged(nameof(TrimmedDurationText));
                OnPropertyChanged(nameof(IsTrimmed));
            }
        }
    }

    public TimeSpan TrimmedDuration => TrimEnd > TrimStart ? TrimEnd - TrimStart : TimeSpan.Zero;

    public string TotalDurationText => FormatDuration(TotalDuration);
    public string TrimmedDurationText => FormatDuration(TrimmedDuration);
    public string RecordedAtText => RecordedAt.ToString("HH:mm:ss");

    public bool IsTrimmed => TrimStart > TimeSpan.FromMilliseconds(10) || (TotalDuration - TrimEnd) > TimeSpan.FromMilliseconds(10);

    public bool IsSelectedForSave
    {
        get => _isSelectedForSave;
        set
        {
            if (_isSelectedForSave != value)
            {
                _isSelectedForSave = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (_isPlaying != value)
            {
                _isPlaying = value;
                OnPropertyChanged();
            }
        }
    }

    public string Status
    {
        get => _status;
        set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged();
            }
        }
    }

    public double GainDb
    {
        get => _gainDb;
        set
        {
            double clamped = Math.Clamp(value, 0, 24);
            if (Math.Abs(_gainDb - clamped) > 0.01)
            {
                _gainDb = clamped;
                OnPropertyChanged();
            }
        }
    }

    public void ResetTrim()
    {
        _trimStart = TimeSpan.Zero;
        _trimEnd = TotalDuration;
        OnPropertyChanged(nameof(TrimStart));
        OnPropertyChanged(nameof(TrimEnd));
        OnPropertyChanged(nameof(TrimmedDuration));
        OnPropertyChanged(nameof(TrimmedDurationText));
        OnPropertyChanged(nameof(IsTrimmed));
    }

    public static string FormatDuration(TimeSpan ts)
    {
        if (ts.TotalHours >= 1)
            return ts.ToString(@"hh\:mm\:ss\.f");
        return ts.ToString(@"mm\:ss\.f");
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
