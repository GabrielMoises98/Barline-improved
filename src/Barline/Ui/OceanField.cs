using System.Windows;
using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// The deep sea drawn across the taskbar, lit only by what lives in it: plankton that
/// glows where the music under it peaks and flares as each kick runs through it,
/// jellyfish that pulse on the kick, a shoal now and then, bubbles rising from the kelp
/// along the bottom edge, light falling in from the surface, and the odd manta ray.
/// </summary>
/// <remarks>
/// <para>
/// Shown on its own as the Ocean style, or as the backdrop <see cref="BlendField"/> mixes
/// the beat effect over in place of the night sky. Like the sky it draws nothing but
/// light, so the icons still read through it, and it lays the spectrum along the taskbar
/// from bass on the left to treble on the right.
/// </para>
/// <para>
/// Drawn from scratch each frame in <see cref="OnRender"/>, at thirty frames a second
/// while playing and twenty while paused, as the sky is. The brushes are cached by color
/// and opacity, with the opacity baked in rather than pushed as a layer, so a frame
/// allocates little and nothing is drawn off-screen first.
/// </para>
/// </remarks>
internal sealed class OceanField : FrameworkElement, IBackdropEffect
{
    /// <summary>A speck of glowing plankton.</summary>
    private sealed class Mote
    {
        public double X, Y, Radius, Base, Rate, Phase, Drift, WanderRate, WanderSize;

        /// <summary>How strongly this one answers the music, so neighbors do not move in lockstep.</summary>
        public double Sensitivity = 1d;

        /// <summary>The flare a passing kick leaves, 0..1, fading on its own.</summary>
        public double Flare;

        public Color Hue;
    }

    private sealed class Jelly
    {
        public double X, Y, HomeX, HomeY, Size, Phase, Vy;

        /// <summary>How contracted the bell is, 0..1: one on a pulse, easing open again.</summary>
        public double Pulse;

        /// <summary>Seconds until it pulses of its own accord, and since it last did.</summary>
        public double Wait, SincePulse = double.MaxValue;

        public int Tentacles;
        public Color Hue;
    }

    private sealed class Fish
    {
        public double Dx, Dy, Phase, Length;
    }

    private sealed class Shoal
    {
        public readonly List<Fish> Fish = [];
        public double X, Y, Speed, Direction, Span, Phase;
    }

    private sealed class Bubble
    {
        public double X, Y, Radius, Speed, Phase, Age;
    }

    private sealed class Blade
    {
        public double X, Height, Phase, Lean;
    }

    private sealed class Ray
    {
        public double X, Width, Phase;
    }

    /// <summary>A kick running out through the water, lighting up the plankton it passes.</summary>
    private sealed class Ripple
    {
        public double X, Age, Strength;
    }

    private sealed class Manta
    {
        public double X, Y, Speed, Direction, Span, Phase;
    }

    /// <summary>The blues and greens real bioluminescence glows in, with the odd violet.</summary>
    private static readonly (Color Color, double Share)[] MoteHues =
    [
        (Color.FromRgb(90, 225, 255), 0.40d),
        (Color.FromRgb(80, 255, 205), 0.30d),
        (Color.FromRgb(115, 165, 255), 0.22d),
        (Color.FromRgb(190, 145, 255), 0.08d),
    ];

    private static readonly Color[] JellyHues =
    [
        Color.FromRgb(255, 150, 225),
        Color.FromRgb(175, 150, 255),
        Color.FromRgb(120, 225, 255),
    ];

    private static readonly Color KelpHue = Color.FromRgb(70, 220, 170);
    private static readonly Color RayHue = Color.FromRgb(150, 215, 255);
    private static readonly Color BubbleHue = Color.FromRgb(215, 245, 255);
    private static readonly Color FishHue = Color.FromRgb(185, 235, 255);
    private static readonly Color MantaHue = Color.FromRgb(130, 190, 255);

    /// <summary>Where along each blade of kelp its floats sit, from root to tip.</summary>
    private static readonly double[] FloatsAt = [0.55d, 0.85d];

    /// <summary>The hue the sea's own colors are built around: the cyan of bioluminescence.</summary>
    private const double HomeHue = 190d;

    /// <summary>How far, at most, a color keeps its own distance from the cover's hue when following it.</summary>
    private const double HueSpread = 40d;

    /// <summary>How fast a kick runs out through the water, in pixels a second, and for how long.</summary>
    private const double RippleSpeed = 560d, RippleLife = 1.2d;

    private const int MaxRipples = 4;
    private const int MaxBubbles = 60;

    /// <summary>The shortest gap between two pulses of one jellyfish, however fast the kick.</summary>
    private const double PulseInterval = 0.35d;

    /// <summary>How many opacity steps cached brushes are built for.</summary>
    private const int AlphaSteps = 24;

    /// <summary>How many brushes each cache holds before it starts again.</summary>
    private const int MaxCached = 2048;

    private readonly Random _random = new();
    private readonly List<Mote> _motes = [];
    private readonly List<Jelly> _jellies = [];
    private readonly List<Bubble> _bubbles = [];
    private readonly List<Blade> _blades = [];
    private readonly List<Ray> _rays = [];
    private readonly List<Ripple> _ripples = [];
    private Shoal? _shoal;
    private Manta? _manta;

    private readonly Dictionary<(Color, int), Brush> _glowBrushes = [];
    private readonly Dictionary<(Color, int), Brush> _haloBrushes = [];
    private readonly Dictionary<(Color, int), Brush> _dotBrushes = [];
    private readonly Dictionary<(Color, int), Brush> _rayBrushes = [];
    private readonly Dictionary<(Color, int), Brush> _bellBrushes = [];
    private readonly Dictionary<(Color, int), Pen> _bladePens = [];
    private readonly Dictionary<(Color, int), Pen> _bladeHaloPens = [];
    private readonly Dictionary<(Color, int), Pen> _tentaclePens = [];
    private readonly Dictionary<(Color, int), Pen> _outlinePens = [];
    private readonly Dictionary<(Color, int), Pen> _ringPens = [];

    private double[] _raw = [];
    private double[] _levels = [];
    private double _bass, _bassAverage, _beat, _previousBeat, _treble;
    private double _time, _sinceDraw, _sinceRipple = double.MaxValue, _bubbleBudget;
    private Color _tint = Colors.White;
    private double _tintR = 255d, _tintG = 255d, _tintB = 255d, _tintHue;
    private bool _plain = true;

