using System.Diagnostics;
using Sonix.Keyboard;
using Sonix.Keyboard.Layout;

namespace KeyboardStudio.Services.Live;


/// <summary>Turns the newest audio samples into 24 log-spaced band levels 0..1 with automatic gain and smooth falloff.</summary>
internal sealed class Spectrum
{
    private const int N = 1024;
    private const int Bands = 24;
    private readonly float[] _samples = new float[N];
    private readonly double[] _re = new double[N], _im = new double[N];
    private readonly double[] _levels = new double[Bands];
    private double _peak = 1e-3;
    private readonly double _lo, _hi;

    /// <summary>Bars from <paramref name="lo"/> to <paramref name="hi"/> Hz: music by default; voices use about 80 Hz .. 5 kHz.</summary>
    public Spectrum(double lo = 40, double hi = 16000) => (_lo, _hi) = (lo, hi);

    /// <summary>The average level of the bands from <paramref name="x0"/> to <paramref name="x1"/> (0 lowest pitch .. 1 highest).</summary>
    public double Range(double x0, double x1)
    {
        int b0 = Math.Clamp((int)(x0 * Bands), 0, Bands - 1), b1 = Math.Clamp((int)Math.Ceiling(x1 * Bands), b0 + 1, Bands);
        double sum = 0;
        for (int b = b0; b < b1; b++) sum += _levels[b];
        return sum / (b1 - b0);
    }

    public double Bass => (_levels[0] + _levels[1] + _levels[2] + _levels[3]) / 4;
    public double Treble => _levels.Skip(14).Average();

    /// <summary>Level of the band under horizontal position <paramref name="x"/> (0 left .. 1 right).</summary>
    public double Band(double x) => _levels[Math.Clamp((int)(x * Bands), 0, Bands - 1)];

    /// <summary>Below this RMS (about −54 dBFS, after the Windows volume) the sound counts as silence: no bars, and it doesn't count as music playing.</summary>
    public const double SilenceRms = 0.002;

    /// <summary>
    /// The automatic gain never boosts beyond what a tone at about −16 dBFS would need (a Hann-windowed sine of
    /// amplitude A peaks at about 256 × A in its band), shifted by the sensitivity. So only loud music fills the bars,
    /// turning the Windows volume down shrinks them, and near-silence
    /// and background hiss stay dark.
    /// </summary>
    private static double PeakFloor(int sensitivity) => 256 * 0.15 * Math.Pow(2, (5 - Math.Clamp(sensitivity, 1, 10)) / 2.0);

    /// <summary>RMS of the newest samples after the Windows volume (0 when muted).</summary>
    public double Loudness { get; private set; }

    /// <summary>True when the newest samples are louder than <see cref="SilenceRms"/>.</summary>
    public bool Sounding => Loudness >= SilenceRms;

    /// <summary>
    /// How loud it is right now, 0 (quiet) .. 1 (as loud as this song gets), smoothed so colors don't flicker.
    /// On a decibel scale over the top 18 dB, against the loudest recent moment but never against less than
    /// <see cref="LoudFloor"/>, so quiet music stays near 0 and the Windows volume counts.
    /// </summary>
    public double Level { get; private set; }

    /// <summary>The last <see cref="Level"/>s, one per frame (about 1.6 s at 30 frames a second), for the scrolling wave.</summary>
    private const int HistoryLength = 48;
    private readonly double[] _history = new double[HistoryLength];
    private int _historyAt;

    /// <summary><see cref="Level"/> a while ago: <paramref name="age"/> 0 is now, 1 the oldest kept.</summary>
    public double LevelAgo(double age)
    {
        int back = (int)Math.Round(Math.Clamp(age, 0, 1) * (HistoryLength - 1));
        return _history[(_historyAt - 1 - back + 2 * HistoryLength) % HistoryLength];
    }

    private double _loudPeak;

    /// <summary>The loudness that counts as "loud" at the very least: the RMS of a −16 dBFS tone, shifted by the sensitivity like <see cref="PeakFloor"/>.</summary>
    private static double LoudFloor(int sensitivity) => 0.15 / Math.Sqrt(2) * Math.Pow(2, (5 - Math.Clamp(sensitivity, 1, 10)) / 2.0);

    private void UpdateLevel(int sensitivity)
    {
        _loudPeak = Math.Max(Loudness, _loudPeak * 0.998); // forgets a loud moment over about 20 s
        double reference = Math.Max(_loudPeak, LoudFloor(sensitivity));
        double target = Loudness < SilenceRms ? 0 : Math.Clamp(1 + 20 * Math.Log10(Loudness / reference) / 18, 0, 1);
        Level += (target - Level) * (target > Level ? 0.35 : 0.08); // quick to rise, gentle to fall
        _history[_historyAt] = Level;
        _historyAt = (_historyAt + 1) % HistoryLength;
    }

    public void Silence()
    {
        Loudness = 0;
        UpdateLevel(5);
        for (int b = 0; b < Bands; b++) _levels[b] *= 0.85;
    }

    /// <param name="volume">
    /// The Windows output volume 0..1 (0 when muted). Loopback capture hears the mix before the volume is applied,
    /// so the samples are scaled by it to match what's actually heard.
    /// </param>
    public void Update(LoopbackCapture audio, int sensitivity, double volume)
    {
        audio.Latest(_samples);
        double sumSq = 0;
        for (int i = 0; i < N; i++)
        {
            double s = _samples[i] * volume;
            sumSq += s * s;
            double hann = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1));
            _re[i] = s * hann;
            _im[i] = 0;
        }
        Loudness = Math.Sqrt(sumSq / N);
        UpdateLevel(sensitivity);
        if (!Sounding)
        {
            for (int b = 0; b < Bands; b++) _levels[b] *= 0.85; // fade out, don't amplify noise
            return;
        }
        Fft(_re, _im);

        double rate = audio.SampleRate, lo = _lo, hi = Math.Min(_hi, rate / 2);
        var raw = new double[Bands];
        for (int b = 0; b < Bands; b++)
        {
            double f0 = lo * Math.Pow(hi / lo, (double)b / Bands), f1 = lo * Math.Pow(hi / lo, (double)(b + 1) / Bands);
            int i0 = Math.Max(1, (int)(f0 * N / rate)), i1 = Math.Max(i0 + 1, (int)(f1 * N / rate));
            double sum = 0;
            for (int i = i0; i < i1 && i < N / 2; i++) sum += Math.Sqrt(_re[i] * _re[i] + _im[i] * _im[i]);
            // Higher bands get a boost: music has far less energy up there.
            raw[b] = sum / (i1 - i0) * (1 + b * 0.12);
        }

        // Automatic gain: follow the loudest band, decaying slowly so quiet songs still move the bars,
        // but never below the floor, so quiet sounds give small bars instead of full ones.
        double max = raw.Max();
        _peak = Math.Max(max, Math.Max(_peak * 0.995, PeakFloor(sensitivity)));
        double gain = (0.6 + sensitivity * 0.14) / _peak;
        for (int b = 0; b < Bands; b++)
        {
            double v = Math.Clamp(raw[b] * gain, 0, 1);
            _levels[b] = v > _levels[b] ? v : _levels[b] * 0.82 + v * 0.18; // instant rise, smooth fall
        }
    }

    /// <summary>In-place radix-2 FFT.</summary>
    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
