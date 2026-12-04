using System.Windows;
using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// A night sky drawn across the taskbar: twinkling stars that brighten with the part
/// of the spectrum under them, constellations that trace themselves in and glow with the
/// music under them, shooting stars, and faint nebula clouds that breathe with the bass.
/// </summary>
/// <remarks>
/// <para>
/// The spectrum is laid along the taskbar from bass on the left to treble on the right,
/// so the sky lights up like a very wide, very sparse visualizer.
/// </para>
/// <para>
/// Everything is drawn from scratch each frame in <see cref="OnRender"/>. With a few
/// hundred dots at most that is cheaper than keeping a visual tree of them, and while
/// nothing is playing the frame rate drops to a slow twinkle.
/// </para>
/// </remarks>
internal sealed partial class Starfield : FrameworkElement, IBackdropEffect
{
    private sealed class Star
    {
        public double X, Y, Radius, Base, Rate, Phase;

        /// <summary>The star's own color, before the cover's tint: blue-white, white, gold or orange.</summary>
        public Color Hue = Colors.White;

        /// <summary>Bright enough to show diffraction spikes.</summary>
        public bool Spiky;

        /// <summary>How strongly this star answers the music, so neighbors do not move in lockstep.</summary>
        public double Sensitivity = 1d;

        /// <summary>Sideways drift, in pixels a second. Bigger stars are nearer, so they move faster.</summary>
        public double Drift;

        /// <summary>The bob's own speed and size.</summary>
        public double BobRate, BobSize;

    }

    /// <summary>Real star colors, roughly in the proportions the night sky has them.</summary>
    private static readonly (Color Color, double Share)[] StarHues =
    [
        (Color.FromRgb(190, 215, 255), 0.35d),
        (Color.FromRgb(255, 255, 255), 0.30d),
        (Color.FromRgb(255, 240, 205), 0.22d),
        (Color.FromRgb(255, 205, 170), 0.13d),
    ];

    private Color RandomHue()
    {
        double roll = _random.NextDouble();
        foreach (var (color, share) in StarHues)
        {
            if (roll < share) return color;
            roll -= share;
        }
        return Colors.White;
    }

    private sealed class Constellation
    {
        public readonly List<Star> Stars = [];
        public readonly List<(int A, int B)> Edges = [];
        public double Age, Life, Center;

        /// <summary>Where the spark running along the lines is, in edges from the start.</summary>
        public double Spark;

        /// <summary>The whole figure's drift, so it moves as one.</summary>
        public double Drift;
    }

    /// <summary>
    /// How hard the band under a point is peaking, 0..1: nothing until its level is past
    /// halfway, then rising steeply. Only what sits over a bar that is up lights up, the
    /// way a bar of the visualizer would.
    /// </summary>
    private double PeakAt(double x)
    {
        double level = LevelAt(x / Math.Max(1d, ActualWidth));
        double over = Math.Clamp((level - 0.5d) / 0.5d, 0d, 1d);
        return over * Math.Sqrt(over);
    }

    private sealed class Meteor
    {
        public double X, Y, Vx, Vy, Age, Life, Length;
    }

    private sealed class Cloud
    {
        public double X, Y, RadiusX, RadiusY, Drift, Phase;
    }

    private const double ConstellationFade = 2.5d;

    private readonly Random _random = new();
    private readonly List<Star> _stars = [];
    private readonly List<Constellation> _constellations = [];
    private readonly List<Meteor> _meteors = [];
    private readonly List<Cloud> _clouds = [];

    private double[] _raw = [];
    private double[] _levels = [];
    private double _bass, _bassAverage, _beat, _previousBeat;
    private double _time, _sinceDraw, _nextMeteor = 4d, _meteorCooldown;
    private Color _tint = Colors.White;
    private TimeSpan _lastFrame;
    private bool _running;

    public Starfield()
    {
        IsHitTestVisible = false;
        SizeChanged += (_, _) => Populate();
    }

    // ---- Inputs ------------------------------------------------------------

    /// <summary>Fills an array with spectrum levels, 0..1, bass first. False when there are none.</summary>
    public Func<double[], bool>? LevelSource { get; set; }

    /// <summary>How many bands the spectrum currently has.</summary>
    public Func<int>? BandCount { get; set; }

    /// <summary>The color to tint toward when following the cover: <see cref="AlbumColor.ForEffects"/>; null for plain white.</summary>
    public Func<Color?>? TintSource { get; set; }

