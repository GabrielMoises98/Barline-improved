using System.Windows;
using System.Windows.Media;
using Barline.Audio;

namespace Barline.Ui;

/// <summary>
/// A light show across the whole taskbar that hits with the beat: the bar flashes on
/// the kick, shockwaves race out from the widget, sparks burst and bounce between the
/// taskbar's edges, streaks of light fly past on the hats, and the spectrum glows up
/// from the bottom edge.
/// </summary>
/// <remarks>
/// <para>
/// Two <see cref="BeatDetector"/>s listen: one to the bass, for the kick, and one to
/// the top of the spectrum, for hats and snares. Everything that bursts is set off by
/// one of them; everything that glows follows the levels directly.
/// </para>
/// <para>
/// Flashes are held to three a second whatever the music does, the ceiling WCAG 2.3.1
/// puts on flashing content, and never cover the bar fully, so the icons under it stay
/// readable.
/// </para>
/// <para>
/// Drawn from scratch in <see cref="OnRender"/>, like <see cref="Starfield"/>, and like it
/// at thirty frames a second: the app renders in software, and each frame repaints a
/// whole taskbar's width. Everything still moves every frame in between, so a kick is
/// never more than a frame late. The brushes are cached by hue and opacity, with the
/// opacity baked in rather than pushed as a layer, so a busy frame allocates little and
/// nothing is drawn off-screen first. Once nothing is playing and the last spark has
/// gone it stops redrawing altogether.
/// </para>
/// </remarks>
internal sealed class BeatField : FrameworkElement, ITaskbarEffect
{
    private sealed class Wave
    {
        public double X, Age, Life, Reach, Strength, Hue;
    }

    private sealed class Spark
    {
        public double X, Y, Vx, Vy, Age, Life, Size, Hue;
    }

    private sealed class Streak
    {
        public double X, Y, V, Age, Life, Length, Thickness, Hue;
    }

    /// <summary>The shortest gap between two flashes: no more than three a second.</summary>
    private const double FlashInterval = 1d / 3d;

    private const int MaxWaves = 8;
    private const int MaxSparks = 360;
    private const int MaxStreaks = 40;

    /// <summary>The hue steps cached brushes are built for, in degrees.</summary>
    private const int HueStep = 10;

    /// <summary>How many opacity steps cached brushes are built for.</summary>
    private const int AlphaSteps = 16;

    private readonly Random _random = new();
    private readonly BeatDetector _kick = new() { MinInterval = 0.18d };
    private readonly BeatDetector _hat = new() { MinInterval = 0.09d };
    private readonly List<Wave> _waves = [];
    private readonly List<Spark> _sparks = [];
    private readonly List<Streak> _streaks = [];
    private readonly Dictionary<int, Brush> _waveBrushes = [];
    private readonly Dictionary<int, Brush> _glowBrushes = [];
    private readonly Dictionary<int, Brush> _dotBrushes = [];
    private readonly Dictionary<int, Pen> _sparkPens = [];

    private double[] _raw = [];
    private double[] _levels = [];
    private double _levelPeak, _energy, _treble;
    private double _flash, _flashHue, _sinceFlash = double.MaxValue;
    private double _hue = 200d, _coverHue, _time, _streakBudget;
    private double _origin = 0.5d, _sinceOrigin = double.MaxValue;
    private int _accent;
    private bool _tinted, _running, _drewEmpty;
    private TimeSpan _lastFrame;
    private double _sinceDraw;

    public BeatField()
    {
        IsHitTestVisible = false;
    }

    // ---- Inputs ------------------------------------------------------------

    /// <summary>Fills an array with spectrum levels, 0..1, bass first. False when there are none.</summary>
    public Func<double[], bool>? LevelSource { get; set; }

    /// <summary>How many bands the spectrum currently has.</summary>
    public Func<int>? BandCount { get; set; }

    /// <summary>The color to build the palette around, usually the album art's; null to wheel through every hue.</summary>
    public Func<Color?>? TintSource { get; set; }

    /// <summary>Where along the taskbar the bursts start, 0..1 across it; null for the middle.</summary>
    public Func<double?>? OriginSource { get; set; }

    public bool IsPlaying { get; set; }

    /// <summary>How big the bursts are and how far they reach, 0..1.</summary>
    public double Reactivity { get; set; } = 0.7d;

