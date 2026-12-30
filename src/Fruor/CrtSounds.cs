// Synthesized 1968 CRT power-on ("bzzzt-click" mechanical switch + warm 100 Hz degauss thump + faint flyback shimmer)
// and power-off (soft relay click + descending discharge sweep) audio, played asynchronously from memory via winmm.
using System.Runtime.InteropServices;

namespace Fruor;

internal static class CrtSounds
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(byte[]? pszSound, nint hmod, uint fdwSound);

    private static readonly Lazy<byte[]> PowerOnWav = new(BuildPowerOn);
    private static readonly Lazy<byte[]> PowerOffWav = new(BuildPowerOff);

    public static void PlayPowerOn(bool enabled)
    {
        if (!enabled) return;
        try { _ = PlaySound(PowerOnWav.Value, 0, SndMemory | SndAsync | SndNoDefault); }
        catch { }
    }

    public static void PlayPowerOff(bool enabled)
    {
        if (!enabled) return;
        try { _ = PlaySound(PowerOffWav.Value, 0, SndMemory | SndAsync | SndNoDefault); }
        catch { }
    }

    private static byte[] BuildPowerOn()
    {
        const int sr = 44100;
        int n = (int)(sr * 0.52);
        var pcm = new short[n];
        var rng = new Random(1968);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sr;
            double s = 0;
            // 1. Tactile rotary/push power switch click (0..18 ms)
            if (t < 0.018)
            {
                double env = Math.Exp(-t * 260.0);
                s += (Math.Sin(2 * Math.PI * 1450 * t) * 0.55 + (rng.NextDouble() * 2 - 1) * 0.45) * env * 0.34;
            }
            // 2. Warm 50/100 Hz magnetic degauss thump (10..320 ms)
            if (t >= 0.010 && t < 0.36)
            {
                double td = t - 0.010;
                double env = Math.Min(1.0, td / 0.018) * Math.Exp(-td * 9.5);
                s += (Math.Sin(2 * Math.PI * 50 * td) * 0.55 + Math.Sin(2 * Math.PI * 100 * td) * 0.45) * env * 0.28;
            }
            // 3. Soft high-voltage static crackle & flyback warm-up shimmer (25..500 ms)
            if (t >= 0.025)
            {
                double ts = t - 0.025;
                double env = Math.Min(1.0, ts / 0.04) * Math.Exp(-ts * 5.2);
                double shimmer = Math.Sin(2 * Math.PI * (3200 + ts * 900) * ts) * 0.25 + (rng.NextDouble() * 2 - 1) * 0.35;
                s += shimmer * env * 0.065;
            }
            pcm[i] = (short)Math.Clamp(s * 32767.0, -32767, 32767);
        }
        return EncodeWav(pcm, sr);
    }

    private static byte[] BuildPowerOff()
    {
        const int sr = 44100;
        int n = (int)(sr * 0.28);
        var pcm = new short[n];
        var rng = new Random(1969);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)sr;
            double s = 0;
            // 1. Soft power relay click (0..15 ms)
            if (t < 0.015)
            {
                double env = Math.Exp(-t * 320.0);
                s += (Math.Sin(2 * Math.PI * 1100 * t) * 0.6 + (rng.NextDouble() * 2 - 1) * 0.4) * env * 0.26;
            }
            // 2. Descending tube discharge sweep (10..260 ms)
            if (t >= 0.010)
            {
                double td = t - 0.010;
                double env = Math.Exp(-td * 11.5);
                double freq = 2600 * Math.Exp(-td * 7.5) + 120;
                s += Math.Sin(2 * Math.PI * freq * td * 0.35) * env * 0.11;
            }
            pcm[i] = (short)Math.Clamp(s * 32767.0, -32767, 32767);
        }
        return EncodeWav(pcm, sr);
    }

    private static byte[] EncodeWav(short[] pcm, int sampleRate)
    {
        int dataBytes = pcm.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVEfmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);
        foreach (short sample in pcm) bw.Write(sample);
        return ms.ToArray();
    }
}
