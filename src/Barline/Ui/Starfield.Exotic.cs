using System.Windows;
using System.Windows.Media;

namespace Barline.Ui;

/// <summary>
/// The stranger things in the sky: a black hole with its accretion disk, supernovas
/// that flare and leave an expanding shell, a few tumbling asteroids, and now and then
/// a UFO. Like everything else, each one reacts only when the part of the music under
/// it peaks.
/// </summary>
internal sealed partial class Starfield
{
    private sealed class BlackHole
    {
        public double X, Y, BaseX, BaseY, Radius, Tilt, Orbit, Peak, Phase;
    }

    private sealed class Supernova
    {
        public double X, Y, Age;
        public Color Hue;
        public const double Life = 7d;
    }

    private sealed class Asteroid
    {
        public double X, Y, Size, Angle, Spin, Drift, Phase;
        public Geometry Shape = Geometry.Empty;
        public Brush Fill = Brushes.Gray;
    }

    private sealed class Ufo
    {
        public double X, Y, Vx, Age, Life, Beam;
    }

    private readonly List<BlackHole> _blackHoles = [];
    private readonly List<Supernova> _supernovas = [];
    private readonly List<Asteroid> _asteroids = [];
    private Ufo? _ufo;
    private double _supernovaClock = 0.4d, _ufoClock = 0.3d, _supernovaDue = 1d, _ufoDue = 1d;

    /// <summary>Supernova shell colors: the hydrogen red, oxygen teal and sulfur gold of real remnants.</summary>
    private static readonly Color[] RemnantHues =
    [
        Color.FromRgb(255, 110, 140),
        Color.FromRgb(90, 230, 220),
        Color.FromRgb(255, 200, 110),
        Color.FromRgb(170, 140, 255),
    ];

    // ---- Setting up --------------------------------------------------------

    private void AddBlackHole()
    {
        double height = ActualHeight;
        double radius = Math.Min(6d, height * 0.13d);

        // Room for the disk and its drift either side.
        double x = PlaceSpot((radius * 3.8d) + 20d);
        double y = height * Next(0.42d, 0.58d);

        _blackHoles.Add(new BlackHole
        {
            X = x,
            Y = y,
            BaseX = x,
            BaseY = y,
            Phase = Next(0d, Math.Tau),
            Radius = radius,
            Tilt = Next(-10d, 10d),
            Orbit = Next(0d, 20d),
        });
    }

    private void AddAsteroid(double x)
    {
        double size = Next(1.8d, 3.6d);

        // A lumpy rock: seven points at uneven distances from the middle.
        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            const int points = 7;
            for (int k = 0; k < points; k++)
            {
                double a = k * Math.Tau / points;
                double r = size * Next(0.7d, 1.15d);
                var p = new Point(Math.Cos(a) * r, Math.Sin(a) * r);
                if (k == 0) g.BeginFigure(p, isFilled: true, isClosed: true);
                else g.LineTo(p, true, true);
            }
        }
        shape.Freeze();

        // Lit from the upper left, like everything else up here.
        var fill = new LinearGradientBrush(Color.FromRgb(170, 160, 150), Color.FromRgb(45, 40, 38), 45d);
        fill.Freeze();