    /// <summary>Overall brightness, 0..1.</summary>
    public double Brightness { get; set; } = 0.8d;

    /// <summary>Build the colors around the cover's, rather than wheeling through every hue.</summary>
    public bool Tint { get; set; } = true;

    /// <summary>How strongly the bar flashes on the kick, 0..1. Zero turns flashes off.</summary>
    public double FlashStrength { get; set; } = 0.5d;

    /// <summary>How readily a beat is heard, 0..1. See <see cref="BeatDetector.Sensitivity"/>.</summary>
    public double Sensitivity { get; set; } = 0.5d;

    public bool ShowShockwaves { get; set; } = true;

    /// <summary>How many sparks each beat throws, 0..1. Zero turns them off.</summary>
    public double SparkAmount { get; set; } = 0.6d;

    public bool ShowStreaks { get; set; } = true;

    public bool ShowSpectrum { get; set; } = true;

    // ---- Frame loop --------------------------------------------------------

    public void Start()
    {
        if (_running) return;
        _running = true;
        _lastFrame = TimeSpan.Zero;
        _drewEmpty = false;
        _sinceDraw = double.MaxValue;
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

        // At rest with nothing left in flight: one empty frame, then nothing until the
        // music comes back.
        if (Resting)
        {
            if (_drewEmpty) return;
            _drewEmpty = true;
        }
        else
        {
            _drewEmpty = false;

            // Thirty frames a second, as the night sky draws. The last empty frame above
            // goes out at once, so the bar is never left holding a stale flash.
            _sinceDraw += dt;
            if (_sinceDraw < (1d / 30d) - 0.004d) return;
        }

        _sinceDraw = 0d;
        InvalidateVisual();
    }

    private bool Resting =>
        !IsPlaying &&
        _waves.Count == 0 && _sparks.Count == 0 && _streaks.Count == 0 &&
        _flash < 0.003d && _energy < 0.003d && _kick.Pulse < 0.003d && _levelPeak < 0.003d;

    private void Update(double dt)
    {
        _time += dt;
        _sinceFlash += dt;

        // Where the widget is changes rarely, so it is asked a few times a second rather
        // than every frame.
        _sinceOrigin += dt;
        if (_sinceOrigin >= 0.25d)
        {
            _sinceOrigin = 0d;
            _origin = Math.Clamp(OriginSource?.Invoke() ?? 0.5d, 0d, 1d);
        }

        UpdateLevels(dt, out double bass, out double treble);
        UpdateHue(dt);

        _kick.Sensitivity = Sensitivity;
        _hat.Sensitivity = Sensitivity * 0.8d;
        _kick.Update(bass, dt);
        _hat.Update(treble, dt);

        _energy += ((IsPlaying ? _kick.Energy : 0d) - _energy) * Ease(dt, 0.15d);
        _treble += ((IsPlaying ? _hat.Energy : 0d) - _treble) * Ease(dt, 0.2d);

        if (IsPlaying && _kick.Beat) OnKick(_kick.Strength);
        if (IsPlaying && _hat.Beat) OnHat(_hat.Strength);

        // Between the hats, a steady trickle of streaks as long as the top end is busy.
        if (ShowStreaks && IsPlaying)
        {
            _streakBudget += dt * _treble * 4d * (0.3d + Reactivity);
            while (_streakBudget >= 1d)
            {
                _streakBudget -= 1d;
                LaunchStreak(0.4d);
            }
        }
        else
        {
            _streakBudget = 0d;
        }

        _flash *= Math.Exp(-dt / 0.16d);

        UpdateWaves(dt);
        UpdateSparks(dt);
        UpdateStreaks(dt);
    }

