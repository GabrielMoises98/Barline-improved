using System.Windows;
using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// The bigger things in the sky: a spiral galaxy, a pulsar that flashes
/// when the music under it peaks, a slow comet now and then, and satellites blinking across.
/// </summary>
/// <remarks>
/// The galaxy and the pulsar sit in the stretches of taskbar that are
/// usually empty, between the widget and the centered icons and between the icons and
/// the tray, so they never sit on top of something you need to click on.
/// </remarks>
internal sealed partial class Starfield
{
    private sealed class Galaxy
    {
        public double X, Y, Size, Tilt, Spin;
        public readonly List<(double Radius, double Angle, double Dot, double Light)> Dots = [];
    }

    private sealed class Comet
    {
        public double X, Y, Vx, Vy, Age, Life, Tail;
    }

    private sealed class Satellite
    {
        public double X, Y, Vx, Age, Life, BlinkPhase;
    }

    private readonly List<Comet> _comets = [];
    private readonly List<Satellite> _satellites = [];
    private sealed class Pulsar
    {
        public Point At;
        public double Flash, Spin;
    }

    private readonly List<Galaxy> _galaxies = [];
    private readonly List<Pulsar> _pulsars = [];

    // Each passing thing has a clock that fills at its rate and fires it when full, so
    // a rate changed mid-wait takes effect at once rather than after the old wait.
    private double _cometClock = 0.6d, _satelliteClock = 0.7d;
    private double _cometDue = 1d, _satelliteDue = 1d;

    /// <summary>The middles and half-widths of what is already placed, so nothing lands on anything else.</summary>
    private readonly List<(double X, double Half)> _taken = [];

    // ---- Amounts -------------------------------------------------------------

    private int _galaxyCount = 3, _blackHoleCount = 1, _pulsarCount = 4, _asteroidCount = 4;

    public int GalaxyCount { get => _galaxyCount; set { if (_galaxyCount != value) { _galaxyCount = value; PopulateSpace(); } } }

    public int BlackHoleCount { get => _blackHoleCount; set { if (_blackHoleCount != value) { _blackHoleCount = value; PopulateSpace(); } } }

    public int PulsarCount { get => _pulsarCount; set { if (_pulsarCount != value) { _pulsarCount = value; PopulateSpace(); } } }

    public int AsteroidCount { get => _asteroidCount; set { if (_asteroidCount != value) { _asteroidCount = value; PopulateSpace(); } } }

    /// <summary>How many of each passing thing to expect in ten minutes. Zero for none.</summary>
    public double SupernovaRate { get; set; } = 9d;

    public double CometRate { get; set; } = 10d;

    public double SatelliteRate { get; set; } = 10d;

    public double UfoRate { get; set; } = 3d;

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

    /// <summary>
    /// A clear spot for something <paramref name="half"/> either side of its middle,
    /// in an empty stretch and away from everything already placed. If the sky is too
    /// crowded to find one, the best of the tries.
    /// </summary>
    private double PlaceSpot(double half)
    {
        double best = EmptySpot(half * 2d), bestGap = double.MinValue;

        for (int attempt = 0; attempt < 30; attempt++)
        {
            double x = EmptySpot(half * 2d);
            double gap = double.MaxValue;
            foreach (var (tx, th) in _taken) gap = Math.Min(gap, Math.Abs(x - tx) - th - half);

            if (gap >= 10d) { best = x; break; }
            if (gap > bestGap) { best = x; bestGap = gap; }
        }

        _taken.Add((best, half));
        return best;
    }

    /// <summary>A galaxy, a black hole, a pulsar, supernovas, asteroids, comets, satellites and the odd UFO.</summary>
    public bool ShowSpace { get; set; } = true;

    // ---- Where things go ---------------------------------------------------

    /// <summary>
    /// The usually empty stretches of the taskbar: between the widget and the centered
    /// icons, and between the icons and the tray. In logical pixels.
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

    /// <summary>A center for something <paramref name="span"/> wide, inside an empty zone.</summary>
    private double EmptySpot(double span)
    {
        var zones = EmptyZones();
        var (from, to) = zones[_random.Next(zones.Length)];

        double low = from + (span / 2d), high = to - (span / 2d);
        return high > low ? Next(low, high) : (from + to) / 2d;
    }

    private void PopulateSpace()
    {
        double width = ActualWidth, height = ActualHeight;

        _galaxies.Clear();
        _pulsars.Clear();
        _blackHoles.Clear();
        _asteroids.Clear();
        _taken.Clear();
        if (width < 400d || height < 20d) return;

        // The biggest first, while there is the most room.
        for (int i = 0; i < _blackHoleCount; i++) AddBlackHole();
        for (int i = 0; i < _galaxyCount; i++) AddGalaxy();

        for (int i = 0; i < _pulsarCount; i++)
            _pulsars.Add(new Pulsar { At = new Point(PlaceSpot(14d), height * Next(0.25d, 0.75d)), Spin = Next(0d, Math.Tau) });

        for (int i = 0; i < _asteroidCount; i++) AddAsteroid(Next(0d, width));
    }