        _asteroids.Add(new Asteroid
        {
            X = x,
            Y = Next(6d, ActualHeight - 6d),
            Size = size,
            Angle = Next(0d, 360d),
            Spin = Next(-40d, 40d),
            Drift = -Next(4d, 10d),
            Phase = Next(0d, Math.Tau),
            Shape = shape,
            Fill = fill,
        });
    }

    // ---- Motion ------------------------------------------------------------

    private void UpdateExotic(double dt)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0) return;

        foreach (var hole in _blackHoles)
        {
            hole.Peak = Math.Max(hole.Peak * Math.Exp(-dt / 0.3d), PeakAt(hole.X));

            // Its clock runs faster while the music under it peaks.
            hole.Orbit += dt * (1d + (hole.Peak * Reactivity * 2.5d));

            // A slow drift back and forth in its stretch of sky, and a gentle bob.
            hole.X = hole.BaseX + (Math.Sin((_time * 0.06d) + hole.Phase) * 16d);
            hole.Y = hole.BaseY + (Math.Sin((_time * 0.21d) + hole.Phase) * 1.5d);
        }

        foreach (var a in _asteroids)
        {
            a.X += a.Drift * dt;
            a.Angle += a.Spin * dt;
            if (a.X < -10d) a.X += width + 20d;
        }

        for (int i = _supernovas.Count - 1; i >= 0; i--)
        {
            _supernovas[i].Age += dt;
            if (_supernovas[i].Age >= Supernova.Life) _supernovas.RemoveAt(i);
        }

        if (Due(ref _supernovaClock, ref _supernovaDue, SupernovaRate, dt))
        {
            _supernovas.Add(new Supernova
            {
                X = EmptySpot(60d),
                Y = Next(height * 0.3d, height * 0.7d),
                Hue = RemnantHues[_random.Next(RemnantHues.Length)],
            });
        }

        if (_ufo is { } ufo)
        {
            ufo.Age += dt;
            ufo.X += ufo.Vx * dt;

            // The beam comes down while the music under it is up.
            double wanted = PeakAt(ufo.X) > 0.25d ? 1d : 0d;
            ufo.Beam += (wanted - ufo.Beam) * (1d - Math.Exp(-dt / 0.15d));

            if (ufo.Age >= ufo.Life) _ufo = null;
        }

        if (Due(ref _ufoClock, ref _ufoDue, UfoRate, dt) && _ufo is null)
        {
            double direction = _random.Next(2) == 0 ? -1d : 1d;
            double speed = Next(60d, 95d);
            _ufo = new Ufo
            {
                X = direction < 0 ? width + 15d : -15d,
                Y = height * Next(0.28d, 0.4d),
                Vx = direction * speed,
                Life = (width + 30d) / speed,
            };
        }
    }

    // ---- Drawing -----------------------------------------------------------

    private void DrawExoticBehind(DrawingContext dc)
    {
        foreach (var nova in _supernovas) DrawSupernovaShell(dc, nova);
    }

    private void DrawExoticFront(DrawingContext dc)
    {
        foreach (var a in _asteroids) DrawAsteroid(dc, a);
        foreach (var hole in _blackHoles) DrawBlackHole(dc, hole);
        foreach (var nova in _supernovas) DrawSupernovaFlash(dc, nova);
        if (_ufo is { } ufo) DrawUfo(dc, ufo);
    }

    private void DrawBlackHole(DrawingContext dc, BlackHole h) =>
        BlackHoleArt.Draw(dc, new Point(h.X, h.Y), h.Radius, h.Tilt, h.Orbit, _time, h.Peak * Reactivity, Brightness, _tint);

    private void DrawSupernovaShell(DrawingContext dc, Supernova n)
    {
        if (n.Age < 0.2d) return;

        double s = (n.Age - 0.2d) / (Supernova.Life - 0.2d);
        double fade = Math.Pow(1d - s, 1.5d);
        double radius = 3d + (26d * Math.Sqrt(s));
        double peak = PeakAt(n.X) * Reactivity;
        double alpha = Math.Clamp(fade * Brightness * (0.75d + (0.5d * peak)), 0d, 1d);
        var center = new Point(n.X, n.Y);

        dc.PushOpacity(alpha);

        // A faint filled cloud inside a brighter shell, like a remnant still expanding.
        var cloud = new RadialGradientBrush(
            Color.FromArgb(0, n.Hue.R, n.Hue.G, n.Hue.B),
            Color.FromArgb(60, n.Hue.R, n.Hue.G, n.Hue.B));
        dc.DrawEllipse(cloud, null, center, radius, radius * 0.85d);

        var shell = new Pen(new SolidColorBrush(n.Hue), 0.5d + (1.4d * (1d - s)));
        dc.DrawEllipse(null, shell, center, radius, radius * 0.85d);
        dc.Pop();
    }

    private void DrawSupernovaFlash(DrawingContext dc, Supernova n)
    {
        // A quarter second to blaze up, then a fast fade to the small remnant left behind.
        double flash = n.Age < 0.25d ? n.Age / 0.25d : Math.Exp(-(n.Age - 0.25d) / 0.6d);
        double remnant = Math.Clamp(1d - (n.Age / Supernova.Life), 0d, 1d) * 0.6d;
        double strength = Math.Clamp(Math.Max(flash, remnant) * Brightness, 0d, 1d);
        if (strength < 0.02d) return;

        var center = new Point(n.X, n.Y);
        var glow = new RadialGradientBrush(Color.FromArgb(255, 255, 255, 255), Color.FromArgb(0, n.Hue.R, n.Hue.G, n.Hue.B));

        dc.PushOpacity(strength);
        double halo = 2d + (12d * flash);
        dc.DrawEllipse(glow, null, center, halo, halo);

        double spike = 4d + (34d * flash);
        dc.DrawEllipse(glow, null, center, spike, 0.9d);
        dc.DrawEllipse(glow, null, center, 0.9d, spike * 0.6d);

        dc.DrawEllipse(Brushes.White, null, center, 1.2d, 1.2d);
        dc.Pop();
    }

    private void DrawAsteroid(DrawingContext dc, Asteroid a)
    {
        double y = a.Y + (Math.Sin((_time * 0.4d) + a.Phase) * 1.5d);
        double peak = PeakAt(a.X) * Reactivity;

        dc.PushOpacity(Math.Clamp(Brightness * (0.75d + (0.25d * peak)), 0d, 1d));
        dc.PushTransform(new TranslateTransform(a.X, y));
        dc.PushTransform(new RotateTransform(a.Angle));
        dc.DrawGeometry(a.Fill, null, a.Shape);
        dc.Pop();
        dc.Pop();

        // A glint off the rock while the music under it is up.
        if (peak > 0.2d)
        {
            var glint = new RadialGradientBrush(Color.FromArgb(220, 255, 250, 235), Color.FromArgb(0, 255, 250, 235));
            dc.PushOpacity(peak);
            dc.DrawEllipse(glint, null, new Point(a.X - (a.Size * 0.4d), y - (a.Size * 0.4d)), 2.2d, 2.2d);
            dc.Pop();
        }

        dc.Pop();
    }

    private void DrawUfo(DrawingContext dc, Ufo u)
    {
        double fade = Math.Min(1d, Math.Min(u.Age / 1d, (u.Life - u.Age) / 1d));
        if (fade <= 0d) return;

        double y = u.Y + (Math.Sin(u.Age * 3d) * 1.8d);
        double tilt = Math.Sin(u.Age * 2d) * 6d;
        var c = new Point(u.X, y);
        double height = ActualHeight;

        dc.PushOpacity(Math.Clamp(fade * Brightness, 0d, 1d));

        // The tractor beam, fanning out to the bottom of the taskbar.
        if (u.Beam > 0.02d)
        {
            var beam = new StreamGeometry();
            using (var g = beam.Open())
            {
                g.BeginFigure(new Point(c.X - 3d, c.Y + 2d), true, true);
                g.LineTo(new Point(c.X + 3d, c.Y + 2d), true, false);
                g.LineTo(new Point(c.X + 11d, height), true, false);
                g.LineTo(new Point(c.X - 11d, height), true, false);
            }
            beam.Freeze();

            var light = new LinearGradientBrush(
                Color.FromArgb((byte)(110 * u.Beam), 170, 255, 190),
                Color.FromArgb(0, 170, 255, 190),
                90d);
            dc.DrawGeometry(light, null, beam);
        }

        dc.PushTransform(new RotateTransform(tilt, c.X, c.Y));

        // A glass dome on a metal saucer.
        var dome = new RadialGradientBrush(Color.FromArgb(220, 200, 250, 255), Color.FromArgb(120, 60, 150, 200))
        {
            GradientOrigin = new Point(0.35d, 0.3d),
        };
        dc.PushClip(new RectangleGeometry(new Rect(c.X - 5d, c.Y - 6d, 10d, 6d)));
        dc.DrawEllipse(dome, null, new Point(c.X, c.Y - 0.5d), 3.8d, 3.6d);
        dc.Pop();

        var hull = new LinearGradientBrush(Color.FromRgb(215, 220, 230), Color.FromRgb(80, 85, 100), 90d);
        dc.DrawEllipse(hull, null, c, 9.5d, 2.6d);

        // Rim lights chasing round.
        for (int k = 0; k < 5; k++)
        {
            double x = c.X - 7d + (k * 3.5d);
            bool on = ((int)(u.Age * 8d) + k) % 3 == 0;
            var color = on ? Color.FromRgb(255, 230, 120) : Color.FromRgb(120, 90, 60);
            dc.DrawEllipse(new SolidColorBrush(color), null, new Point(x, c.Y + 0.4d), 0.7d, 0.7d);
        }

        dc.Pop();
        dc.Pop();
    }
}
