using Barline.Diagnostics;

namespace Barline.Audio;

/// <summary>
/// Listens to the music for the automatic taskbar effect and says how heavy it is.
/// </summary>
/// <remarks>
/// <para>
/// One for the whole app, shared by every taskbar: the sky on each monitor asks it every
/// frame, it listens once per frame whoever asks first, and so every monitor mixes the
/// same way at the same moment.
/// </para>
/// <para>
/// The tempo comes from <see cref="TempoMeter"/>, fed the onsets of the low bands: how
/// much each band's raw loudness rose since the last frame, added up. Raw rather than
/// scaled against the loudest band, because a heavy kick is the loudest band and would
/// otherwise sit pinned at the top. Kick and hat detectors on the scaled levels give how
/// hard the kicks hit and how busy the hits are.
/// </para>
/// </remarks>
internal sealed class MusicEar
{
    /// <summary>
    /// How fast the heaviness rises to what is heard, in seconds: slow enough that one
    /// misheard moment in a calm song, such as a fill read at double tempo, barely moves it.
    /// </summary>
    private const double AttackSeconds = 2.5d;

    /// <summary>
    /// How long after a song change nothing heard counts, in seconds: the player may
    /// still be fading the last song out, and that tail is not the new song.
    /// </summary>
    private const double SettleSeconds = 2d;

    /// <summary>What counts as heavy enough to hold on to.</summary>
    private const double HeavyEnough = 0.5d;

    /// <summary>
    /// How long the heaviness is held once heard, in seconds: a heavy track has gaps,
    /// fills and moments where the kick blurs, and none of those should take the beat
    /// effect away.
    /// </summary>
    private const double HoldSeconds = 8d;

    /// <summary>How slowly the heaviness falls once the hold is over, in seconds.</summary>
    private const double ReleaseSeconds = 4d;

    /// <summary>Quieter than this, in decibels, counts as silence for the onsets.</summary>
    private const double QuietDb = -60d;

    private readonly BeatDetector _kick = new() { MinInterval = 0.15d };
    private readonly BeatDetector _hat = new() { MinInterval = 0.08d };
    private readonly TempoMeter _tempo = new();
    private readonly OnsetRate _onsets = new();

    private double[] _raw = [];
    private double[] _decibels = [];
    private double _previousPower;
    private TimeSpan _lastFrame;
    private double _punch, _sinceReport, _sinceHeavy;
    private string? _song;
    private double _settling;

    public Func<double[], bool>? LevelSource { get; set; }

    /// <summary>Fills an array with the bands' unscaled loudness in decibels, bass first.</summary>
    public Func<double[], bool>? DecibelSource { get; set; }

    public Func<int>? BandCount { get; set; }

    public double Sensitivity { get; set; } = 0.5d;

    public bool IsPlaying { get; set; }

    /// <summary>How heavy the music has been lately, 0..1: rising over a few seconds, held through short dips.</summary>
    public double Heaviness { get; private set; }

    /// <summary>
    /// Tells the ear which song is on. A different song starts it listening afresh, so
    /// a calm song after a heavy one is not heard through what the heavy one left
    /// behind. The same song again, as every taskbar reports it, changes nothing.
    /// </summary>
    public void Song(string? key)
    {
        if (key is null || key == _song) return;

        bool first = _song is null;
        _song = key;
        if (first) return;

        Forget();
        _settling = SettleSeconds;
        _sinceHeavy = HoldSeconds;
        Heaviness = 0d;
        DebugLog.Write("auto effect: new song, listening afresh");
    }

    /// <summary>Drops everything heard so far.</summary>
    private void Forget()
    {
        _tempo.Reset();
        _onsets.Reset();
        _kick.Reset();
        _hat.Reset();
        _punch = _previousPower = 0d;
    }

