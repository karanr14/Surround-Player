using NAudio.Dsp;
using NAudio.Wave;
namespace SurroundPlayer;

public class Surround : ISampleProvider
{
    const int Rate = 48000, N = 8192;
    // FL FR C LFE BL BR SL SR (Windows 7.1 order)
    static readonly float[] Deg = { -30, 30, 0, 0, -150, 150, -90, 90 };
    static readonly float[] L = { .8f, 0, .4f, 0, .55f, -.4f, .7f, -.35f };
    static readonly float[] R = { 0, .8f, .4f, 0, -.4f, .55f, -.35f, .7f };
    static readonly int[] Late = { 0, 0, 0, 0, 1056, 1200, 576, 672 };

    public volatile float Amount = 1, Bass = .7f, Echo = .2f, Spin, Volume = .7f, Level;
    public volatile float[] At = Deg.ToArray(), Far = Enumerable.Repeat(1f, 8).ToArray();
    public volatile int Focus = -1;
    public volatile float[] Mix = { 1, 1, 1, 1, 1, 1, 1, 1 };
    public volatile float Widen = 1, Balance, Cutoff = 120, Tail = .6f, RearDelay = 1, Shadow = 1;
    float cut = 120;
    public volatile bool Enabled = true, Enhanced;
    readonly float[,] air = new float[8, 2];
    readonly float[] refl = new float[N];
    // front speakers get presence, rear speakers get an outer-ear style dip
    readonly BiQuadFilter[] tone = Deg.Select(d => Math.Abs(d) > 120
        ? BiQuadFilter.PeakingEQ(Rate, 6500, 1.5f, -7) : BiQuadFilter.PeakingEQ(Rate, 3000, 1, Math.Abs(d) < 60 ? 2.5f : 0)).ToArray();
    readonly ISampleProvider src;
    readonly bool real;
    readonly float[][] delay = Enumerable.Range(0, 8).Select(_ => new float[N]).ToArray();
    readonly float[,] shadow = new float[8, 2];
    readonly float[] echoL = new float[5279], echoR = new float[6143];
    BiQuadFilter[][] eq;
    BiQuadFilter low = BiQuadFilter.LowPassFilter(Rate, 120, .7f);
    float[] input = new float[0];
    int pos, eL, eR;
    double angle;
    public WaveFormat WaveFormat { get; }

    public Surround(ISampleProvider source, bool realSpeakers)
    {
        src = source; real = realSpeakers;
        if (real)
        {
            var f = new WaveFormatExtensible(Rate, 32, 8);
            typeof(WaveFormatExtensible).GetField("dwChannelMask",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.SetValue(f, 0x63F);
            WaveFormat = f;
        }
        else WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2);
        SetEq(new double[5]);
    }

