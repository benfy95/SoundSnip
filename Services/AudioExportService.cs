using System.Diagnostics;
using System.IO;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SoundSnip.Models;

namespace SoundSnip.Services;

public class AudioExportService
{
    private static bool _mfInitialized;
    private static readonly object _mfLock = new();

    public string? FfmpegPath { get; }
    public bool HasFfmpeg => !string.IsNullOrWhiteSpace(FfmpegPath);

    public AudioExportService()
    {
        FfmpegPath = FindFfmpeg();
    }

    public List<ExportFormatOption> GetAvailableFormats()
    {
        var list = new List<ExportFormatOption>
        {
            new() { Format = ExportFormat.Wav, Label = "WAV (Lossless PCM)", Extension = ".wav", Description = "Uncompressed 16-bit PCM WAV", RequiresFfmpeg = false },
            new() { Format = ExportFormat.M4a, Label = "M4A (AAC)", Extension = ".m4a", Description = "High quality AAC audio", RequiresFfmpeg = false },
            new() { Format = ExportFormat.Mp3, Label = "MP3", Extension = ".mp3", Description = "Universal MP3 audio", RequiresFfmpeg = !HasFfmpeg ? false : true },
            new() { Format = ExportFormat.Wma, Label = "WMA", Extension = ".wma", Description = "Windows Media Audio", RequiresFfmpeg = false }
        };

        if (HasFfmpeg)
        {
            list.Add(new ExportFormatOption { Format = ExportFormat.Flac, Label = "FLAC (Lossless)", Extension = ".flac", Description = "Compressed lossless FLAC", RequiresFfmpeg = true });
            list.Add(new ExportFormatOption { Format = ExportFormat.Ogg, Label = "OGG (Vorbis)", Extension = ".ogg", Description = "Open-source Ogg Vorbis", RequiresFfmpeg = true });
        }

        return list;
    }

    public static string GetExtension(ExportFormat format) => format switch
    {
        ExportFormat.Wav => ".wav",
        ExportFormat.M4a => ".m4a",
        ExportFormat.Mp3 => ".mp3",
        ExportFormat.Flac => ".flac",
        ExportFormat.Ogg => ".ogg",
        ExportFormat.Wma => ".wma",
        _ => ".wav"
    };

    public async Task<string> ExportTrackAsync(
        RecordingTrack track,
        string outputDirectory,
        ExportFormat format,
        int bitrateKbps = 192,
        string? explicitFilePath = null)
    {
        Directory.CreateDirectory(outputDirectory);

        string targetPath = explicitFilePath ?? BuildUniqueOutputPath(outputDirectory, track.Name, GetExtension(format));

        await Task.Run(() =>
        {
            // First render trimmed 16-bit PCM WAV (fast, exact sample-accurate trimming)
            if (format == ExportFormat.Wav)
            {
                WriteTrimmedPcmWav(track, targetPath);
                return;
            }

            string tempTrimmedWav = Path.Combine(Path.GetTempPath(), $"soundsnip_trim_{Guid.NewGuid():N}.wav");
            try
            {
                WriteTrimmedPcmWav(track, tempTrimmedWav);

                if (HasFfmpeg && (format is ExportFormat.Mp3 or ExportFormat.Flac or ExportFormat.Ogg or ExportFormat.M4a))
                {
                    EncodeWithFfmpeg(tempTrimmedWav, targetPath, format, bitrateKbps);
                }
                else
                {
                    EncodeWithMediaFoundation(tempTrimmedWav, targetPath, format, bitrateKbps);
                }
            }
            finally
            {
                AudioCaptureService.TryDeleteFile(tempTrimmedWav);
            }
        });

        return targetPath;
    }

    private static void WriteTrimmedPcmWav(RecordingTrack track, string outputWavPath)
    {
        using var reader = new AudioFileReader(track.TempFilePath);

        TimeSpan start = track.TrimStart;
        TimeSpan length = track.TrimmedDuration;
        if (length <= TimeSpan.Zero)
            length = reader.TotalTime;

        var trimmed = new OffsetSampleProvider(reader)
        {
            SkipOver = start,
            Take = length
        };

        ISampleProvider processed = track.GainDb > 0.01
            ? new GainSampleProvider(trimmed, track.GainDb)
            : trimmed;

        var pcm16 = new SampleToWaveProvider16(processed);
        WaveFileWriter.CreateWaveFile(outputWavPath, pcm16);
    }

    private static void EncodeWithMediaFoundation(string inputWavPath, string outputPath, ExportFormat format, int bitrateKbps)
    {
        EnsureMediaFoundationStarted();
        int bitrate = Math.Clamp(bitrateKbps, 64, 320) * 1000;

        using var reader = new WaveFileReader(inputWavPath);
        switch (format)
        {
            case ExportFormat.M4a:
                MediaFoundationEncoder.EncodeToAac(reader, outputPath, bitrate);
                break;
            case ExportFormat.Mp3:
                MediaFoundationEncoder.EncodeToMp3(reader, outputPath, bitrate);
                break;
            case ExportFormat.Wma:
                MediaFoundationEncoder.EncodeToWma(reader, outputPath, bitrate);
                break;
            default:
                throw new NotSupportedException($"Format {format} requires ffmpeg to be installed on PATH.");
        }
    }

    private void EncodeWithFfmpeg(string inputWavPath, string outputPath, ExportFormat format, int bitrateKbps)
    {
        if (string.IsNullOrWhiteSpace(FfmpegPath))
            throw new InvalidOperationException("ffmpeg was not found.");

        int kbps = Math.Clamp(bitrateKbps, 64, 320);
        string codecArgs = format switch
        {
            ExportFormat.M4a => $"-c:a aac -b:a {kbps}k -movflags +faststart",
            ExportFormat.Mp3 => $"-c:a libmp3lame -b:a {kbps}k",
            ExportFormat.Flac => "-c:a flac -compression_level 5",
            ExportFormat.Ogg => $"-c:a libvorbis -b:a {kbps}k",
            _ => throw new NotSupportedException($"Unsupported ffmpeg format: {format}")
        };

        var psi = new ProcessStartInfo
        {
            FileName = FfmpegPath,
            Arguments = $"-y -hide_banner -loglevel error -i \"{inputWavPath}\" {codecArgs} \"{outputPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg.");
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"ffmpeg failed (exit {process.ExitCode}): {stderr.Trim()}");
        }
    }

    private static void EnsureMediaFoundationStarted()
    {
        lock (_mfLock)
        {
            if (!_mfInitialized)
            {
                MediaFoundationApi.Startup();
                _mfInitialized = true;
            }
        }
    }

    public static string BuildUniqueOutputPath(string directory, string trackName, string extension)
    {
        string safeName = SanitizeFileName(trackName);
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = $"Recording_{DateTime.Now:yyyyMMdd_HHmmss}";

        string candidate = Path.Combine(directory, safeName + extension);
        int suffix = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(directory, $"{safeName}_{suffix}{extension}");
            suffix++;
        }
        return candidate;
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return cleaned.Trim('.');
    }

    private static string? FindFfmpeg()
    {
        try
        {
            string localFfmpeg = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
            if (File.Exists(localFfmpeg))
                return localFfmpeg;

            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv)) return null;

            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(dir.Trim(), "ffmpeg.exe");
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch
        {
            // Ignore search errors
        }
        return null;
    }
}
