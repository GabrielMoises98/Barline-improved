namespace Barline.Audio;

/// <summary>
/// Finds the beats in a level that rises and falls with the music, such as the bass
/// bands of the spectrum, fed one frame at a time.
/// </summary>
/// <remarks>
/// <para>
/// A beat is the level jumping well above its own recent average, not the level being
/// high: the bands are measured against the loudest one, so high is most of the time.
/// "Well above" is measured against how much the level usually swings, so a busy
/// track needs a bigger jump than a sparse one, and a steady tone never fires at all.
/// </para>
/// <para>
/// Each beat fires once. After one, the level has to fall back towards its average
/// before another can fire, and never sooner than <see cref="MinInterval"/>, so the
/// rise and decay of a single kick drum cannot be read as two.
/// </para>
/// </remarks>
internal sealed class BeatDetector
{
    /// <summary>How long the recent average remembers, in seconds.</summary>
    private const double AverageSeconds = 0.4d;

    /// <summary>How long the typical swing remembers, in seconds.</summary>
    private const double SwingSeconds = 0.8d;

    /// <summary>How fast <see cref="Pulse"/> falls away after a beat, in seconds.</summary>
    private const double PulseSeconds = 0.22d;

    private double _average;
    private double _swing;
    private double _previous;
    private double _sinceBeat = double.MaxValue;
    private bool _armed = true;
    private bool _primed;

    /// <summary>
    /// How readily a beat is heard, 0..1. Higher fires on smaller jumps, which suits
    /// quiet or busy music; lower only on the hits that stand out.
    /// </summary>
    public double Sensitivity { get; set; } = 0.5d;

    /// <summary>The shortest gap allowed between two beats, in seconds.</summary>
    public double MinInterval { get; set; } = 0.2d;

    /// <summary>True for the one frame a beat was heard in.</summary>
    public bool Beat { get; private set; }

    /// <summary>How hard the last beat hit, 0..1. Never below 0.3 for a beat that fired.</summary>
    public double Strength { get; private set; }

    /// <summary>Jumps to <see cref="Strength"/> on a beat, then falls away. 0..1.</summary>
    public double Pulse { get; private set; }

    /// <summary>The level's recent average, 0..1: how loud this part of the music is overall.</summary>
    public double Energy => _average;

    /// <summary>How far above its recent average the level must be to count as a beat.</summary>
    internal double Threshold
    {
        get
        {
            double s = Math.Clamp(Sensitivity, 0d, 1d);
            double factor = 2.4d - (1.6d * s);
            double floor = 0.13d - (0.1d * s);
            return (_swing * factor) + floor;
        }
    }

    /// <summary>Takes the next frame's level, 0..1, and the time since the last one.</summary>
    public void Update(double level, double seconds)
    {
        level = Math.Clamp(double.IsFinite(level) ? level : 0d, 0d, 1d);
        seconds = Math.Clamp(seconds, 1e-4d, 0.25d);

        Beat = false;
        _sinceBeat += seconds;
        Pulse *= Math.Exp(-seconds / PulseSeconds);

        // With nothing to compare it to, the first level only sets the average.
        if (!_primed)
        {
            _primed = true;
            _average = level;
            _previous = level;
            return;
        }

        double threshold = Threshold;
        double excess = level - _average;
        bool rising = level > _previous;
        _previous = level;

        if (!_armed && excess < threshold * 0.5d) _armed = true;

        if (_armed && rising && excess > threshold && _sinceBeat >= MinInterval)
        {
            // Just over the line is a light beat, two and a half times over is a full one.
            double over = Math.Clamp(((excess / threshold) - 1d) / 1.5d, 0d, 1d);

            Strength = 0.3d + (0.7d * over);
            Pulse = Math.Max(Pulse, Strength);
            Beat = true;
            _armed = false;
            _sinceBeat = 0d;
        }

        _average += (level - _average) * Ease(seconds, AverageSeconds);
        _swing += (Math.Abs(excess) - _swing) * Ease(seconds, SwingSeconds);
    }

    /// <summary>Forgets the music so far, for a new track or after silence.</summary>
    public void Reset()
    {
        _average = 0d;
        _swing = 0d;
        _previous = 0d;
        _sinceBeat = double.MaxValue;
        _armed = true;
        _primed = false;
        Beat = false;
        Strength = 0d;
        Pulse = 0d;
    }

    private static double Ease(double seconds, double timeConstant) =>
        1d - Math.Exp(-seconds / timeConstant);
}