    private void UpdateLevels(double dt, out double bass, out double treble)
    {
        int bands = Math.Max(1, BandCount?.Invoke() ?? 1);
        if (_raw.Length != bands) _raw = new double[bands];
        if (_levels.Length != bands) _levels = new double[bands];

        bool live = IsPlaying && LevelSource is not null && LevelSource(_raw);
        if (!live) Array.Clear(_raw);

        double attack = Ease(dt, 0.03d);
        double decay = Ease(dt, 0.25d);

        _levelPeak = 0d;
        for (int i = 0; i < bands; i++)
        {
            double target = Math.Clamp(_raw[i], 0d, 1d);
            _levels[i] += (target - _levels[i]) * (target > _levels[i] ? attack : decay);
            _levelPeak = Math.Max(_levelPeak, _levels[i]);
        }

        // The kick lives in the lowest quarter, weighted toward the very bottom of it.
        int low = Math.Max(1, bands / 4);
        double sum = 0d, weights = 0d;
        for (int i = 0; i < low; i++)
        {
            double weight = low - i;
            sum += Math.Clamp(_raw[i], 0d, 1d) * weight;
            weights += weight;
        }
        bass = sum / weights;

        // Hats and snares in the top half.
        int from = bands / 2;
        double top = 0d;
        for (int i = from; i < bands; i++) top += Math.Clamp(_raw[i], 0d, 1d);
        treble = top / Math.Max(1, bands - from);
    }

    private void UpdateHue(double dt)
    {
        _tinted = false;
        if (Tint && TintSource?.Invoke() is { } cover)
        {
            // A gray or near-white cover has no hue worth building on.
            var (hue, saturation, _) = ColorMath.ToHsl(cover);
            if (saturation >= 0.18d)
            {
                _tinted = true;
                _coverHue = hue;
            }
        }

        if (_tinted)
        {
            // Close to the cover's own hue, swaying a little either side of it.
            double target = _coverHue + (Math.Sin(_time * 0.35d) * 18d);
            _hue = Wrap(_hue + (Turn(_hue, target) * Ease(dt, 0.6d)));
        }
        else
        {
            // Untinted, the colors wheel round, quicker while the music is loud.
            _hue = Wrap(_hue + (dt * (10d + (40d * _energy))));
        }
    }

    /// <summary>The level of the spectrum at a point along it, 0 (bass) to 1 (treble).</summary>
    private double LevelAt(double position)
    {
        int n = _levels.Length;
        if (n == 0) return 0d;
        if (n == 1) return _levels[0];

        double at = Math.Clamp(position, 0d, 1d) * (n - 1);
        int i = (int)at;
        if (i >= n - 1) return _levels[n - 1];

        double t = at - i;
        return _levels[i] + ((_levels[i + 1] - _levels[i]) * t);
    }

    /// <summary>
    /// The spectrum laid along the taskbar as the glow draws it: bass in the middle,
    /// treble out at both ends.
    /// </summary>
    private double LevelAcross(double fraction) => LevelAt(Math.Abs(fraction - 0.5d) * 2d);

    // ---- Beats -------------------------------------------------------------

    private void OnKick(double strength)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        if (!_tinted) _hue = Wrap(_hue + 30d + (50d * strength));
        double hue = AccentHue(strength);
        double origin = _origin * width;
        double react = Math.Clamp(Reactivity, 0d, 1d);

        if (FlashStrength > 0d && _sinceFlash >= FlashInterval)
        {
            _flash = Math.Max(_flash, strength);
            _flashHue = hue;
            _sinceFlash = 0d;
        }

        if (ShowShockwaves)
        {
            if (_waves.Count >= MaxWaves) _waves.RemoveAt(0);

            // A big hit crosses the whole taskbar; a light one only part of the way.
            double farthest = Math.Max(origin, width - origin);
            _waves.Add(new Wave
            {
                X = origin,
                Life = 0.55d + (0.5d * strength),
                Reach = farthest * (0.3d + (0.7d * strength * (0.4d + (0.6d * react)))),
                Strength = strength,
                Hue = hue,
            });
        }