    public bool IsPlaying { get; set; }

    private int _density = 5;

    /// <summary>Stars per 100 logical pixels.</summary>
    public int Density
    {
        get => _density;
        set
        {
            if (_density == value) return;
            _density = value;
            Populate();
        }
    }

    /// <summary>How much the music moves the sky, 0..1.</summary>
    public double Reactivity { get; set; } = 0.7d;

    /// <summary>Overall brightness, 0..1.</summary>
    public double Brightness { get; set; } = 0.8d;

    private bool _showConstellations = true;

    public bool ShowConstellations
    {
        get => _showConstellations;
        set
        {
            if (_showConstellations == value) return;
            _showConstellations = value;
            _constellations.Clear();
            if (value) SeedConstellations();
        }
    }

    public bool ShowMeteors { get; set; } = true;

    public bool ShowNebula { get; set; } = true;

    public bool Tint { get; set; } = true;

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

        // Thirty frames a second while playing: the sky drifts slowly, and each frame
        // redraws a whole taskbar's width on every monitor. Paused, it only twinkles,
        // and twenty is plenty for that.
        _sinceDraw += dt;
        double frame = IsPlaying || _meteors.Count > 0 ? 1d / 30d : 1d / 20d;
        if (_sinceDraw < frame - 0.004d) return;
        _sinceDraw = 0d;

