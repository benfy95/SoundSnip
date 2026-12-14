using NAudio.Wave;

namespace SoundSnip.Services;

public static class WaveformService
{
    public static float[] ComputePeaks(string wavPath, int bucketCount = 600)
    {
        if (string.IsNullOrWhiteSpace(wavPath) || !System.IO.File.Exists(wavPath))
            return Array.Empty<float>();

        using var reader = new AudioFileReader(wavPath);
        long totalSamples = reader.Length / (reader.WaveFormat.BitsPerSample / 8);
        if (totalSamples <= 0)
            return new float[bucketCount];

        int actualBuckets = Math.Max(64, bucketCount);
        var peaks = new float[actualBuckets];

        long samplesPerBucket = Math.Max(1, totalSamples / actualBuckets);
        var buffer = new float[Math.Min(65536, Math.Max(4096, (int)samplesPerBucket))];

        long sampleIndex = 0;
        int samplesRead;
        while ((samplesRead = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (int i = 0; i < samplesRead; i++)
            {
                int bucket = (int)Math.Min(actualBuckets - 1, (sampleIndex + i) * actualBuckets / totalSamples);
                float abs = Math.Abs(buffer[i]);
                if (abs > peaks[bucket])
                    peaks[bucket] = abs;
            }
            sampleIndex += samplesRead;
        }

        // Light normalization if very quiet so the waveform remains readable, while preserving dynamics
        float maxPeak = 0f;
        for (int i = 0; i < peaks.Length; i++)
            if (peaks[i] > maxPeak) maxPeak = peaks[i];

        if (maxPeak > 0.0001f && maxPeak < 0.85f)
        {
            float scale = Math.Min(3.0f, 0.9f / maxPeak);
            for (int i = 0; i < peaks.Length; i++)
                peaks[i] = Math.Min(1.0f, peaks[i] * scale);
        }

        return peaks;
    }
}