        int sparks = (int)Math.Round(SparkAmount * (14d + (46d * strength)) * (0.4d + (0.6d * react)));
        Burst(origin, height / 2d, sparks, hue, speed: 1d);
    }

    private void OnHat(double strength)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        if (ShowStreaks)
        {
            LaunchStreak(strength);
            if (strength > 0.6d) LaunchStreak(strength * 0.7d);
        }

        // A small spray from wherever the music is loudest right now.
        int sparks = (int)Math.Round(SparkAmount * (2d + (6d * strength)) * (0.4d + (0.6d * Reactivity)));
        if (sparks > 0) Burst(LoudSpot(width), Next(height * 0.25d, height * 0.75d), sparks, StreakHue(), speed: 0.5d);
    }

    /// <summary>
    /// The hue for something a kick sets off. Untinted it is simply the current hue, which
    /// jumps on every kick; tinted it steps either side of the cover's hue in turn, and
    /// over to its opposite on the biggest hits.
    /// </summary>
    private double AccentHue(double strength)
    {
        if (!_tinted) return _hue;
        if (strength > 0.85d) return Wrap(_hue + 180d);

        _accent = (_accent + 1) % 3;
        return Wrap(_hue + (_accent switch { 1 => 28d, 2 => -28d, _ => 0d }));
    }

    /// <summary>Streaks stay near the cover's hue when tinted, and opposite the current one when not.</summary>
    private double StreakHue() =>
        _tinted ? Wrap(_hue + Next(-35d, 35d)) : Wrap(_hue + 150d + Next(-30d, 30d));

    /// <summary>A point along the taskbar where the spectrum is loud, from a few picked at random.</summary>
    private double LoudSpot(double width)
    {
        double best = Next(0d, width), loudest = -1d;

        for (int i = 0; i < 6; i++)
        {
            double x = Next(0d, width);
            double level = LevelAcross(x / width);
            if (level <= loudest) continue;

            best = x;
            loudest = level;
        }

        return best;
    }

    private void Burst(double x, double y, int count, double hue, double speed)
    {
        double height = ActualHeight;

        for (int i = 0; i < count; i++)
        {
            if (_sparks.Count >= MaxSparks) _sparks.RemoveAt(0);

            // Mostly sideways, either way: the taskbar is far wider than it is tall.
            double angle = Next(-0.45d, 0.45d) + (_random.Next(2) == 0 ? 0d : Math.PI);
            double velocity = Next(120d, 900d) * speed;

            _sparks.Add(new Spark
            {
                X = x + Next(-4d, 4d),
                Y = Math.Clamp(y + Next(-height * 0.2d, height * 0.2d), 1d, Math.Max(1d, height - 1d)),
                Vx = Math.Cos(angle) * velocity,
                Vy = (Math.Sin(angle) * velocity * 0.6d) + Next(-40d, 40d),
                Life = Next(0.45d, 1.1d),
                Size = Next(1.1d, 3d),
                Hue = Wrap(hue + Next(-22d, 22d)),
            });
        }
    }

    private void LaunchStreak(double strength)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0 || _streaks.Count >= MaxStreaks) return;

        // Away from where the bursts start, so from a widget at the left end they all
        // fly right.
        double origin = _origin * width;
        double direction = _random.NextDouble() < _origin ? -1d : 1d;

        _streaks.Add(new Streak
        {
            X = origin + (direction * Next(0d, width * 0.25d)),
            Y = Next(height * 0.15d, height * 0.85d),
            V = direction * Next(900d, 2200d) * (0.6d + (0.4d * strength)),
            Life = Next(0.5d, 1d),
            Length = Next(80d, 260d) * (0.5d + strength),
            Thickness = Next(1.2d, 2.6d),
            Hue = StreakHue(),
        });
    }

    private void UpdateWaves(double dt)
    {
        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            _waves[i].Age += dt;
            if (_waves[i].Age >= _waves[i].Life) _waves.RemoveAt(i);
        }
    }

    private void UpdateSparks(double dt)
    {
        double height = ActualHeight;
        double drag = Math.Exp(-dt * 2.4d);

        for (int i = _sparks.Count - 1; i >= 0; i--)
        {
            var s = _sparks[i];
            s.Age += dt;

            if (s.Age >= s.Life)
            {
                // Order does not matter, so the last one fills the gap.
                _sparks[i] = _sparks[^1];
                _sparks.RemoveAt(_sparks.Count - 1);
                continue;
            }

            s.X += s.Vx * dt;
            s.Y += s.Vy * dt;
            s.Vx *= drag;
            s.Vy *= drag;

            // The taskbar's edges are walls: sparks bounce off them rather than vanish.
            if (s.Y < 1d)
            {
                s.Y = 1d;
                s.Vy = Math.Abs(s.Vy) * 0.6d;
            }
            else if (s.Y > height - 1d)
            {
                s.Y = height - 1d;
                s.Vy = -Math.Abs(s.Vy) * 0.6d;
            }
        }
    }

    private void UpdateStreaks(double dt)
    {
        double width = ActualWidth;

        for (int i = _streaks.Count - 1; i >= 0; i--)
        {
            var s = _streaks[i];
            s.Age += dt;
            s.X += s.V * dt;

            bool gone = s.V > 0d ? s.X - s.Length > width : s.X + s.Length < 0d;
            if (s.Age >= s.Life || gone) _streaks.RemoveAt(i);
        }
    }

    // ---- Drawing -----------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        double light = Math.Clamp(Brightness, 0d, 1d);

        DrawGlow(dc, width, height, light);
        DrawFlash(dc, width, height, light);
        if (ShowSpectrum) DrawSpectrum(dc, width, height, light);
        DrawWaves(dc, width, height, light);
        DrawStreaks(dc, light);
        DrawSparks(dc, light);
    }

    /// <summary>A glow up from the bottom edge that breathes with the bass and swells on the kick.</summary>
    private void DrawGlow(DrawingContext dc, double width, double height, double light)
    {
        double react = Math.Clamp(Reactivity, 0d, 1d);
        double glow = ((0.35d * _energy) + (0.65d * _kick.Pulse)) * light * (0.3d + (0.7d * react));
        if (glow < 0.01d) return;

        var color = Neon(_hue, 0.55d);
        var brush = new LinearGradientBrush(
            Color.FromArgb(0, color.R, color.G, color.B),
            Color.FromArgb(Alpha(glow * 0.5d), color.R, color.G, color.B),
            90d);

        dc.DrawRectangle(brush, null, new Rect(0d, 0d, width, height));
    }

    /// <summary>The flash on the kick: brightest around where the bursts start, a faint wash everywhere else.</summary>
    private void DrawFlash(DrawingContext dc, double width, double height, double light)
    {
        double flash = _flash * Math.Clamp(FlashStrength, 0d, 1d) * light;
        if (flash < 0.01d) return;

        var color = Neon(_flashHue, 0.6d);
        byte core = Alpha(flash * 0.8d);

        var brush = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(core, color.R, color.G, color.B), 0d),
                new GradientStop(Color.FromArgb((byte)(core * 0.35d), color.R, color.G, color.B), 0.55d),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1d),
            },
        };

        dc.DrawEllipse(brush, null, new Point(_origin * width, height / 2d), width * 0.7d, height * 1.8d);
        dc.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(Alpha(flash * 0.2d), color.R, color.G, color.B)),
            null,
            new Rect(0d, 0d, width, height));
    }

    /// <summary>The spectrum as a glowing ridge along the bottom edge, mirrored about the middle.</summary>
    private void DrawSpectrum(DrawingContext dc, double width, double height, double light)
    {
        if (_levelPeak < 0.01d) return;

        int points = Math.Clamp((int)(width / 16d), 24, 160);
        double tallest = height * (0.35d + (0.4d * Math.Clamp(Reactivity, 0d, 1d)));

        var fill = new StreamGeometry();
        var ridge = new StreamGeometry();

        using (var f = fill.Open())
        using (var r = ridge.Open())
        {
            f.BeginFigure(new Point(0d, height), isFilled: true, isClosed: true);

            for (int i = 0; i <= points; i++)
            {
                double fraction = (double)i / points;
                var at = new Point(fraction * width, height - (LevelAcross(fraction) * tallest));

                f.LineTo(at, isStroked: false, isSmoothJoin: false);
                if (i == 0) r.BeginFigure(at, isFilled: false, isClosed: false);
                else r.LineTo(at, isStroked: true, isSmoothJoin: true);
            }

            f.LineTo(new Point(width, height), isStroked: false, isSmoothJoin: false);
        }

        fill.Freeze();
        ridge.Freeze();

        var body = Neon(_hue + 20d, 0.55d);
        var fillBrush = new LinearGradientBrush(
            Color.FromArgb(Alpha(0.55d * light), body.R, body.G, body.B),
            Color.FromArgb(0, body.R, body.G, body.B),
            new Point(0d, height),
            new Point(0d, height - tallest))
        {
            MappingMode = BrushMappingMode.Absolute,
        };

        var edge = Neon(_hue, 0.72d);
        var halo = new Pen(new SolidColorBrush(Color.FromArgb(Alpha(0.22d * light), edge.R, edge.G, edge.B)), 6d)
        {
            LineJoin = PenLineJoin.Round,
        };
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(Alpha(0.9d * light), edge.R, edge.G, edge.B)), 1.6d)
        {
            LineJoin = PenLineJoin.Round,
        };

        dc.DrawGeometry(fillBrush, null, fill);
        dc.DrawGeometry(null, halo, ridge);
        dc.DrawGeometry(null, pen, ridge);
    }

    /// <summary>Each shockwave is two fronts of light running out either way, spreading and fading as they go.</summary>
    private void DrawWaves(DrawingContext dc, double width, double height, double light)
    {
        foreach (var w in _waves)
        {
            double t = Math.Clamp(w.Age / w.Life, 0d, 1d);
            double reach = w.Reach * (1d - Math.Pow(1d - t, 3d));
            double alpha = Math.Pow(1d - t, 1.5d) * w.Strength * light;
            if (alpha < 0.01d) continue;

            double spread = 8d + (44d * t);
            DrawFront(dc, w.X, w.X - reach, spread, width, height, w.Hue, alpha);
            DrawFront(dc, w.X, w.X + reach, spread, width, height, w.Hue, alpha);
        }
    }

    /// <summary>
    /// One front of a shockwave: a soft wake of light behind it back toward where it
    /// started, a wide glowing band, and a bright line at its leading edge.
    /// </summary>
    private void DrawFront(DrawingContext dc, double start, double x, double spread, double width, double height, double hue, double alpha)
    {
        if (x < -spread || x > width + spread) return;

        if (Math.Abs(x - start) > 1d)
        {
            var c = Neon(hue, 0.6d);
            var wake = new LinearGradientBrush(
                Color.FromArgb(0, c.R, c.G, c.B),
                Color.FromArgb(Alpha(alpha * 0.3d), c.R, c.G, c.B),
                new Point(start, 0d),
                new Point(x, 0d))
            {
                MappingMode = BrushMappingMode.Absolute,
            };

            dc.DrawRectangle(wake, null, new Rect(Math.Min(start, x), 0d, Math.Abs(x - start), height));
        }

        if (WaveBrush(hue, alpha) is { } band)
            dc.DrawRectangle(band, null, new Rect(x - (spread / 2d), 0d, spread, height));

        if (DotBrush(hue, alpha, hot: true) is { } core)
            dc.DrawRectangle(core, null, new Rect(x - 1d, 0d, 2d, height));
    }

    private void DrawStreaks(DrawingContext dc, double light)
    {
        foreach (var s in _streaks)
        {
            // In and out again, rather than popping on and off.
            double alpha = Math.Sin(Math.PI * Math.Clamp(s.Age / s.Life, 0d, 1d)) * light;
            if (alpha < 0.02d) continue;

            var head = new Point(s.X, s.Y);
            var tail = new Point(s.X - (Math.Sign(s.V) * s.Length), s.Y);
            var color = Neon(s.Hue, 0.75d);

            var brush = new LinearGradientBrush(
                Color.FromArgb(0, color.R, color.G, color.B),
                Color.FromArgb(Alpha(alpha), color.R, color.G, color.B),
                tail,
                head)
            {
                MappingMode = BrushMappingMode.Absolute,
            };

            dc.DrawLine(
                new Pen(brush, s.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                tail,
                head);

            if (GlowBrush(s.Hue, alpha * 0.7d) is { } glow)
                dc.DrawEllipse(glow, null, head, s.Thickness * 4d, s.Thickness * 2.5d);
        }
    }

    private void DrawSparks(DrawingContext dc, double light)
    {
        foreach (var s in _sparks)
        {
            double left = 1d - (s.Age / s.Life);
            double alpha = Math.Pow(left, 1.5d) * light;
            if (SparkPen(s.Hue, alpha) is not { } pen) continue;

            var head = new Point(s.X, s.Y);

            // The bigger ones carry a halo, which is what makes them read as light.
            if (s.Size > 1.6d && GlowBrush(s.Hue, alpha * 0.7d) is { } glow)
                dc.DrawEllipse(glow, null, head, s.Size * 4d, s.Size * 4d);

            // A short trail behind it, as long as it is fast.
            dc.DrawLine(pen, new Point(s.X - (s.Vx * 0.045d), s.Y - (s.Vy * 0.045d)), head);

            if (DotBrush(s.Hue, alpha, hot: true) is { } core)
                dc.DrawEllipse(core, null, head, s.Size * 0.6d, s.Size * 0.6d);
        }
    }

    // ---- Colors and cached brushes -------------------------------------------

    private static Color Neon(double hue, double lightness) => ColorMath.FromHsl(hue, 0.95d, lightness);

    private static int HueBucket(double hue) => (int)Math.Round(Wrap(hue) / HueStep) % (360 / HueStep);

    private static int AlphaBucket(double alpha) => (int)Math.Round(Math.Clamp(alpha, 0d, 1d) * AlphaSteps);

    /// <summary>
    /// A vertical bar of light, clear at both sides and solid in the middle, for one hue
    /// and opacity; null when it would not show.
    /// </summary>
    private Brush? WaveBrush(double hue, double alpha)
    {
        int step = AlphaBucket(alpha);
        if (step == 0) return null;

        int key = (HueBucket(hue) * (AlphaSteps + 1)) + step;
        if (_waveBrushes.TryGetValue(key, out var cached)) return cached;

        var c = Neon(HueBucket(hue) * HueStep, 0.6d);
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0d, 0.5d),
            EndPoint = new Point(1d, 0.5d),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0d),
                new GradientStop(Color.FromArgb(Alpha(0.92d * step / AlphaSteps), c.R, c.G, c.B), 0.5d),
                new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1d),
            },
        };
        brush.Freeze();

        _waveBrushes[key] = brush;
        return brush;
    }

    /// <summary>A soft round halo for one hue and opacity; null when it would not show.</summary>
    private Brush? GlowBrush(double hue, double alpha)
    {
        int step = AlphaBucket(alpha);
        if (step == 0) return null;

        int key = (HueBucket(hue) * (AlphaSteps + 1)) + step;
        if (_glowBrushes.TryGetValue(key, out var cached)) return cached;

        var c = Neon(HueBucket(hue) * HueStep, 0.6d);
        var brush = new RadialGradientBrush(
            Color.FromArgb(Alpha(0.59d * step / AlphaSteps), c.R, c.G, c.B),
            Color.FromArgb(0, c.R, c.G, c.B));
        brush.Freeze();

        _glowBrushes[key] = brush;
        return brush;
    }

    /// <summary>A solid fill for one hue and opacity; null when it would not show.</summary>
    private Brush? DotBrush(double hue, double alpha, bool hot)
    {
        int step = AlphaBucket(alpha);
        if (step == 0) return null;

        int key = (((HueBucket(hue) * (AlphaSteps + 1)) + step) * 2) + (hot ? 1 : 0);
        if (_dotBrushes.TryGetValue(key, out var cached)) return cached;

        var c = Neon(HueBucket(hue) * HueStep, hot ? 0.85d : 0.6d);
        var brush = new SolidColorBrush(Color.FromArgb(Alpha((double)step / AlphaSteps), c.R, c.G, c.B));
        brush.Freeze();

        _dotBrushes[key] = brush;
        return brush;
    }

    /// <summary>The pen a spark's trail is drawn with, for one hue and opacity; null when it would not show.</summary>
    private Pen? SparkPen(double hue, double alpha)
    {
        int step = AlphaBucket(alpha);
        if (step == 0) return null;

        int key = (HueBucket(hue) * (AlphaSteps + 1)) + step;
        if (_sparkPens.TryGetValue(key, out var cached)) return cached;

        var c = Neon(HueBucket(hue) * HueStep, 0.65d);
        var brush = new SolidColorBrush(Color.FromArgb(Alpha((double)step / AlphaSteps), c.R, c.G, c.B));
        brush.Freeze();

        var pen = new Pen(brush, 1.6d) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();

        _sparkPens[key] = pen;
        return pen;
    }

    // ---- Helpers -------------------------------------------------------------

    private double Next(double min, double max) => min + (_random.NextDouble() * (max - min));

    private static byte Alpha(double opacity) => (byte)Math.Round(Math.Clamp(opacity, 0d, 1d) * 255d);

    private static double Wrap(double hue) => ((hue % 360d) + 360d) % 360d;

    /// <summary>The shorter way round the color wheel from one hue to another, in degrees.</summary>
    private static double Turn(double from, double to) => ((((to - from) % 360d) + 540d) % 360d) - 180d;

    private static double Ease(double seconds, double timeConstant) => 1d - Math.Exp(-seconds / timeConstant);
}
