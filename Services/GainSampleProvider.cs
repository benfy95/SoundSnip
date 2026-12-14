using NAudio.Wave;

namespace SoundSnip.Services;

/// <summary>
/// Applies dB gain boost to an ISampleProvider with smooth soft-limiting above 0.92
/// so boosted low-volume recordings stay loud and clean without harsh digital clipping.
/// </summary>
public sealed class GainSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private float _linearGain = 1.0f;

    public WaveFormat WaveFormat => _source.WaveFormat;

    public double GainDb
    {
        get => 20.0 * Math.Log10(Math.Max(0.0001, _linearGain));
        set => _linearGain = (float)Math.Pow(10.0, Math.Clamp(value, 0, 24) / 20.0);
    }

    public GainSampleProvider(ISampleProvider source, double gainDb = 0)
    {
        _source = source;
        GainDb = gainDb;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = _source.Read(buffer, offset, count);
        float gain = _linearGain;
        if (Math.Abs(gain - 1.0f) < 0.001f)
            return read;

        for (int i = 0; i < read; i++)
        {
            float s = buffer[offset + i] * gain;
            // Soft limiter above ±0.92 to prevent harsh clipping
            if (s > 0.92f)
                s = 0.92f + 0.08f * MathF.Tanh((s - 0.92f) / 0.08f);
            else if (s < -0.92f)
                s = -0.92f + 0.08f * MathF.Tanh((s + 0.92f) / 0.08f);

            buffer[offset + i] = Math.Clamp(s, -1.0f, 1.0f);
        }

        return read;
    }
}