    /// <summary>Listens to one frame, once however many taskbars ask in it.</summary>
    public void Tick(TimeSpan frame)
    {
        if (frame == _lastFrame) return;

        double dt = _lastFrame == TimeSpan.Zero
            ? 1d / 60d
            : Math.Clamp((frame - _lastFrame).TotalSeconds, 1d / 240d, 0.25d);
        _lastFrame = frame;

        int bands = Math.Max(1, BandCount?.Invoke() ?? 1);
        Listen(bands, dt);

        // Just after a song change, hear nothing; then start over from what is
        // left, which is the new song alone.
        if (_settling > 0d)
        {
            _settling -= dt;
            if (_settling <= 0d) Forget();
        }

        double now = IsPlaying && _settling <= 0d
            ? TempoMeter.Heaviness(_tempo.Bpm, _tempo.Periodicity, _punch, _onsets.PerSecond)
            : 0d;
        // Up over a few seconds, held through short dips, then down slowly. Only once
        // it has been heavy for a while does the hold start, so a calm song's odd
        // heavy-sounding moment is never held.
        if (IsPlaying && Heaviness >= HeavyEnough && now >= Heaviness * 0.75d) _sinceHeavy = 0d;
        else _sinceHeavy += dt;

        if (now > Heaviness)
            Heaviness += (now - Heaviness) * (1d - Math.Exp(-dt / AttackSeconds));
        else if (!IsPlaying || _sinceHeavy > HoldSeconds)
            Heaviness += (now - Heaviness) * (1d - Math.Exp(-dt / ReleaseSeconds));

        // What it hears, every few seconds, so the thresholds can be tuned from the log.
        _sinceReport += dt;
        if (IsPlaying && _sinceReport >= 3d)
        {
            _sinceReport = 0d;
            DebugLog.Write(
                $"auto effect: bpm={_tempo.Bpm:0} pulse={_tempo.Periodicity:0.00} punch={_punch:0.00} " +
                $"onsets/s={_onsets.PerSecond:0.0} heaviness={now:0.00} smoothed={Heaviness:0.00}");
        }
    }

    private void Listen(int bands, double dt)
    {
        if (_raw.Length != bands) _raw = new double[bands];

        bool live = IsPlaying && LevelSource is not null && LevelSource(_raw);
        if (!live) Array.Clear(_raw);

        SplitBands(_raw, out double bass, out double treble);

        _kick.Sensitivity = Sensitivity;
        _hat.Sensitivity = Sensitivity * 0.8d;
        _kick.Update(bass, dt);
        _hat.Update(treble, dt);

        bool beat = IsPlaying && _kick.Beat;
        bool hat = IsPlaying && _hat.Beat;
        _tempo.Update(BassOnset(bands), dt);
        _onsets.Update((beat ? 1 : 0) + (hat ? 1 : 0), dt);
        if (beat) _punch += (_kick.Strength - _punch) * 0.25d;
        _punch *= Math.Exp(-dt / 6d);
    }

    /// <summary>
    /// How much the bass's combined power rose since the last frame: the low bands'
    /// raw loudness added up as power, not as decibels band by band. Each narrow low
    /// band jitters by tens of decibels between spectrum updates, and adding up those
    /// jitters buried the kicks; their combined power moves with the kick. Zero while
    /// nothing plays.
    /// </summary>
    private double BassOnset(int bands)
    {
        if (_decibels.Length != bands) _decibels = new double[bands];
        if (!IsPlaying || DecibelSource is null || !DecibelSource(_decibels)) Array.Fill(_decibels, QuietDb);

        int low = Math.Clamp((int)Math.Ceiling(bands * 0.3d), Math.Min(2, bands), bands);
        double power = 0d;
        for (int i = 0; i < low; i++) power += Math.Pow(10d, Math.Max(QuietDb, _decibels[i]) / 10d);

        double rise = Math.Max(0d, power - _previousPower);
        _previousPower = power;
        return rise;
    }

    /// <summary>
    /// The kick from the low end of the spectrum, and the hats and snares from the top
    /// half.
    /// </summary>
    /// <remarks>
    /// The kick is the loudest of the lowest 30% of the bands, blended with their
    /// average, rather than an average leaning on the very bottom band: with few bands
    /// that bottom band can sit below the kick drum entirely and read zero, which
    /// flattens the bass until no kick ever stands out.
    /// </remarks>
    internal static void SplitBands(double[] raw, out double bass, out double treble)
    {
        int bands = raw.Length;
        if (bands == 0)
        {
            bass = treble = 0d;
            return;
        }

        int low = Math.Clamp((int)Math.Ceiling(bands * 0.3d), Math.Min(2, bands), bands);
        double peak = 0d, sum = 0d;
        for (int i = 0; i < low; i++)
        {
            double level = Math.Clamp(raw[i], 0d, 1d);
            peak = Math.Max(peak, level);
            sum += level;
        }
        bass = (0.7d * peak) + (0.3d * sum / low);

        int from = bands / 2;
        double top = 0d;
        for (int i = from; i < bands; i++) top += Math.Clamp(raw[i], 0d, 1d);
        treble = top / Math.Max(1, bands - from);
    }
}