    private void AddGalaxy()
    {
        double height = ActualHeight;
        double size = Math.Min(30d, height * 0.6d);

        var galaxy = new Galaxy
        {
            X = PlaceSpot(size * 1.25d),
            Y = height * Next(0.4d, 0.6d),
            Size = size,
            Tilt = Next(-0.5d, 0.5d),
            Spin = Next(0d, Math.Tau),
        };

        for (int arm = 0; arm < 2; arm++)
        {
            for (int k = 0; k < 26; k++)
            {
                double along = k / 26d;
                galaxy.Dots.Add((
                    along,
                    (along * 2.8d * Math.PI) + (arm * Math.PI) + Next(-0.15d, 0.15d),
                    Next(0.4d, 0.85d),
                    (1d - along) * Next(0.6d, 1d)));
            }
        }

        _galaxies.Add(galaxy);
    }

    // ---- Motion ------------------------------------------------------------

    private void UpdateSpace(double dt)
    {
        if (!ShowSpace) return;

        double width = ActualWidth, height = ActualHeight;

        UpdateExotic(dt);

        // Galaxies turn slowly, a little faster with the mids.
        foreach (var g in _galaxies)
            g.Spin += dt * (0.08d + (Reactivity * LevelAt(g.X / Math.Max(1d, width)) * 0.35d));

        // The pulsar flashes when the band under it peaks, and its beams sweep round.
        foreach (var p in _pulsars)
        {
            p.Flash = Math.Max(p.Flash * Math.Exp(-dt / 0.22d), PeakAt(p.At.X));
            p.Spin += dt * (0.6d + (p.Flash * 3d));
        }

        for (int i = _comets.Count - 1; i >= 0; i--)
        {
            var c = _comets[i];
            c.Age += dt;
            c.X += c.Vx * dt;
            c.Y += c.Vy * dt;
            if (c.Age >= c.Life) _comets.RemoveAt(i);
        }

        if (Due(ref _cometClock, ref _cometDue, CometRate, dt) && width > 0)
        {
            double direction = _random.Next(2) == 0 ? -1d : 1d;
            double speed = Next(70d, 130d);
            _comets.Add(new Comet
            {
                X = direction < 0 ? width + 20d : -20d,
                Y = height * Next(0.3d, 0.7d),
                Vx = direction * speed,
                Vy = Next(-3d, 3d),
                Life = (width + 260d) / speed,
                Tail = Next(140d, 240d),
            });
        }

        for (int i = _satellites.Count - 1; i >= 0; i--)
        {
            var s = _satellites[i];
            s.Age += dt;
            s.X += s.Vx * dt;
            if (s.Age >= s.Life) _satellites.RemoveAt(i);
        }

        if (Due(ref _satelliteClock, ref _satelliteDue, SatelliteRate, dt) && width > 0)
        {
            double direction = _random.Next(2) == 0 ? -1d : 1d;
            double speed = Next(35d, 60d);
            _satellites.Add(new Satellite
            {
                X = direction < 0 ? width + 5d : -5d,
                Y = Next(4d, height * 0.35d),
                Vx = direction * speed,
                Life = (width + 10d) / speed,
                BlinkPhase = Next(0d, 1.2d),
            });
        }
    }

    // ---- Drawing -----------------------------------------------------------

    /// <summary>What sits behind the stars: the galaxy.</summary>
    private void DrawSpaceBehind(DrawingContext dc)
    {
        foreach (var g in _galaxies) DrawGalaxy(dc, g);
        DrawExoticBehind(dc);
    }

    /// <summary>What sits in front: the pulsar, comets and satellites.</summary>
    private void DrawSpaceFront(DrawingContext dc)
    {
        foreach (var p in _pulsars) DrawPulsar(dc, p);
        foreach (var comet in _comets) DrawComet(dc, comet);
        foreach (var satellite in _satellites) DrawSatellite(dc, satellite);
        DrawExoticFront(dc);
    }