    /// <summary>The sea's own colors turned to the cover's hue, for the tint they were turned for.</summary>
    private readonly Dictionary<Color, Color> _lit = [];
    private Color _litFor;
    private TimeSpan _lastFrame;
    private bool _running;

    // Each passing thing has a clock that fills at its rate and fires it when full, as
    // the sky's do, so a rate changed mid-wait takes effect at once.
    private double _shoalClock = 0.75d, _mantaClock = 0.3d;
    private double _shoalDue = 1d, _mantaDue = 1d;

    public OceanField()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, _) => Populate();
    }

    // ---- Inputs ------------------------------------------------------------

    /// <summary>Fills an array with spectrum levels, 0..1, bass first. False when there are none.</summary>
    public Func<double[], bool>? LevelSource { get; set; }

    /// <summary>How many bands the spectrum currently has.</summary>
    public Func<int>? BandCount { get; set; }

    /// <summary>
    /// The color to turn toward when following the cover: <see cref="AlbumColor.ForEffects"/>.
    /// The silver-white it gives for a colorless cover, or for none, leaves the sea its own colors.
    /// </summary>
    public Func<Color?>? TintSource { get; set; }

    public bool IsPlaying { get; set; }

    private int _density = 6, _jellyCount = 3, _kelpCount = 3, _shaftCount = 4;

    /// <summary>Specks of plankton per 100 logical pixels. Zero for none.</summary>
    public int Density
    {
        get => _density;
        set
        {
            if (_density == value) return;
            _density = value;
            PopulateMotes();
        }
    }

    /// <summary>Jellyfish hanging in the empty stretches. Zero for none.</summary>
    public int JellyCount
    {
        get => _jellyCount;
        set
        {
            if (_jellyCount == value) return;
            _jellyCount = value;
            PopulateJellies();
        }
    }

    /// <summary>Clumps of kelp along the bottom edge. Zero for none.</summary>
    public int KelpCount
    {
        get => _kelpCount;
        set
        {
            if (_kelpCount == value) return;
            _kelpCount = value;
            PopulateKelp();
        }
    }

    /// <summary>Shafts of light falling in from the surface. Zero for none.</summary>
    public int ShaftCount
    {
        get => _shaftCount;
        set
        {
            if (_shaftCount == value) return;
            _shaftCount = value;
            PopulateShafts();
        }
    }

    /// <summary>
    /// How lively the bubbles are, 0..1: one half is the sea's own trickle, one twice it.
    /// Zero for none, the strings the kelp lets go on the kick included.
    /// </summary>
    public double BubbleAmount { get; set; } = 0.5d;

    /// <summary>How much the music moves the sea, 0..1.</summary>
    public double Reactivity { get; set; } = 0.7d;

    /// <summary>Overall brightness, 0..1.</summary>
    public double Brightness { get; set; } = 0.8d;

    /// <summary>Lean the sea's colors toward the cover's, rather than keep its own blues and greens.</summary>
    public bool Tint { get; set; } = true;

    /// <summary>How many shoals to expect in ten minutes. Zero for none.</summary>
    public double ShoalRate { get; set; } = 14d;

    /// <summary>How many manta rays to expect in ten minutes. Zero for none.</summary>
    public double MantaRate { get; set; } = 3d;

    // ---- Frame loop --------------------------------------------------------

    public void Start()
    {
        if (_running) return;
        _running = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args || args.RenderingTime == _lastFrame) return;

        double dt = _lastFrame == TimeSpan.Zero
            ? 1d / 60d
            : Math.Clamp((args.RenderingTime - _lastFrame).TotalSeconds, 1d / 240d, 0.25d);
        _lastFrame = args.RenderingTime;

        Update(dt);

        // Thirty frames a second while playing, twenty while the sea only drifts: each
        // frame redraws a whole taskbar's width on every monitor.
        _sinceDraw += dt;
        double frame = IsPlaying ? 1d / 30d : 1d / 20d;
        if (_sinceDraw < frame - 0.004d) return;
        _sinceDraw = 0d;

        InvalidateVisual();
    }

    /// <summary>The cover's color as the sea has eased to it so far. For the tests.</summary>
    internal Color CurrentTint => _tint;

    /// <summary>Moves everything on by <paramref name="dt"/> seconds. Called every frame, and by the tests directly.</summary>
    internal void Update(double dt)
    {
        _time += dt;
        _sinceRipple += dt;

        UpdateLevels(dt);
        UpdateTint(dt);

        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        // The current runs a little quicker with the bass, as the sky drifts.
        double pace = IsPlaying ? 1d + (Reactivity * _bass * 1.5d) : 0.6d;

        bool onset = IsPlaying && _beat > 0.6d && _previousBeat <= 0.6d;
        if (onset) OnKick(width, height);

        UpdateRipples(dt);
        UpdateMotes(dt, pace, width);
        UpdateJellies(dt);
        UpdateShoal(dt, pace, width, height);
        UpdateBubbles(dt, height);
        UpdateManta(dt, width, height);
    }

    private void UpdateLevels(double dt)
    {
        int bands = Math.Max(1, BandCount?.Invoke() ?? 1);
        if (_raw.Length != bands) _raw = new double[bands];
        if (_levels.Length != bands) _levels = new double[bands];

        bool live = IsPlaying && LevelSource is not null && LevelSource(_raw);
        if (!live) Array.Clear(_raw);

        double attack = Ease(dt, 0.04d);
        double decay = Ease(dt, 0.30d);

        for (int i = 0; i < bands; i++)
        {
            double target = Math.Clamp(_raw[i], 0d, 1d);
            _levels[i] += (target - _levels[i]) * (target > _levels[i] ? attack : decay);
        }

        // A kick is the bass jumping above its own recent average, as the sky hears it.
        int low = Math.Max(1, bands / 4);
        double bass = 0d;
        for (int i = 0; i < low; i++) bass += Math.Clamp(_raw[i], 0d, 1d);
        bass /= low;

        _bass += (bass - _bass) * Ease(dt, 0.12d);
        _bassAverage += (bass - _bassAverage) * Ease(dt, 0.45d);

        double hit = Math.Clamp((bass - _bassAverage) * 5d, 0d, 1d);
        _previousBeat = _beat;
        _beat += (hit - _beat) * Ease(dt, hit > _beat ? 0.025d : 0.22d);

        // The top half, for the bubbles.
        int from = bands / 2;
        double top = 0d;
        for (int i = from; i < bands; i++) top += Math.Clamp(_raw[i], 0d, 1d);
        top /= Math.Max(1, bands - from);
        _treble += (top - _treble) * Ease(dt, 0.2d);
    }

    private void UpdateTint(double dt)
    {
        Color target = Tint && TintSource?.Invoke() is { } color ? color : Colors.White;
        double k = Ease(dt, 0.5d);

        // Eased in floating point: in whole steps, a frame's share of the last few shades
        // rounds to nothing, and the tint would stop short of the cover's color.
        static double Step(double from, byte to, double k)
        {
            double next = from + ((to - from) * k);
            return Math.Abs(to - next) < 0.5d ? to : next;
        }

        _tintR = Step(_tintR, target.R, k);
        _tintG = Step(_tintG, target.G, k);
        _tintB = Step(_tintB, target.B, k);
        _tint = Color.FromRgb((byte)Math.Round(_tintR), (byte)Math.Round(_tintG), (byte)Math.Round(_tintB));

        // White, or the silver of a colorless cover, leaves the sea its own colors.
        var (hue, saturation, _) = ColorMath.ToHsl(_tint);
        _plain = saturation < 0.18d || (_tint.R > 225 && _tint.G > 225 && _tint.B > 225);
        _tintHue = hue;
    }

    /// <summary>The spectrum level under a point, 0..1 across the width.</summary>
    private double LevelAt(double fraction)
    {
        int n = _levels.Length;
        if (n == 0) return 0d;
        if (n == 1) return _levels[0];

        double position = Math.Clamp(fraction, 0d, 1d) * (n - 1);
        int i = (int)position;
        if (i >= n - 1) return _levels[n - 1];

        double t = position - i;
        return _levels[i] + ((_levels[i + 1] - _levels[i]) * t);
    }

    /// <summary>
    /// How hard the band under a point is peaking, 0..1: nothing until its level is past
    /// halfway, then rising steeply, as the sky measures it.
    /// </summary>
    private double PeakAt(double x)
    {
        double level = LevelAt(x / Math.Max(1d, ActualWidth));
        double over = Math.Clamp((level - 0.5d) / 0.5d, 0d, 1d);
        return over * Math.Sqrt(over);
    }

    // ---- The kick ----------------------------------------------------------

    private void OnKick(double width, double height)
    {
        double strength = Math.Clamp(_beat, 0.4d, 1d);

        // Runs out from where the music is loudest, a few a second at most.
        if (_sinceRipple >= 0.3d)
        {
            if (_ripples.Count >= MaxRipples) _ripples.RemoveAt(0);
            _ripples.Add(new Ripple { X = LoudSpot(width), Strength = strength });
            _sinceRipple = 0d;
        }

        // Every jellyfish pulses with it, each a moment apart, so they swim rather than blink.
        foreach (var jelly in _jellies) jelly.Wait = Math.Min(jelly.Wait, Next(0d, 0.15d));

        // And now and then the kelp lets go a string of bubbles.
        if (_blades.Count > 0 && _random.NextDouble() < Math.Clamp(BubbleAmount, 0d, 1d) * Reactivity)
        {
            var blade = _blades[_random.Next(_blades.Count)];
            int count = _random.Next(2, 5);
            for (int i = 0; i < count; i++) AddBubble(blade.X + Next(-3d, 3d), height + 2d + (i * 4d));
        }
    }

    /// <summary>A point along the taskbar where the spectrum is loud, from a few picked at random.</summary>
    private double LoudSpot(double width)
    {
        double best = Next(0d, width), loudest = -1d;

        for (int i = 0; i < 6; i++)
        {
            double x = Next(0d, width);
            double level = LevelAt(x / width);
            if (level <= loudest) continue;

            best = x;
            loudest = level;
        }

        return best;
    }

    // ---- Motion ------------------------------------------------------------

    private void UpdateRipples(double dt)
    {
        for (int i = _ripples.Count - 1; i >= 0; i--)
        {
            _ripples[i].Age += dt;
            if (_ripples[i].Age >= RippleLife) _ripples.RemoveAt(i);
        }
    }

    private void UpdateMotes(double dt, double pace, double width)
    {
        double fade = Math.Exp(-dt / 0.5d);
        double react = Math.Clamp(Reactivity, 0d, 1d);

        foreach (var mote in _motes)
        {
            mote.X += mote.Drift * pace * dt;
            if (mote.X < -10d) mote.X += width + 20d;
            else if (mote.X > width + 10d) mote.X -= width + 20d;

            mote.Flare *= fade;

            // Each kick lights the plankton as its two fronts pass, as disturbed plankton does.
            foreach (var ripple in _ripples)
            {
                double reach = ripple.Age * RippleSpeed;
                double off = Math.Abs(Math.Abs(mote.X - ripple.X) - reach);
                if (off >= 28d) continue;

                double left = 1d - (ripple.Age / RippleLife);
                double flare = (1d - (off / 28d)) * ripple.Strength * left * (0.35d + (0.65d * react));
                if (flare > mote.Flare) mote.Flare = flare;
            }
        }
    }

    private void UpdateJellies(double dt)
    {
        foreach (var jelly in _jellies)
        {
            jelly.SincePulse += dt;
            jelly.Wait -= dt;

            if (jelly.Wait <= 0d && jelly.SincePulse >= PulseInterval)
            {
                // A pulse pushes it up; then it drifts back down to where it hangs.
                jelly.Pulse = 1d;
                jelly.Vy = -(5d + (9d * Math.Clamp(Reactivity, 0d, 1d)));
                jelly.SincePulse = 0d;

                // Between kicks, and with nothing playing, it still swims on its own.
                jelly.Wait = IsPlaying ? Next(2.5d, 4.5d) : Next(4d, 7d);
            }

            jelly.Pulse *= Math.Exp(-dt / 0.28d);
            jelly.Y += jelly.Vy * dt;
            jelly.Vy *= Math.Exp(-dt / 0.5d);
            jelly.Y += (jelly.HomeY - jelly.Y) * Ease(dt, 2.2d);
            jelly.Y = Math.Clamp(jelly.Y, 2d, jelly.HomeY + 3d);
            jelly.X = jelly.HomeX + (Math.Sin((_time * 0.07d) + jelly.Phase) * 14d);
        }
    }

    private void UpdateShoal(double dt, double pace, double width, double height)
    {
        if (_shoal is { } shoal)
        {
            shoal.X += shoal.Direction * shoal.Speed * pace * dt;

            bool gone = shoal.Direction > 0d ? shoal.X - shoal.Span > width + 20d : shoal.X + shoal.Span < -20d;
            if (gone) _shoal = null;
            return;
        }

        if (Due(ref _shoalClock, ref _shoalDue, ShoalRate, dt)) SpawnShoal(width, height);
    }

    private void SpawnShoal(double width, double height)
    {
        if (height < 20d) return;

        double direction = _random.Next(2) == 0 ? -1d : 1d;
        double span = Next(50d, 90d);

        var shoal = new Shoal
        {
            Direction = direction,
            Span = span,
            X = direction > 0d ? -span : width + span,
            Y = height * Next(0.38d, 0.62d),
            Speed = Next(60d, 110d),
            Phase = Next(0d, Math.Tau),
        };

        // Clumped toward the middle, the way a shoal holds together.
        int count = _random.Next(7, 14);
        for (int i = 0; i < count; i++)
        {
            shoal.Fish.Add(new Fish
            {
                Dx = (Next(-0.5d, 0.5d) + Next(-0.5d, 0.5d)) * span * 0.6d,
                Dy = (Next(-0.5d, 0.5d) + Next(-0.5d, 0.5d)) * height * 0.32d,
                Phase = Next(0d, Math.Tau),
                Length = Next(4.5d, 6.5d),
            });
        }

        _shoal = shoal;
    }

    private void UpdateBubbles(double dt, double height)
    {
        for (int i = _bubbles.Count - 1; i >= 0; i--)
        {
            var b = _bubbles[i];
            b.Age += dt;
            b.Y -= b.Speed * dt;
            if (b.Y < -b.Radius * 2d) _bubbles.RemoveAt(i);
        }

        // A steady trickle, livelier while the top end is busy.
        double lively = Math.Clamp(BubbleAmount, 0d, 1d) * 2d;
        _bubbleBudget += dt * lively * (IsPlaying ? 0.35d + (Reactivity * _treble * 2.5d) : 0.12d);
        while (_bubbleBudget >= 1d)
        {
            _bubbleBudget -= 1d;
            double x = _blades.Count > 0 && _random.NextDouble() < 0.7d
                ? _blades[_random.Next(_blades.Count)].X + Next(-3d, 3d)
                : Next(0d, ActualWidth);
            AddBubble(x, height + 2d);
        }
    }

    private void AddBubble(double x, double y)
    {
        if (_bubbles.Count >= MaxBubbles) return;

        double radius = Math.Pow(_random.NextDouble(), 1.5d) * 1.5d + 0.7d;
        _bubbles.Add(new Bubble
        {
            X = x,
            Y = y,
            Radius = radius,
            // Bigger bubbles rise faster.
            Speed = Next(12d, 18d) + (radius * 7d),
            Phase = Next(0d, Math.Tau),
        });
    }

    private void UpdateManta(double dt, double width, double height)
    {
        if (_manta is { } manta)
        {
            manta.X += manta.Direction * manta.Speed * dt;

            bool gone = manta.Direction > 0d ? manta.X - manta.Span > width : manta.X + manta.Span < 0d;
            if (gone) _manta = null;
            return;
        }

        if (!Due(ref _mantaClock, ref _mantaDue, MantaRate, dt) || height < 24d) return;

        double direction = _random.Next(2) == 0 ? -1d : 1d;
        double span = Math.Min(32d, height * 0.66d);

        _manta = new Manta
        {
            Direction = direction,
            Span = span,
            X = direction > 0d ? -span : width + span,
            Y = height * Next(0.45d, 0.55d),
            Speed = Next(28d, 42d),
            Phase = Next(0d, Math.Tau),
        };
    }

    /// <summary>
    /// Advances a rate clock and says whether it has just come due, choosing the next
    /// due point a little early or late so arrivals do not tick like a metronome.
    /// </summary>
    private bool Due(ref double clock, ref double due, double perTenMinutes, double dt)
    {
        if (perTenMinutes <= 0d) return false;

        clock += dt * perTenMinutes / 600d;
        if (clock < due) return false;

        clock = 0d;
        due = Next(0.5d, 1.5d);
        return true;
    }

    // ---- Population --------------------------------------------------------

    private double Next(double min, double max) => min + (_random.NextDouble() * (max - min));

    private Color RandomMoteHue()
    {
        double roll = _random.NextDouble();
        foreach (var (color, share) in MoteHues)
        {
            if (roll < share) return color;
            roll -= share;
        }
        return MoteHues[0].Color;
    }

    /// <summary>
    /// The usually empty stretches of the taskbar, as the sky has them: between the
    /// widget and the centered icons, and between the icons and the tray.
    /// </summary>
    private (double From, double To)[] EmptyZones()
    {
        double width = ActualWidth;
        return
        [
            (Math.Min(320d, width * 0.2d), width * 0.40d),
            (width * 0.62d, width * 0.86d),
        ];
    }

    /// <summary>
    /// A center for something <paramref name="span"/> wide inside an empty zone, kept
    /// <paramref name="apart"/> from those already in <paramref name="taken"/> if it can be.
    /// </summary>
    private double EmptySpot(double span, List<double> taken, double apart)
    {
        var zones = EmptyZones();
        double best = 0d, bestGap = double.MinValue;

        for (int attempt = 0; attempt < 24; attempt++)
        {
            var (from, to) = zones[_random.Next(zones.Length)];
            double low = from + (span / 2d), high = to - (span / 2d);
            double x = high > low ? Next(low, high) : (from + to) / 2d;

            double gap = double.MaxValue;
            foreach (double other in taken) gap = Math.Min(gap, Math.Abs(x - other));

            if (gap >= apart) { best = x; break; }
            if (gap > bestGap) { best = x; bestGap = gap; }
        }

        taken.Add(best);
        return best;
    }

    private void Populate()
    {
        _bubbles.Clear();
        _ripples.Clear();

        PopulateMotes();
        PopulateShafts();
        PopulateKelp();
        PopulateJellies();
    }

    private void PopulateMotes()
    {
        double width = ActualWidth, height = ActualHeight;
        _motes.Clear();
        if (width <= 0 || height <= 0) return;

        int count = (int)Math.Round(width / 100d * _density);
        for (int i = 0; i < count; i++)
        {
            double radius = Math.Pow(_random.NextDouble(), 2.5d) * 0.9d + 0.35d;
            _motes.Add(new Mote
            {
                X = Next(0d, width),
                Y = Next(2d, height - 2d),
                Radius = radius,
                Base = Next(0.15d, 0.6d),
                Rate = Next(0.4d, 1.4d),
                Phase = Next(0d, Math.Tau),
                // The current carries them right, the nearer, bigger ones faster.
                Drift = (1d + (radius * 4d)) * Next(0.7d, 1.3d),
                WanderRate = Next(0.2d, 0.6d),
                WanderSize = Next(0.5d, 2d),
                Sensitivity = Next(0.85d, 1.15d),
                Hue = RandomMoteHue(),
            });
        }
    }

    /// <summary>Shafts of light spread evenly along the taskbar, each a little off its mark.</summary>
    private void PopulateShafts()
    {
        double width = ActualWidth;
        _rays.Clear();
        if (width <= 0) return;

        for (int i = 0; i < _shaftCount; i++)
        {
            _rays.Add(new Ray
            {
                X = (i + Next(0.2d, 0.8d)) * width / _shaftCount,
                Width = Next(20d, 46d),
                Phase = Next(0d, Math.Tau),
            });
        }
    }

    /// <summary>Kelp in clumps along the bottom, in the empty stretches so it never grows over an icon.</summary>
    private void PopulateKelp()
    {
        double width = ActualWidth, height = ActualHeight;
        _blades.Clear();
        if (width < 400d || height < 20d) return;

        var taken = new List<double>();
        for (int c = 0; c < _kelpCount; c++)
        {
            double at = EmptySpot(24d, taken, 60d);
            int blades = _random.Next(2, 5);
            for (int b = 0; b < blades; b++)
            {
                _blades.Add(new Blade
                {
                    X = at + Next(-9d, 9d),
                    Height = height * Next(0.45d, 0.85d),
                    Phase = Next(0d, Math.Tau),
                    Lean = Next(-0.25d, 0.25d),
                });
            }
        }
    }

    /// <summary>The jellyfish, hanging in the empty stretches so none of them sits over an icon.</summary>
    private void PopulateJellies()
    {
        double width = ActualWidth, height = ActualHeight;
        _jellies.Clear();
        if (width < 400d || height < 20d) return;

        double size = Math.Clamp(height * 0.19d, 6d, 11d);
        double lowest = Math.Max(4d, height - (size * 0.95d) - (size * 1.9d) - 3d);
        var spaced = new List<double>();
        for (int i = 0; i < _jellyCount; i++)
        {
            double y = Next(Math.Min(4d, lowest), lowest);
            double x = EmptySpot(size * 3d, spaced, 90d);
            _jellies.Add(new Jelly
            {
                X = x,
                HomeX = x,
                Y = y,
                HomeY = y,
                Size = size * Next(0.8d, 1.1d),
                Phase = Next(0d, Math.Tau),
                Wait = Next(0.5d, 4d),
                Tentacles = _random.Next(3, 6),
                Hue = JellyHues[_random.Next(JellyHues.Length)],
            });
        }
    }

    // ---- Drawing -----------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        double react = Math.Clamp(Reactivity, 0d, 1d);
        double light = Math.Clamp(Brightness, 0d, 1d);

        DrawRays(dc, height, react, light);
        if (_manta is { } manta) DrawManta(dc, manta, width, react, light);
        DrawKelp(dc, width, height, react, light);

        foreach (var mote in _motes) DrawMote(dc, mote, width, react, light);

        if (_shoal is { } shoal) DrawShoal(dc, shoal, width, height, react, light);
        foreach (var jelly in _jellies) DrawJelly(dc, jelly, react, light);
        DrawBubbles(dc, light);
    }

    /// <summary>
    /// One of the sea's own colors, turned to the cover's hue when following it. Each keeps
    /// its own saturation and lightness, and its distance from the sea's cyan up to
    /// <see cref="HueSpread"/>, so pink jellyfish over blue plankton stay apart around any
    /// cover. Mixing toward the cover instead would wash a cyan sea gray under an orange one.
    /// </summary>
    private Color Lit(Color own)
    {
        if (_plain) return own;

        if (_litFor != _tint)
        {
            _lit.Clear();
            _litFor = _tint;
        }

        if (_lit.TryGetValue(own, out var turned)) return turned;

        var (hue, saturation, lightness) = ColorMath.ToHsl(own);
        double offset = Math.Clamp(((hue - HomeHue + 540d) % 360d) - 180d, -HueSpread, HueSpread);
        var color = ColorMath.FromHsl(_tintHue + offset, saturation, lightness);

        // Quantized, so a tint easing in rebuilds the brushes a handful of times rather
        // than every frame.
        static byte Q(byte c) => (byte)Math.Min(255d, Math.Round(c / 8d) * 8d);
        return _lit[own] = Color.FromRgb(Q(color.R), Q(color.G), Q(color.B));
    }

    /// <summary>Light falling in from the surface: slanted shafts that sway, and swell with the bass.</summary>
    private void DrawRays(DrawingContext dc, double height, double react, double light)
    {
        var color = Lit(RayHue);
        double slant = height * 0.5d;

        foreach (var ray in _rays)
        {
            double x = ray.X + (Math.Sin((_time * 0.06d) + ray.Phase) * 30d);
            double breathe = 0.5d + (0.5d * Math.Sin((_time * 0.3d) + (ray.Phase * 1.7d)));

            // Faint: a hint of the surface far above, not a spotlight.
            double strength = (0.035d + (0.03d * breathe) + (react * ((0.05d * _bass) + (0.06d * PeakAt(x))))) * light;
            if (RayBrush(color, strength) is not { } brush) continue;

            double top = ray.Width / 2d, bottom = ray.Width * 0.75d;
            var shaft = new StreamGeometry();
            using (var g = shaft.Open())
            {
                g.BeginFigure(new Point(x - top, 0d), isFilled: true, isClosed: true);
                g.LineTo(new Point(x + top, 0d), isStroked: false, isSmoothJoin: false);
                g.LineTo(new Point(x + slant + bottom, height), isStroked: false, isSmoothJoin: false);
                g.LineTo(new Point(x + slant - bottom, height), isStroked: false, isSmoothJoin: false);
            }
            shaft.Freeze();

            dc.DrawGeometry(brush, null, shaft);
        }
    }

    private void DrawMote(DrawingContext dc, Mote mote, double width, double react, double light)
    {
        double level = LevelAt(mote.X / width) * mote.Sensitivity;
        double hit = PeakAt(mote.X) * mote.Sensitivity;

        // A slow breathing glow rather than a twinkle.
        double breathe = 0.5d + (0.5d * Math.Sin((_time * mote.Rate) + mote.Phase));
        double glow = Math.Clamp(
            (mote.Base * (0.45d + (0.55d * breathe)) * (1d - (react * 0.3d))) + (react * ((level * 0.2d) + (hit * 0.8d))) + mote.Flare,
            0d, 1d);

        double opacity = glow * light;
        if (opacity < 0.02d) return;

        var color = Lit(mote.Hue);
        double lift = Math.Max(hit * react, mote.Flare);
        double radius = mote.Radius * (1d + (lift * 0.9d));

        var at = new Point(
            mote.X + (Math.Sin((_time * mote.WanderRate * 0.7d) + mote.Phase) * 1.5d),
            mote.Y + (Math.Sin((_time * mote.WanderRate) + (mote.Phase * 1.3d)) * mote.WanderSize) - (react * hit * 1.5d));

        if (GlowBrush(color, opacity) is { } halo)
        {
            double reach = radius * (3.5d + (2.5d * lift));
            dc.DrawEllipse(halo, null, at, reach, reach);
        }

        if (DotBrush(Whiter(color, 0.6d), opacity) is { } core)
            dc.DrawEllipse(core, null, at, radius * 0.6d, radius * 0.6d);
    }

    /// <summary>Kelp along the bottom edge: glowing blades that sway, beaded with floats, lit by the music under them.</summary>
    private void DrawKelp(DrawingContext dc, double width, double height, double react, double light)
    {
        var color = Lit(KelpHue);

        foreach (var blade in _blades)
        {
            double level = LevelAt(blade.X / width);
            double hit = PeakAt(blade.X);
            double strength = Math.Clamp((0.3d + (react * ((0.25d * level) + (0.55d * hit)))) * light, 0d, 1d);
            if (strength < 0.02d) continue;

            // Swaying from the root, most at the tip, a little harder with the bass.
            double sway = (Math.Sin((_time * 0.55d) + blade.Phase) * 4d)
                + (Math.Sin((_time * 1.3d) + (blade.Phase * 2d)) * 1.2d)
                + (blade.Lean * blade.Height * 0.3d)
                + (react * _bass * 3d * Math.Sin(blade.Phase));

            var root = new Point(blade.X, height + 1d);
            var c1 = new Point(blade.X + (sway * 0.1d), height - (blade.Height * 0.35d));
            var c2 = new Point(blade.X + (sway * 0.6d), height - (blade.Height * 0.75d));
            var tip = new Point(blade.X + sway, height - blade.Height);

            var stem = new StreamGeometry();
            using (var g = stem.Open())
            {
                g.BeginFigure(root, isFilled: false, isClosed: false);
                g.BezierTo(c1, c2, tip, isStroked: true, isSmoothJoin: true);
            }
            stem.Freeze();

            if (BladeHaloPen(color, strength * 0.3d) is { } haze) dc.DrawGeometry(null, haze, stem);
            if (BladePen(color, strength) is { } line) dc.DrawGeometry(null, line, stem);

            // Two floats along it, brightest when the band under it peaks.
            foreach (double t in FloatsAt)
            {
                var bead = Bezier(root, c1, c2, tip, t);
                double r = 1.1d + (react * hit * 0.8d);
                if (GlowBrush(color, strength) is { } glow) dc.DrawEllipse(glow, null, bead, r * 3d, r * 3d);
                if (DotBrush(Whiter(color, 0.5d), strength) is { } core) dc.DrawEllipse(core, null, bead, r * 0.6d, r * 0.6d);
            }
        }
    }

    private void DrawShoal(DrawingContext dc, Shoal shoal, double width, double height, double react, double light)
    {
        var color = Lit(FishHue);
        double d = shoal.Direction;

        foreach (var fish in shoal.Fish)
        {
            double x = shoal.X + (d * fish.Dx) + (Math.Sin((_time * 1.1d) + fish.Phase) * 3d);
            double y = shoal.Y + fish.Dy
                + (Math.Sin((_time * 0.5d) + shoal.Phase) * height * 0.08d)
                + (Math.Sin((_time * 2.6d) + fish.Phase) * 0.8d);
            if (x < -fish.Length * 2d || x > width + (fish.Length * 2d)) continue;

            double alpha = Math.Clamp((0.45d + (react * 0.55d * PeakAt(x))) * light, 0d, 1d);
            if (alpha < 0.02d) continue;

            double half = fish.Length / 2d;
            var body = new Point(x, y);

            if (HaloBrush(color, alpha * 0.35d) is { } glow)
                dc.DrawEllipse(glow, null, body, fish.Length * 1.1d, fish.Length * 0.6d);

            if (DotBrush(color, alpha) is not { } fill) continue;

            dc.DrawEllipse(fill, null, body, half, fish.Length * 0.2d);

            // A forked tail behind it, flicking as it swims.
            double wag = Math.Sin((_time * 9d) + fish.Phase) * 0.5d;
            double baseX = x - (d * half * 0.85d);
            double endX = x - (d * (half + (fish.Length * 0.35d)));

            var tail = new StreamGeometry();
            using (var g = tail.Open())
            {
                g.BeginFigure(new Point(baseX, y), isFilled: true, isClosed: true);
                g.LineTo(new Point(endX, y - (fish.Length * 0.22d) + wag), isStroked: false, isSmoothJoin: false);
                g.LineTo(new Point(endX, y + (fish.Length * 0.22d) + wag), isStroked: false, isSmoothJoin: false);
            }
            tail.Freeze();
            dc.DrawGeometry(fill, null, tail);
        }
    }

    /// <summary>
    /// A jellyfish: a glowing bell that squeezes in on a pulse, with tentacles trailing
    /// below that swing slowly and stretch out as it rises.
    /// </summary>
    private void DrawJelly(DrawingContext dc, Jelly jelly, double react, double light)
    {
        var color = Lit(jelly.Hue);
        double glow = Math.Clamp((0.42d + (react * ((0.5d * jelly.Pulse) + (0.35d * PeakAt(jelly.X))))) * light, 0d, 1d);
        if (glow < 0.02d) return;

        double x = jelly.X, top = jelly.Y;
        double w = jelly.Size * (1d - (0.22d * jelly.Pulse));
        double h = jelly.Size * (0.85d + (0.25d * jelly.Pulse));
        double rim = top + h;

        if (HaloBrush(color, glow * 0.45d) is { } halo)
            dc.DrawEllipse(halo, null, new Point(x, top + (h * 0.55d)), w * 2.4d, h * 2d);

        // Tentacles first, so the bell sits over where they join it.
        double rising = Math.Clamp(-jelly.Vy / 10d, 0d, 1d);
        double length = jelly.Size * (1.6d + (0.35d * rising));
        const int Segments = 6;

        var tentacles = new StreamGeometry();
        using (var g = tentacles.Open())
        {
            for (int i = 0; i < jelly.Tentacles; i++)
            {
                double along = jelly.Tentacles == 1 ? 0.5d : (double)i / (jelly.Tentacles - 1);
                double rootX = x - (w * 0.6d) + (w * 1.2d * along);

                g.BeginFigure(new Point(rootX, rim - (h * 0.15d)), isFilled: false, isClosed: false);
                for (int k = 1; k <= Segments; k++)
                {
                    double swing = Math.Sin((_time * 2.2d) + (i * 0.9d) - (k * 0.7d) + jelly.Phase) * (0.4d + (k * 0.35d));
                    g.LineTo(new Point(rootX + swing, rim + (length * k / Segments)), isStroked: true, isSmoothJoin: true);
                }
            }
        }
        tentacles.Freeze();
        if (TentaclePen(color, glow * 0.7d) is { } strands) dc.DrawGeometry(null, strands, tentacles);

        var bell = new StreamGeometry();
        using (var g = bell.Open())
        {
            g.BeginFigure(new Point(x - w, rim), isFilled: true, isClosed: true);
            g.BezierTo(new Point(x - w, rim - (h * 0.75d)), new Point(x - (w * 0.55d), top), new Point(x, top), isStroked: true, isSmoothJoin: true);
            g.BezierTo(new Point(x + (w * 0.55d), top), new Point(x + w, rim - (h * 0.75d)), new Point(x + w, rim), isStroked: true, isSmoothJoin: true);
            g.QuadraticBezierTo(new Point(x, rim - (h * 0.3d)), new Point(x - w, rim), isStroked: true, isSmoothJoin: true);
        }
        bell.Freeze();

        dc.DrawGeometry(BellBrush(color, glow), OutlinePen(Whiter(color, 0.3d), glow), bell);
    }

    private void DrawBubbles(DrawingContext dc, double light)
    {
        var color = Lit(BubbleHue);

        foreach (var b in _bubbles)
        {
            // In gently as it leaves the kelp, out again as it nears the surface.
            double alpha = 0.55d * light * Math.Clamp(b.Age / 0.3d, 0d, 1d) * Math.Clamp(b.Y / 6d, 0d, 1d);
            if (RingPen(color, alpha) is not { } ring) continue;

            var at = new Point(b.X + (Math.Sin((b.Age * 3.2d) + b.Phase) * 1.3d), b.Y);
            dc.DrawEllipse(null, ring, at, b.Radius, b.Radius);

            if (b.Radius > 1.2d && DotBrush(Whiter(color, 0.6d), alpha) is { } shine)
                dc.DrawEllipse(shine, null, new Point(at.X - (b.Radius * 0.35d), at.Y - (b.Radius * 0.35d)), b.Radius * 0.28d, b.Radius * 0.28d);
        }
    }

    /// <summary>A manta ray gliding through far behind everything, seen from below, its wings beating slowly.</summary>
    private void DrawManta(DrawingContext dc, Manta m, double width, double react, double light)
    {
        // In from the dark at either end rather than appearing at the edge.
        double edge = Math.Clamp(Math.Min(m.X, width - m.X) / 120d, 0d, 1d);
        double alpha = Math.Clamp((0.35d + (react * 0.3d * _bass)) * light * edge, 0d, 1d);
        if (alpha < 0.02d) return;

        var color = Lit(MantaHue);
        double d = m.Direction, x = m.X, y = m.Y;
        double flap = Math.Sin((_time * 1.6d) + m.Phase);
        double half = m.Span / 2d * (0.8d + (0.2d * flap));
        double len = m.Span * 0.8d;

        // A point on the ray: so far forward along its heading, so far out to the side.
        Point At(double along, double across) => new(x + (d * len * along), y + across);

        // Wings swept back from a blunt head to pointed tips, the trailing edges curving
        // back in to the body, which narrows into the tail.
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(At(0.5d, 0d), isFilled: true, isClosed: true);
            g.BezierTo(At(0.45d, -half * 0.45d), At(0.05d, -half * 0.95d), At(-0.3d, -half), isStroked: true, isSmoothJoin: true);
            g.BezierTo(At(-0.18d, -half * 0.7d), At(-0.22d, -half * 0.25d), At(-0.38d, -half * 0.16d), isStroked: true, isSmoothJoin: true);
            g.LineTo(At(-0.5d, 0d), isStroked: true, isSmoothJoin: true);
            g.LineTo(At(-0.38d, half * 0.16d), isStroked: true, isSmoothJoin: true);
            g.BezierTo(At(-0.22d, half * 0.25d), At(-0.18d, half * 0.7d), At(-0.3d, half), isStroked: true, isSmoothJoin: true);
            g.BezierTo(At(0.05d, half * 0.95d), At(0.45d, half * 0.45d), At(0.5d, 0d), isStroked: true, isSmoothJoin: true);
        }
        body.Freeze();

        if (HaloBrush(color, alpha * 0.25d) is { } halo)
            dc.DrawEllipse(halo, null, new Point(x, y), m.Span * 0.75d, m.Span * 0.6d);

        dc.DrawGeometry(DotBrush(color, alpha * 0.12d), OutlinePen(color, alpha * 0.7d), body);

        if (OutlinePen(color, alpha * 0.55d) is { } line)
        {
            // The two fins either side of its mouth, and the long thin tail.
            dc.DrawLine(line, At(0.46d, -half * 0.12d), At(0.62d, -half * 0.08d));
            dc.DrawLine(line, At(0.46d, half * 0.12d), At(0.62d, half * 0.08d));
            dc.DrawLine(line, At(-0.5d, 0d), At(-1.15d, flap * 0.6d));
        }
    }

    private static Point Bezier(Point a, Point b, Point c, Point d, double t)
    {
        double u = 1d - t;
        double ka = u * u * u, kb = 3d * u * u * t, kc = 3d * u * t * t, kd = t * t * t;
        return new Point(
            (ka * a.X) + (kb * b.X) + (kc * c.X) + (kd * d.X),
            (ka * a.Y) + (kb * b.Y) + (kc * c.Y) + (kd * d.Y));
    }

    /// <summary>A color pushed toward white, for the hot middle of something glowing.</summary>
    private static Color Whiter(Color c, double k)
    {
        byte W(byte v) => (byte)(v + ((255 - v) * k));
        return Color.FromRgb(W(c.R), W(c.G), W(c.B));
    }

    // ---- Cached brushes -----------------------------------------------------

    /// <summary>A brush from a cache, built the first time it is asked for; null when it would not show.</summary>
    private static T? Cached<T>(Dictionary<(Color, int), T> cache, Color color, double alpha, Func<Color, double, T> build)
        where T : Freezable
    {
        int step = (int)Math.Round(Math.Clamp(alpha, 0d, 1d) * AlphaSteps);
        if (step == 0) return null;
        if (cache.TryGetValue((color, step), out var cached)) return cached;

        // Colors and steps are both rounded, so this stays small; a long run of covers
        // could still fill it, and then it simply starts again.
        if (cache.Count >= MaxCached) cache.Clear();

        var made = build(color, (double)step / AlphaSteps);
        made.Freeze();
        return cache[(color, step)] = made;
    }

    /// <summary>Light, not a disc: bright in the middle and falling away smoothly.</summary>
    private Brush? GlowBrush(Color c, double alpha) =>
        Cached<Brush>(_glowBrushes, c, alpha, static (c, k) => new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(Alpha(k), c.R, c.G, c.B), 0d),
                new GradientStop(Color.FromArgb(Alpha(0.43d * k), c.R, c.G, c.B), 0.18d),
                new GradientStop(Color.FromArgb(Alpha(0.11d * k), c.R, c.G, c.B), 0.5d),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1d),
            },
        });

    /// <summary>A soft, even halo.</summary>
    private Brush? HaloBrush(Color c, double alpha) =>
        Cached<Brush>(_haloBrushes, c, alpha, static (c, k) => new RadialGradientBrush(
            Color.FromArgb(Alpha(0.6d * k), c.R, c.G, c.B),
            Color.FromArgb(0, c.R, c.G, c.B)));

    /// <summary>A solid fill.</summary>
    private Brush? DotBrush(Color c, double alpha) =>
        Cached<Brush>(_dotBrushes, c, alpha, static (c, k) => new SolidColorBrush(Color.FromArgb(Alpha(k), c.R, c.G, c.B)));

    /// <summary>A shaft of light: brightest at the surface, gone by the bottom edge.</summary>
    private Brush? RayBrush(Color c, double alpha) =>
        Cached<Brush>(_rayBrushes, c, alpha, static (c, k) => new LinearGradientBrush
        {
            StartPoint = new Point(0.5d, 0d),
            EndPoint = new Point(0.5d, 1d),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(Alpha(k), c.R, c.G, c.B), 0d),
                new GradientStop(Color.FromArgb(Alpha(0.4d * k), c.R, c.G, c.B), 0.45d),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.9d),
            },
        });

    /// <summary>A bell lit from within: brightest up in the dome, thinning toward the rim.</summary>
    private Brush? BellBrush(Color c, double alpha) =>
        Cached<Brush>(_bellBrushes, c, alpha, static (c, k) => new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5d, 0.3d),
            Center = new Point(0.5d, 0.35d),
            RadiusX = 0.65d,
            RadiusY = 0.8d,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(Alpha(0.85d * k), c.R, c.G, c.B), 0d),
                new GradientStop(Color.FromArgb(Alpha(0.35d * k), c.R, c.G, c.B), 0.7d),
                new GradientStop(Color.FromArgb(Alpha(0.15d * k), c.R, c.G, c.B), 1d),
            },
        });

    /// <summary>A gradient up a blade of kelp: faint at the root, brightest along the middle, fading at the tip.</summary>
    private static LinearGradientBrush Up(Color c, double k) => new()
    {
        StartPoint = new Point(0.5d, 1d),
        EndPoint = new Point(0.5d, 0d),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(Alpha(0.25d * k), c.R, c.G, c.B), 0d),
            new GradientStop(Color.FromArgb(Alpha(k), c.R, c.G, c.B), 0.45d),
            new GradientStop(Color.FromArgb(Alpha(0.35d * k), c.R, c.G, c.B), 1d),
        },
    };

    private Pen? BladePen(Color c, double alpha) =>
        Cached(_bladePens, c, alpha, static (c, k) => new Pen(Up(c, k), 1.2d) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    private Pen? BladeHaloPen(Color c, double alpha) =>
        Cached(_bladeHaloPens, c, alpha, static (c, k) => new Pen(Up(c, k), 3.4d) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

    /// <summary>Tentacles, fading away toward their ends.</summary>
    private Pen? TentaclePen(Color c, double alpha) =>
        Cached(_tentaclePens, c, alpha, static (c, k) => new Pen(
            new LinearGradientBrush(
                Color.FromArgb(Alpha(k), c.R, c.G, c.B),
                Color.FromArgb(0, c.R, c.G, c.B),
                new Point(0.5d, 0d),
                new Point(0.5d, 1d)),
            0.75d)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        });

    private Pen? OutlinePen(Color c, double alpha) =>
        Cached(_outlinePens, c, alpha, static (c, k) => new Pen(new SolidColorBrush(Color.FromArgb(Alpha(k), c.R, c.G, c.B)), 0.85d)
        {
            LineJoin = PenLineJoin.Round,
        });

    private Pen? RingPen(Color c, double alpha) =>
        Cached(_ringPens, c, alpha, static (c, k) => new Pen(new SolidColorBrush(Color.FromArgb(Alpha(k), c.R, c.G, c.B)), 0.7d));

    // ---- Helpers -------------------------------------------------------------

    private static byte Alpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0d, 1d) * 255d);

    private static double Ease(double seconds, double timeConstant) => 1d - Math.Exp(-seconds / timeConstant);
}
