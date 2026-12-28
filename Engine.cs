using NAudio.Wave;
using NAudio.Wave.SampleProviders;
namespace SurroundPlayer;

// one song, decoded into memory in the background
class Clip
{
    public Track Track;
    public float[] Data;
    public volatile int Filled;
    public volatile bool Ready, Done, Cancel;
    public volatile string Error;
    public int Pos, Channels = 2;
    public float Gain = 1;

    public Clip(Track track)
    {
        Track = track;
        Task.Run(() =>
        {
            try
            {
                using var reader = new AudioFileReader(track.Path);
                ISampleProvider s = reader;
                if (s.WaveFormat.SampleRate != 48000) s = new WdlResamplingSampleProvider(s, 48000);
                if (s.WaveFormat.Channels == 1) s = new MonoToStereoSampleProvider(s);
                Channels = s.WaveFormat.Channels;
                Data = new float[(int)((reader.TotalTime.TotalSeconds + 3) * 48000) * Channels];
                var chunk = new float[48000 * Channels];
                double sum = 0; int n, at = 0;
                while (!Cancel && (n = s.Read(chunk, 0, chunk.Length)) > 0)
                {
                    n = Math.Min(n, Data.Length - at); if (n == 0) break;
                    Array.Copy(chunk, 0, Data, at, n);
                    for (int i = 0; i < n; i++) sum += chunk[i] * chunk[i];
                    at += n; Filled = at;
                    if (!Ready && at >= 48000 * Channels * 5) Level(sum, at);
                }
                if (!Ready) Level(sum, at);
            }
            catch (Exception ex) { Error = ex.Message; }
            Done = true;
        });
    }
    void Level(double sum, int count)
    {
        Gain = (float)Math.Clamp(.16 / Math.Sqrt(sum / Math.Max(1, count) + 1e-9), .4, 1.8);
        Ready = true;
    }
    public TimeSpan Time => TimeSpan.FromSeconds(Pos / 48000.0 / Channels);
    public TimeSpan Length => TimeSpan.FromSeconds((Done ? Filled : Data?.Length ?? 0) / 48000.0 / Channels);
    public void Seek(double seconds) => Pos = Math.Max(0, (int)(seconds * 48000)) * Channels;
}

// never stops: joins songs with no gap, or crossfades them
class Feed : ISampleProvider
{
    public Clip Current, Next;
    public volatile float Fade;
    public volatile bool Match;
    public event Action<Clip> Advanced;
    public WaveFormat WaveFormat { get; }
    public Feed(int channels) => WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(48000, channels);

    float Sample(Clip c, int channel) => c.Data[c.Pos + channel] * (Match ? c.Gain : 1);

    public int Read(float[] buffer, int offset, int count)
    {
        Array.Clear(buffer, offset, count);
        int ch = WaveFormat.Channels;
        Clip changed = null; bool moved = false;
        lock (this)
        {
            for (int i = 0; i + ch <= count; i += ch)
            {
                var c = Current;
                if (c == null || !c.Ready) break;
                if (c.Pos + ch > c.Filled)
                {
                    if (!c.Done) break; // still loading
                    Current = changed = Next; Next = null; moved = true;
                    continue;
                }
                float t = 0;
                var n = Next;
                int fade = (int)(Fade * 48000) * ch, left = c.Filled - c.Pos;
                if (c.Done && fade > 0 && left < fade && n != null && n.Ready && n.Channels == ch && n.Pos + ch <= n.Filled)
                {
                    t = 1 - (float)left / fade;
                    for (int k = 0; k < ch; k++) buffer[offset + i + k] = Sample(n, k) * t;
                    n.Pos += ch;
                }
                for (int k = 0; k < ch; k++) buffer[offset + i + k] += Sample(c, k) * (1 - t);
                c.Pos += ch;
            }
        }
        if (moved) Advanced?.Invoke(changed);
        return count;
    }
}
