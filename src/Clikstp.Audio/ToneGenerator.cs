namespace Clikstp.Audio;

/// <summary>Builds the short cue sounds as in-memory WAV files, so there are no sound files to ship.</summary>
public static class ToneGenerator
{
    public const int SampleRate = 22050;

    private static readonly int[] Pentatonic = { 0, 2, 4, 7, 9 };

    /// <summary>
    /// A pitch for the Nth tool. Steps up a pentatonic scale, so any run of tools sounds pleasant and each
    /// tool keeps its own note: you learn "COM 1 is the low one" without having to listen to the speech.
    /// </summary>
    public static double ToolPitch(int index)
    {
        int i = Math.Max(0, index);
        int semitones = 12 * (i / Pentatonic.Length) + Pentatonic[i % Pentatonic.Length];
        return 246.76 * Math.Pow(2.0, semitones / 12.0);
    }

    public static byte[] Click(double hz, int ms = 70) => Sequence((hz, ms));

    /// <summary>Notes played one after another. A frequency of 0 is a rest.</summary>
    public static byte[] Sequence(params (double Hz, int Ms)[] notes)
    {
        int total = notes.Sum(n => n.Ms * SampleRate / 1000);
        var pcm = new short[total];
        int pos = 0;

        foreach (var (hz, ms) in notes)
        {
            int n = ms * SampleRate / 1000;
            int attack = Math.Max(1, SampleRate * 5 / 1000);
            int release = Math.Max(1, SampleRate * 20 / 1000);

            for (int i = 0; i < n && hz > 0; i++)
            {
                double envelope = Math.Min(1.0, (double)i / attack) * Math.Min(1.0, (double)(n - i) / release);
                double sample = Math.Sin(2 * Math.PI * hz * i / SampleRate) * 0.3 * envelope;   // 0.3: quiet, not startling
                pcm[pos + i] = (short)(sample * short.MaxValue);
            }
            pos += n;
        }

        return Wav(pcm);
    }

    private static byte[] Wav(short[] pcm)
    {
        int dataLength = pcm.Length * 2;
        using var ms = new MemoryStream(44 + dataLength);
        using var w = new BinaryWriter(ms);

        w.Write("RIFF"u8.ToArray());
        w.Write(36 + dataLength);
        w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray());
        w.Write(16);                   // PCM header size
        w.Write((short)1);             // PCM
        w.Write((short)1);             // mono
        w.Write(SampleRate);
        w.Write(SampleRate * 2);       // bytes per second
        w.Write((short)2);             // block align
        w.Write((short)16);            // bits per sample
        w.Write("data"u8.ToArray());
        w.Write(dataLength);
        foreach (short s in pcm) w.Write(s);

        w.Flush();
        return ms.ToArray();
    }
}