    private void DrawGalaxy(DrawingContext dc, Galaxy g)
    {
        double width = Math.Max(1d, ActualWidth);
        double react = Reactivity;
        double glow = Math.Clamp((0.55d + (react * ((0.5d * LevelAt(g.X / width)) + (0.6d * PeakAt(g.X))))) * Brightness, 0d, 1d);

        var center = new Point(g.X, g.Y);
        dc.PushTransform(new RotateTransform(g.Tilt * 180d / Math.PI, g.X, g.Y));
        dc.PushOpacity(glow);

        // A faint disc in the cover's color, then the warm core.
        var halo = new RadialGradientBrush(
            Color.FromArgb(70, _tint.R, _tint.G, _tint.B),
            Color.FromArgb(0, _tint.R, _tint.G, _tint.B));
        dc.DrawEllipse(halo, null, center, g.Size * 1.2d, g.Size * 0.5d);

        var core = new RadialGradientBrush(Color.FromArgb(230, 255, 240, 215), Color.FromArgb(0, 255, 225, 190));
        dc.DrawEllipse(core, null, center, g.Size * 0.4d, g.Size * 0.18d);

        // Two spiral arms of tiny stars, seen at an angle, so the circle squashes flat.
        foreach (var (radius, angle, dot, light) in g.Dots)
        {
            double a = angle + g.Spin;
            double r = radius * g.Size;
            var at = new Point(g.X + (Math.Cos(a) * r), g.Y + (Math.Sin(a) * r * 0.38d));
            byte alpha = (byte)Math.Round(Math.Clamp(light, 0d, 1d) * 220d);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(alpha, 225, 230, 255)), null, at, dot, dot);
        }

        dc.Pop();
        dc.Pop();
    }

    private void DrawPulsar(DrawingContext dc, Pulsar p)
    {
        double flash = p.Flash * Reactivity;
        var at = p.At;
        double strength = Math.Clamp((0.4d + (flash * 0.6d)) * Brightness, 0d, 1d);
        var color = Color.FromRgb(180, 215, 255);

        var glow = new RadialGradientBrush(
            Color.FromArgb(255, color.R, color.G, color.B),
            Color.FromArgb(0, color.R, color.G, color.B));

        dc.PushOpacity(strength);

        // Two beams sweeping round, longest the instant it flashes.
        double beam = 5d + (flash * 22d);
        dc.PushTransform(new RotateTransform(p.Spin * 180d / Math.PI, at.X, at.Y));
        dc.DrawEllipse(glow, null, at, beam, 0.8d);
        dc.DrawEllipse(glow, null, at, 0.8d, beam * 0.6d);
        dc.Pop();

        double halo = 3d + (flash * 6d);
        dc.DrawEllipse(glow, null, at, halo, halo);
        dc.DrawEllipse(Brushes.White, null, at, 1.1d, 1.1d);
        dc.Pop();
    }

    private void DrawComet(DrawingContext dc, Comet c)
    {
        // In and out gently over its first and last couple of seconds.
        double fade = Math.Min(1d, Math.Min(c.Age / 2d, (c.Life - c.Age) / 2d));
        if (fade <= 0d) return;

        double speed = Math.Sqrt((c.Vx * c.Vx) + (c.Vy * c.Vy));
        var head = new Point(c.X, c.Y);
        var tail = new Point(c.X - (c.Vx / speed * c.Tail), c.Y - (c.Vy / speed * c.Tail));

        var ion = Color.FromRgb(150, 200, 255);
        var dust = Color.FromRgb(255, 235, 200);

        dc.PushOpacity(Math.Clamp(fade * Brightness, 0d, 1d));

        // A wide faint dust tail and a thin bright ion tail.
        var wide = new LinearGradientBrush(Color.FromArgb(0, dust.R, dust.G, dust.B), Color.FromArgb(70, dust.R, dust.G, dust.B), tail, head)
        {
            MappingMode = BrushMappingMode.Absolute,
        };
        var thin = new LinearGradientBrush(Color.FromArgb(0, ion.R, ion.G, ion.B), Color.FromArgb(220, ion.R, ion.G, ion.B), tail, head)
        {
            MappingMode = BrushMappingMode.Absolute,
        };
        dc.DrawLine(new Pen(wide, 4d) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, tail, head);
        dc.DrawLine(new Pen(thin, 1.2d) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, tail, head);

        var coma = new RadialGradientBrush(Color.FromArgb(220, 230, 245, 255), Color.FromArgb(0, ion.R, ion.G, ion.B));
        dc.DrawEllipse(coma, null, head, 5d, 5d);
        dc.DrawEllipse(Brushes.White, null, head, 1.3d, 1.3d);
        dc.Pop();
    }

    private void DrawSatellite(DrawingContext dc, Satellite s)
    {
        var at = new Point(s.X, s.Y);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(170 * Brightness), 230, 230, 240)), null, at, 0.8d, 0.8d);

        // A red beacon, a short blink every second and a bit.
        if ((s.Age + s.BlinkPhase) % 1.2d < 0.12d)
        {
            var beacon = new RadialGradientBrush(Color.FromArgb(255, 255, 80, 70), Color.FromArgb(0, 255, 60, 50));
            dc.DrawEllipse(beacon, null, at, 3d, 3d);
        }
    }
}