    public void SetEq(double[] db)
    {
        eq = Enumerable.Range(0, 2).Select(_ => new[] {
            BiQuadFilter.LowShelf(Rate, 60, 1, (float)db[0]),
            BiQuadFilter.PeakingEQ(Rate, 230, 1, (float)db[1]),
            BiQuadFilter.PeakingEQ(Rate, 910, 1, (float)db[2]),
            BiQuadFilter.PeakingEQ(Rate, 3600, 1, (float)db[3]),
            BiQuadFilter.HighShelf(Rate, 14000, 1, (float)db[4]) }).ToArray();
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int inCh = src.WaveFormat.Channels, outCh = WaveFormat.Channels;
        int need = count / outCh * inCh;
        if (input.Length < need) input = new float[need];
        int frames = src.Read(input, 0, need) / inCh;
        float peak = 0;
        if (cut != Cutoff) { cut = Cutoff; low.SetLowPassFilter(Rate, cut, .7f); }
        for (int i = 0; i < frames; i++)
        {
            float a = input[i * inCh], b = inCh > 1 ? input[i * inCh + 1] : a;
            float mid = (a + b) * .5f, diff = (a - b) * .5f * Widen;
            a = mid + diff; b = mid - diff;
            int o = offset + i * outCh;
            float bass = low.Transform((a + b) * .5f) * Bass;
            peak = Math.Max(peak, Math.Abs(bass));
            if (real)
            {
                for (int c = 0; c < 8; c++)
                {
                    delay[c][pos] = a * L[c] + b * R[c];
                    float v = inCh == 8 ? input[i * 8 + c]
                        : c == 3 ? bass
                        : delay[c][(pos - Late[c] + N) % N] * (c > 3 ? Amount : 1);
                    buffer[o + c] = Math.Clamp(v * Volume, -1, 1);
                }
            }
            else
            {
                float left = a, right = b;
                if (Enabled)
                {
                    left = right = bass * .5f;
                    for (int c = 0; c < 8; c++)
                    {
                        if (c == 3) continue;
                        float mix = a * L[c] + b * R[c];
                        delay[c][pos] = Enhanced ? tone[c].Transform(mix) : mix;
                        double rad = (At[c] + angle) * Math.PI / 180;
                        float g = (Focus < 0 ? 1 : Focus == c ? 2 : .1f) * Mix[c] / Far[c];
                        float x = (float)Math.Sin(rad);
                        bool behind = Math.Cos(rad) < -.1;
                        for (int ear = 0; ear < 2; ear++)
                        {
                            float far = Math.Max(0, ear == 0 ? x : -x);
                            if (Enhanced)
                            {
                                float itd = far > 0 ? (float)((Math.Asin(far) + far) * 12.24) : 0;
                                int w = (int)itd; float fr = itd - w;
                                int at = pos - (int)(Late[c] * RearDelay) - w + N;
                                float p = delay[c][at % N] * (1 - fr) + delay[c][(at - 1) % N] * fr;
                                air[c, ear] += .23f * (p - air[c, ear]);
                                float back = (float)Math.Max(0, -Math.Cos(rad));
                                float hi = Math.Max(0, 1 - .68f * far * Shadow - .4f * back);
                                float e = (air[c, ear] + hi * (p - air[c, ear])) * (1 - .28f * far * Shadow) * (c > 3 ? Amount : 1) * .55f * g;
                                if (ear == 0) left += e; else right += e;
                                continue;
                            }
                            int d = (int)(Late[c] * RearDelay) + (int)(far * 32);
                            float s = delay[c][(pos - d + N) % N];
                            float k = 1 - far * .7f * Shadow - (behind ? .3f : 0);
                            shadow[c, ear] += Math.Max(.15f, k) * (s - shadow[c, ear]);
                            float v = shadow[c, ear] * (1 - far * .4f * Shadow) * (c > 3 ? Amount : 1) * .6f * g;
                            if (ear == 0) left += v; else right += v;
                        }
                    }
                    if (Enhanced)
                    {
                        refl[pos] = (a + b) * .5f;
                        left += .12f * refl[(pos - 523 + N) % N] + .08f * refl[(pos - 1381 + N) % N];
                        right += .12f * refl[(pos - 691 + N) % N] + .08f * refl[(pos - 1187 + N) % N];
                    }
                    float wl = echoL[eL], wr = echoR[eR];
                    echoL[eL] = left * (1 - Tail) + wr * Tail;
                    echoR[eR] = right * (1 - Tail) + wl * Tail;
                    left += wl * Echo; right += wr * Echo;
                    eL = (eL + 1) % echoL.Length; eR = (eR + 1) % echoR.Length;
                }
                foreach (var f in eq[0]) left = f.Transform(left);
                foreach (var f in eq[1]) right = f.Transform(right);
                buffer[o] = (float)Math.Tanh(left * Volume * Math.Min(1, 1 - Balance));
                buffer[o + 1] = (float)Math.Tanh(right * Volume * Math.Min(1, 1 + Balance));
            }
            pos = (pos + 1) % N;
            angle = Spin > 0 ? (angle + Spin * 90.0 / Rate) % 360 : 0;
        }
        Level = peak;
        return frames * outCh;
    }
}
