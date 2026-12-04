namespace Barline.Audio;

/// <summary>
/// Works out the tempo from how regularly the bass punches, and how strongly regular it
/// is.
/// </summary>
/// <remarks>
/// <para>
/// Timing single kicks fails on the heaviest music: a distorted kick is the loudest
/// thing in the mix and barely drops between hits, so many are missed and the gaps
/// between those caught come out irregular. This looks at the rhythm as a whole
/// instead. Every rise in the bass's loudness is an onset (see <see cref="MusicEar"/>); the onsets
/// of the last six seconds are laid out in 20 ms steps, and the tempo is the delay at
/// which that pattern best lines up with itself (its autocorrelation). Missed or
/// muffled kicks thin the pattern but do not move where it repeats.
/// </para>
/// <para>
/// Between two candidates an octave apart, the faster is taken when it lines up nearly
/// as well, since a kick on every beat also repeats every other beat.
/// </para>
/// </remarks>
internal sealed class TempoMeter
{
    /// <summary>Each step of the onset pattern, in seconds.</summary>
    internal const double Step = 0.02d;

    /// <summary>How many steps are kept: six seconds.</summary>
    private const int Steps = 300;

    /// <summary>The tempos looked for.</summary>
    private const double SlowestBpm = 60d, FastestBpm = 230d;

    /// <summary>How often the pattern is looked at again, in seconds.</summary>
    private const double Every = 0.5d;

    private readonly double[] _onsets = new double[Steps];
    private readonly double[] _line = new double[Steps];
    private int _head, _filled;
    private double _pending, _inStep, _since;

    /// <summary>Beats per minute, or 0 when there is no rhythm to tell.</summary>
    public double Bpm { get; private set; }

    /// <summary>How strongly the bass repeats at that tempo, 0..1. Near 0 for music with no steady pulse.</summary>
    public double Periodicity { get; private set; }

    /// <summary>
    /// Takes how strongly the bass rose this frame (its onset, never below zero) and how
    /// long the frame lasted.
    /// </summary>
    public void Update(double onset, double seconds)
    {
        _pending += double.IsFinite(onset) ? Math.Max(0d, onset) : 0d;
        _inStep += seconds;
        while (_inStep >= Step)
        {
            _inStep -= Step;
            Push(_pending);
            _pending = 0d;
        }

        _since += seconds;
        if (_since >= Every)
        {
            _since = 0d;
            Analyse();
        }
    }

    public void Reset()
    {
        Array.Clear(_onsets);
        _head = _filled = 0;
        _pending = _inStep = _since = 0d;
        Bpm = Periodicity = 0d;
    }

    private void Push(double onset)
    {
        _onsets[_head] = onset;
        _head = (_head + 1) % Steps;
        _filled = Math.Min(Steps, _filled + 1);
    }