        InvalidateVisual();
    }

    private void Update(double dt)
    {
        _time += dt;

        UpdateLevels(dt);
        UpdateTint(dt);
        UpdateConstellations(dt);
        UpdateMeteors(dt);
        UpdateMotion(dt);
        UpdateSpace(dt);
    }

    /// <summary>
    /// Drifts the sky sideways, nearer stars faster than far ones, a little quicker
    /// while music plays. Stars leaving one end come back in at the other.
    /// </summary>
    private void UpdateMotion(double dt)
    {
        double width = ActualWidth;
        if (width <= 0) return;

        double pace = IsPlaying ? 1d + (Reactivity * _bass * 1.5d) : 0.6d;

        foreach (var star in _stars)
        {
            star.X += star.Drift * pace * dt;
            if (star.X < -10d) star.X += width + 20d;
            else if (star.X > width + 10d) star.X -= width + 20d;
        }

        for (int i = _constellations.Count - 1; i >= 0; i--)
        {
            var c = _constellations[i];
            double move = c.Drift * pace * dt;
            c.Center += move;
            foreach (var star in c.Stars) star.X += move;

            // Gone off the end: let a new one take its place.
            if (c.Center < -200d || c.Center > width + 200d) _constellations.RemoveAt(i);
        }
    }

    private void UpdateLevels(double dt)
    {
        int bands = Math.Max(1, BandCount?.Invoke() ?? 1);
        if (_raw.Length != bands) _raw = new double[bands];
        if (_levels.Length != bands) _levels = new double[bands];

        bool live = IsPlaying && LevelSource is not null && LevelSource(_raw);
        if (!live) Array.Clear(_raw);

        double attack = 1d - Math.Exp(-dt / 0.04d);
        double decay = 1d - Math.Exp(-dt / 0.30d);

        for (int i = 0; i < bands; i++)
        {
            double target = Math.Clamp(_raw[i], 0d, 1d);
            _levels[i] += (target - _levels[i]) * (target > _levels[i] ? attack : decay);
        }

        // A beat is the bass jumping above its own recent average, not the bass being
        // loud: the bands are levelled against the loudest, so loud is most of the time.
        int low = Math.Max(1, bands / 4);
        double bass = 0d;
        for (int i = 0; i < low; i++) bass += _raw[i];
        bass /= low;

        _bass += (bass - _bass) * (1d - Math.Exp(-dt / 0.12d));
        _bassAverage += (bass - _bassAverage) * (1d - Math.Exp(-dt / 0.45d));

        double hit = Math.Clamp((bass - _bassAverage) * 5d, 0d, 1d);
        _previousBeat = _beat;
        _beat += (hit - _beat) * (1d - Math.Exp(-dt / (hit > _beat ? 0.025d : 0.22d)));
    }

    private void UpdateTint(double dt)
    {
        Color target = Tint && TintSource?.Invoke() is { } color ? color : Colors.White;
        double k = 1d - Math.Exp(-dt / 0.5d);

        static byte Step(byte from, byte to, double k) => (byte)Math.Round(from + ((to - from) * k));

        _tint = Color.FromRgb(Step(_tint.R, target.R, k), Step(_tint.G, target.G, k), Step(_tint.B, target.B, k));
    }

    /// <summary>The spectrum level under a point on the sky, 0..1 across its width.</summary>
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

    // ---- Population --------------------------------------------------------

    private double Next(double min, double max) => min + (_random.NextDouble() * (max - min));

    private void Populate()
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        _stars.Clear();
        int count = (int)Math.Round(width / 100d * _density);

        for (int i = 0; i < count; i++)
        {
            _stars.Add(new Star
            {
                X = Next(0d, width),
                Y = Next(2d, height - 2d),
                // Mostly faint pinpricks, a few brighter ones.
                Radius = Math.Pow(_random.NextDouble(), 2.5d) * 1.1d + 0.45d,
                Base = Next(0.2d, 0.75d),
                Rate = Next(0.4d, 1.8d),
                Phase = Next(0d, Math.Tau),
                Hue = RandomHue(),
                Spiky = _random.NextDouble() < 0.12d,
                Sensitivity = Next(0.85d, 1.15d),
                BobRate = Next(0.15d, 0.5d),
                BobSize = Next(0.3d, 1.2d),
            });
            _stars[^1].Drift = -(1.5d + (_stars[^1].Radius * 5d));
        }

        _clouds.Clear();
        int clouds = Math.Max(1, (int)(width / 600d));
        for (int i = 0; i < clouds; i++)
        {
            _clouds.Add(new Cloud
            {
                X = (i + Next(0.2d, 0.8d)) * width / clouds,
                Y = Next(height * 0.3d, height * 0.7d),
                RadiusX = Next(140d, 260d),
                RadiusY = Next(height * 0.8d, height * 1.4d),
                Drift = Next(-6d, 6d),
                Phase = Next(0d, Math.Tau),
            });
        }

        _constellations.Clear();
        if (_showConstellations) SeedConstellations();

        PopulateSpace();
    }

    /// <summary>One at a time: a single figure reads as a constellation, a row of them as clutter.</summary>
    private int ConstellationTarget => 1;

    /// <summary>Starts the sky with its constellations already at different points in their lives.</summary>
    private void SeedConstellations()
    {
        // Not always one on screen at the start either.
        if (_random.NextDouble() < 0.5d) return;

        for (int i = 0; i < ConstellationTarget; i++)
        {
            if (Spawn() is { } c) c.Age = Next(ConstellationFade, c.Life * 0.7d);
        }
    }

    private Constellation? Spawn()
    {
        double width = ActualWidth, height = ActualHeight;
        if (width < 120d || height < 16d) return null;

        double span = Next(70d, 150d);

        // Somewhere not already taken, if there is somewhere.
        double center = 0d;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            center = EmptySpot(span);
            if (_constellations.TrueForAll(c => Math.Abs(c.Center - center) > span + 40d)) break;
        }

        var constellation = new Constellation { Center = center, Life = Next(20d, 40d), Drift = -Next(3d, 6d) };
        int count = _random.Next(4, 8);

        for (int i = 0; i < count; i++)
        {
            constellation.Stars.Add(new Star
            {
                X = center - span / 2d + (span * (i + Next(0.1d, 0.9d)) / count),
                Y = Next(5d, height - 5d),
                Radius = Next(0.9d, 1.5d),
                Base = Next(0.65d, 0.95d),
                Rate = Next(0.3d, 0.9d),
                Phase = Next(0d, Math.Tau),
                Hue = RandomHue(),
                Spiky = true,
                Sensitivity = Next(0.85d, 1.15d),
                BobRate = Next(0.1d, 0.3d),
                BobSize = Next(0.3d, 0.8d),
            });
        }

        // A chain from left to right, with the odd branch so they are not all zigzags.
        for (int i = 0; i < count - 1; i++) constellation.Edges.Add((i, i + 1));
        if (count >= 5) constellation.Edges.Add((_random.Next(0, count - 3), count - 1 - _random.Next(0, 2)));

        _constellations.Add(constellation);
        return constellation;
    }

    private void UpdateConstellations(double dt)
    {
        if (!_showConstellations) return;

        for (int i = _constellations.Count - 1; i >= 0; i--)
        {
            var c = _constellations[i];
            c.Age += dt;

            // Faster while the bands under it are up.
            double level = 0d;
            foreach (var star in c.Stars) level += LevelAt(star.X / Math.Max(1d, ActualWidth));
            level /= c.Stars.Count;
            c.Spark += dt * (0.5d + (Reactivity * 3d * level));
            if (c.Spark >= c.Edges.Count) c.Spark -= c.Edges.Count;

            if (_constellations[i].Age >= _constellations[i].Life) _constellations.RemoveAt(i);
        }

        // One at a time, so they come and go rather than all changing together.
        if (_constellations.Count < ConstellationTarget && _random.NextDouble() < dt * 0.04d) Spawn();
    }

    private void UpdateMeteors(double dt)
    {
        for (int i = _meteors.Count - 1; i >= 0; i--)
        {
            var m = _meteors[i];
            m.Age += dt;
            m.X += m.Vx * dt;
            m.Y += m.Vy * dt;
            if (m.Age >= m.Life) _meteors.RemoveAt(i);
        }

        if (!ShowMeteors) return;

        _meteorCooldown -= dt;
        _nextMeteor -= dt * (IsPlaying ? 1d + Reactivity : 0.4d);

        bool onset = _beat > 0.7d && _previousBeat <= 0.7d;

        if (_nextMeteor <= 0d || (onset && _meteorCooldown <= 0d && _random.NextDouble() < 0.5d * Reactivity))
        {
            LaunchMeteor();
            _nextMeteor = Next(6d, 14d);
            _meteorCooldown = 0.8d;
        }
    }

    private void LaunchMeteor()
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        double direction = _random.Next(2) == 0 ? -1d : 1d;

        _meteors.Add(new Meteor
        {
            X = Next(width * 0.1d, width * 0.9d),
            Y = Next(1d, height * 0.45d),
            Vx = direction * Next(420d, 820d),
            Vy = Next(12d, 34d),
            Life = Next(0.6d, 1.1d),
            Length = Next(60d, 130d),
        });
    }

    // ---- Drawing -----------------------------------------------------------

    private Color StarColor(double brightness)
    {
        // Bright stars burn toward white; faint ones carry the tint.
        double white = Math.Clamp(brightness * 0.6d, 0d, 1d);
        byte Mix(byte c) => (byte)Math.Round(c + ((255 - c) * white));

        byte alpha = (byte)Math.Round(Math.Clamp(brightness * Brightness, 0d, 1d) * 255d);
        return Color.FromArgb(alpha, Mix(_tint.R), Mix(_tint.G), Mix(_tint.B));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        if (width <= 0) return;

        if (ShowNebula) DrawNebula(dc);
        if (ShowSpace) DrawSpaceBehind(dc);

        double react = Reactivity;

        foreach (var star in _stars)
            DrawStar(dc, star, 1d, react, width);

        if (_showConstellations) DrawConstellations(dc, react, width);

        DrawMeteors(dc);
        if (ShowSpace) DrawSpaceFront(dc);
    }

    /// <summary>A star's color: its own hue, leaning toward the cover's when tinting.</summary>
    private Color HueOf(Star star)
    {
        bool plain = _tint.R > 235 && _tint.G > 235 && _tint.B > 235;
        double k = plain ? 0d : 0.45d;

        // Quantized, so a tint easing in rebuilds each star's brushes a handful of times
        // rather than every frame.
        byte Mix(byte own, byte tint) =>
            (byte)Math.Min(255d, Math.Round((own + ((tint - own) * k)) / 8d) * 8d);

        return Color.FromRgb(Mix(star.Hue.R, _tint.R), Mix(star.Hue.G, _tint.G), Mix(star.Hue.B, _tint.B));
    }

    /// <summary>Opacity steps a star's brushes come in.</summary>
    private const int OpacitySteps = 24;

    private static readonly Dictionary<(Color Color, int Step), (Brush Glow, Brush Core)> StarBrushes = [];

    /// <summary>
    /// A star's glow and core at a color and opacity. The opacity is baked into the
    /// brushes rather than pushed as a layer: an opacity layer per star made the render
    /// thread draw every star off-screen first, every frame, in every sky.
    /// </summary>
    private static (Brush Glow, Brush Core) BrushesFor(Color color, double opacity)
    {
        int step = Math.Clamp((int)Math.Round(opacity * OpacitySteps), 1, OpacitySteps);
        if (StarBrushes.TryGetValue((color, step), out var cached)) return cached;

        // Colors and steps are both coarse, so this stays small; clear it if a long run
        // of cover tints ever fills it.
        if (StarBrushes.Count > 4096) StarBrushes.Clear();

        double k = step / (double)OpacitySteps;
        byte A(double alpha) => (byte)Math.Round(alpha * k);

        // Light, not a disc: bright in the middle and falling away smoothly.
        var glow = new RadialGradientBrush
        {
            GradientStops =
            {
                new GradientStop(Color.FromArgb(A(255), color.R, color.G, color.B), 0d),
                new GradientStop(Color.FromArgb(A(110), color.R, color.G, color.B), 0.18d),
                new GradientStop(Color.FromArgb(A(28), color.R, color.G, color.B), 0.5d),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1d),
            },
        };
        glow.Freeze();

        // The core burns nearly white whatever the star's color.
        byte White(byte c) => (byte)(c + ((255 - c) * 0.7d));
        var core = new SolidColorBrush(Color.FromArgb(A(255), White(color.R), White(color.G), White(color.B)));
        core.Freeze();

        return StarBrushes[(color, step)] = (glow, core);
    }

    /// <summary>Where a star is drawn: a slow bob, and a little lift while the band under it peaks.</summary>
    private double DrawnY(Star star) =>
        star.Y
        + (Math.Sin((_time * star.BobRate * Math.Tau) + star.Phase) * star.BobSize)
        - (Reactivity * PeakAt(star.X) * star.Sensitivity * 2d);

    private void DrawStar(DrawingContext dc, Star star, double fade, double react, double width)
    {
        double level = LevelAt(star.X / width) * star.Sensitivity;
        double hit = PeakAt(star.X) * star.Sensitivity;

        // Mostly a gentle shimmer, with now and then a brief flare.
        double wave = 0.5d + (0.5d * Math.Sin((_time * star.Rate * Math.Tau / 2d) + star.Phase));
        double twinkle = 0.35d + (0.65d * wave * wave * wave);

        double brightness = fade * Math.Clamp(
            (star.Base * twinkle * (1d - (react * 0.35d))) + (react * level * 0.2d) + (react * hit * 0.9d),
            0d, 1d);

        double opacity = brightness * Brightness;
        if (opacity < 0.02d) return;

        var (glowBrush, coreBrush) = BrushesFor(HueOf(star), Math.Min(1d, opacity));

        double radius = star.Radius * (1d + (react * level * 0.2d) + (react * hit * 0.9d));
        var center = new Point(star.X, DrawnY(star));

        double glowRadius = radius * (3.2d + (react * hit * 2.5d));
        dc.DrawEllipse(glowBrush, null, center, glowRadius, glowRadius);

        // Diffraction spikes on the bright ones, flaring out while the band under them peaks.
        if (star.Spiky && brightness > 0.35d)
        {
            double spike = radius * (4.5d + (react * 10d * hit));
            dc.DrawEllipse(glowBrush, null, center, spike, 0.75d);
            dc.DrawEllipse(glowBrush, null, center, 0.75d, spike * 0.8d);
        }

        dc.DrawEllipse(coreBrush, null, center, radius * 0.65d, radius * 0.65d);
    }

    private void DrawConstellations(DrawingContext dc, double react, double width)
    {
        foreach (var c in _constellations)
        {
            double fadeIn = Math.Clamp(c.Age / ConstellationFade, 0d, 1d);
            double fadeOut = Math.Clamp((c.Life - c.Age) / ConstellationFade, 0d, 1d);
            double fade = Math.Min(fadeIn, fadeOut);

            double level = 0d;
            foreach (var s in c.Stars) level += LevelAt(s.X / width);
            level /= c.Stars.Count;

            // Pale, leaning toward the cover's color: a line of light, not a gray thread.
            var line = Color.FromRgb(
                (byte)((_tint.R + 255) / 2), (byte)((_tint.G + 255) / 2), (byte)((_tint.B + 255) / 2));

            double glow = Math.Clamp((0.22d + (react * ((0.3d * level) + (0.6d * PeakAt(c.Center))))) * fade * Brightness, 0d, 1d);

            var haze = new Pen(new SolidColorBrush(Color.FromArgb((byte)(glow * 70d), line.R, line.G, line.B)), 3.5d)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            var thread = new Pen(new SolidColorBrush(Color.FromArgb((byte)(glow * 255d), line.R, line.G, line.B)), 0.9d)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };

            // The lines trace themselves in one after another as it appears.
            double drawn = fadeIn * c.Edges.Count;

            for (int i = 0; i < c.Edges.Count; i++)
            {
                double part = Math.Clamp(drawn - i, 0d, 1d);
                if (part <= 0d) break;

                var a = c.Stars[c.Edges[i].A];
                var b = c.Stars[c.Edges[i].B];
                double ay = DrawnY(a), by = DrawnY(b);
                var from = new Point(a.X, ay);
                var to = new Point(a.X + ((b.X - a.X) * part), ay + ((by - ay) * part));
                dc.DrawLine(haze, from, to);
                dc.DrawLine(thread, from, to);
            }

            foreach (var s in c.Stars) DrawStar(dc, s, fade, react, width);

            if (fadeIn >= 1d && c.Edges.Count > 0) DrawSpark(dc, c, line, fade, react);
        }
    }

    /// <summary>A point of light running along the constellation's lines, brightest where the music under it peaks.</summary>
    private void DrawSpark(DrawingContext dc, Constellation c, Color color, double fade, double react)
    {
        int edge = Math.Min((int)c.Spark, c.Edges.Count - 1);
        double t = c.Spark - edge;

        var a = c.Stars[c.Edges[edge].A];
        var b = c.Stars[c.Edges[edge].B];
        double ay = DrawnY(a), by = DrawnY(b);
        var at = new Point(a.X + ((b.X - a.X) * t), ay + ((by - ay) * t));

        double hit = PeakAt(at.X);
        double strength = Math.Clamp(fade * Brightness * (0.35d + (react * 0.65d * hit)), 0d, 1d);
        if (strength < 0.03d) return;

        var brush = new RadialGradientBrush(
            Color.FromArgb(255, color.R, color.G, color.B),
            Color.FromArgb(0, color.R, color.G, color.B));

        double radius = 3d + (react * hit * 5d);
        dc.PushOpacity(strength);
        dc.DrawEllipse(brush, null, at, radius, radius);
        dc.DrawEllipse(Brushes.White, null, at, 0.9d, 0.9d);
        dc.Pop();
    }

    private void DrawMeteors(DrawingContext dc)
    {
        foreach (var m in _meteors)
        {
            double life = Math.Sin(Math.PI * Math.Clamp(m.Age / m.Life, 0d, 1d));
            double speed = Math.Sqrt((m.Vx * m.Vx) + (m.Vy * m.Vy));
            double length = m.Length * Math.Min(1d, m.Age * 5d);

            var head = new Point(m.X, m.Y);
            var tail = new Point(m.X - (m.Vx / speed * length), m.Y - (m.Vy / speed * length));

            var color = StarColor(life);
            var brush = new LinearGradientBrush(
                Color.FromArgb(0, color.R, color.G, color.B), color, tail, head)
            {
                MappingMode = BrushMappingMode.Absolute,
            };

            dc.DrawLine(new Pen(brush, 1.4d) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, tail, head);
            dc.DrawEllipse(new SolidColorBrush(color), null, head, 1.4d, 1.4d);
        }
    }

    private void DrawNebula(DrawingContext dc)
    {
        double react = Reactivity;

        // Untinted, a white nebula reads as fog; a deep blue reads as sky.
        bool plain = _tint.R > 235 && _tint.G > 235 && _tint.B > 235;
        var hue = plain ? Color.FromRgb(70, 95, 210) : _tint;

        foreach (var cloud in _clouds)
        {
            double breathe = 0.5d + (0.5d * Math.Sin((_time * 0.25d) + cloud.Phase));
            double strength = (0.07d + (0.05d * breathe) + (react * ((0.12d * _bass) + (0.15d * PeakAt(cloud.X))))) * Brightness;
            byte alpha = (byte)Math.Round(Math.Clamp(strength, 0d, 1d) * 255d);

            var brush = new RadialGradientBrush(
                Color.FromArgb(alpha, hue.R, hue.G, hue.B),
                Color.FromArgb(0, hue.R, hue.G, hue.B));

            double x = cloud.X + (Math.Sin((_time * 0.05d) + cloud.Phase) * 30d) + (cloud.Drift * Math.Sin(_time * 0.11d));
            double swell = 1d + (react * _bass * 0.15d);

            dc.DrawEllipse(brush, null, new Point(x, cloud.Y), cloud.RadiusX * swell, cloud.RadiusY * swell);
        }
    }
}