    private void Analyse()
    {
        // Two seconds is the least that shows a rhythm at the slowest tempo.
        int n = _filled;
        if (n < 100)
        {
            Bpm = Periodicity = 0d;
            return;
        }

        // Each onset spread over its neighbouring steps: where a kick lands within a
        // step depends on how the frames fall, and unsmoothed, a beat a step early or
        // late lines up with nothing.
        double mean = 0d;
        for (int i = 0; i < n; i++)
        {
            double here = _onsets[(_head - n + i + Steps) % Steps];
            double before = i > 0 ? _onsets[(_head - n + i - 1 + Steps) % Steps] : here;
            double after = i < n - 1 ? _onsets[(_head - n + i + 1 + Steps) % Steps] : here;
            _line[i] = (0.25d * before) + (0.5d * here) + (0.25d * after);
            mean += _line[i];
        }
        mean /= n;
        for (int i = 0; i < n; i++) _line[i] -= mean;

        double zero = Correlate(n, 0);
        if (zero <= 1e-6d)
        {
            Bpm = Periodicity = 0d;
            return;
        }

        int shortest = (int)Math.Floor(60d / (FastestBpm * Step));
        int longest = Math.Min(n / 2, (int)Math.Ceiling(60d / (SlowestBpm * Step)));

        int best = -1;
        double bestScore = 0d, typical = 0d;
        for (int lag = shortest; lag <= longest; lag++)
        {
            double score = Correlate(n, lag);
            typical += score;
            if (score > bestScore)
            {
                bestScore = score;
                best = lag;
            }
        }
        typical /= longest - shortest + 1;

        if (best < 0)
        {
            Bpm = Periodicity = 0d;
            return;
        }

        // A kick on every beat also lines up every second and third beat. Take the
        // fastest of those that lines up nearly as well.
        for (int k = 4; k >= 2; k--)
        {
            int faster = (int)Math.Round(best / (double)k);
            if (faster < shortest) continue;

            int at = faster;
            double score = Correlate(n, faster);
            foreach (int near in new[] { faster - 1, faster + 1 })
            {
                double s2 = Correlate(n, near);
                if (near >= shortest && s2 > score) (at, score) = (near, s2);
            }

            if (score >= bestScore * 0.6d)
            {
                best = at;
                bestScore = score;
                break;
            }
        }

        // Between steps, by fitting a parabola through the peak and its neighbours.
        double left = Correlate(n, best - 1), right = Correlate(n, best + 1);
        double bend = left - (2d * bestScore) + right;
        double offset = bend < 0d ? Math.Clamp(0.5d * (left - right) / bend, -0.5d, 0.5d) : 0d;

        Bpm = 60d / ((best + offset) * Step);
        // Measured above what an average delay scores, so noise, which lines up a little
        // with itself at some delay or other, reads as no pulse.
        Periodicity = zero > typical ? Math.Clamp((bestScore - typical) / (zero - typical), 0d, 1d) : 0d;
    }

    /// <summary>How well the pattern lines up with itself shifted by a lag, per overlapping step.</summary>
    private double Correlate(int n, int lag)
    {
        if (lag < 0 || lag >= n) return 0d;

        double sum = 0d;
        for (int i = lag; i < n; i++) sum += _line[i] * _line[i - lag];
        return sum / (n - lag);
    }

    /// <summary>
    /// How much the music sounds like it wants the beat effect, 0..1.
    /// </summary>
    /// <remarks>
    /// Two ways in, whichever scores higher. A fast, strongly regular pulse: uptempo,
    /// hardstyle, techno, drum and bass. Or a dense run of hits, kicks and snares and
    /// hats together, which catches half-time music such as dubstep. Either way, kicks
    /// that hit hard count for more.
    /// </remarks>
    /// <param name="bpm">The tempo, or 0 when unknown.</param>
    /// <param name="periodicity">How strongly the bass repeats at that tempo, 0..1.</param>
    /// <param name="punch">How hard the kicks have been hitting, 0..1.</param>
    /// <param name="onsetsPerSecond">Kicks and hats together, per second.</param>
    public static double Heaviness(double bpm, double periodicity, double punch, double onsetsPerSecond)
    {
        double hits = 0.6d + (0.4d * SmoothStep(0.2d, 0.5d, punch));

        double tempo = bpm > 0d
            ? SmoothStep(110d, 140d, bpm) * SmoothStep(0.12d, 0.3d, periodicity)
            : 0d;

        double density = SmoothStep(3.5d, 7.5d, onsetsPerSecond);

        return Math.Max(tempo, density) * hits;
    }

    private static double SmoothStep(double from, double to, double x)
    {
        double t = Math.Clamp((x - from) / (to - from), 0d, 1d);
        return t * t * (3d - (2d * t));
    }
}

/// <summary>How many hits, kicks and hats together, there have been per second lately.</summary>
internal sealed class OnsetRate
{
    /// <summary>How far back the hits are counted, in seconds.</summary>
    private const double Window = 4d;

    private readonly Queue<double> _times = new();
    private double _now;

    public double PerSecond => _times.Count / Math.Min(Window, Math.Max(2d, _now));

    public void Reset()
    {
        _times.Clear();
        _now = 0d;
    }

    /// <summary>Takes one frame: how many hits were heard in it, and how long it lasted.</summary>
    public void Update(int hits, double seconds)
    {
        _now += seconds;
        for (int i = 0; i < hits; i++) _times.Enqueue(_now);
        while (_times.Count > 0 && _now - _times.Peek() > Window) _times.Dequeue();
    }
}
