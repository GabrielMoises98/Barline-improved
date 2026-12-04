using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Barline.Audio;
using Barline.Ui;
using Xunit;

namespace Barline.Tests;

/// <summary>The deep sea, and Blend putting it behind the beat effect in place of the night sky.</summary>
public sealed class OceanFieldTests
{
    private const double Width = 1920d, Height = 48d;

    [Fact]
    public void The_sea_lights_up_with_music()
    {
        OnSta(() =>
        {
            var sea = new Sea();
            sea.Run(8d);

            var pixels = Pixels(sea.Render());
            int lit = 0;
            for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] >= 8) lit++;

            // Plankton, light from the surface, kelp and jellyfish: a good deal of the bar,
            // though far from all of it.
            Assert.InRange(lit, 2000, (int)(Width * Height * 0.9d));
        });
    }

    [Fact]
    public void The_sea_draws_nothing_but_light()
    {
        OnSta(() =>
        {
            var sea = new Sea();
            sea.Run(8d);

            // The icons read through it only if it never darkens the taskbar: every pixel it
            // touches at all is a bright color, however faint.
            var pixels = Pixels(sea.Render());
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte alpha = pixels[i + 3];
                if (alpha < 8) continue;

                // Premultiplied, so the brightest channel over the alpha is the color's own.
                double brightest = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) / (double)alpha;
                Assert.True(brightest >= 0.4d, $"a dark pixel at {i / 4 % (int)Width},{i / 4 / (int)Width}: {brightest:0.00}");
            }
        });
    }

    [Fact]
    public void Paused_it_still_glows_but_less()
    {
        OnSta(() =>
        {
            var playing = new Sea();
            playing.Run(8d);

            var paused = new Sea();
            paused.Field.IsPlaying = false;
            paused.Run(8d);

            double still = Light(paused.Render());
            Assert.True(still > 0d);
            Assert.True(still < Light(playing.Render()));
        });
    }

    [Fact]
    public void Zero_turns_each_thing_off()
    {
        OnSta(() =>
        {
            var sea = new Sea();
            sea.Field.Density = 0;
            sea.Field.JellyCount = 0;
            sea.Field.KelpCount = 0;
            sea.Field.ShaftCount = 0;
            sea.Field.BubbleAmount = 0d;
            sea.Field.ShoalRate = 0d;
            sea.Field.MantaRate = 0d;
            sea.Run(8d);

            Assert.Equal(0d, Light(sea.Render()));
        });
    }

    [Fact]
    public void More_of_everything_is_more_light()
    {
        OnSta(() =>
        {
            var some = new Sea();
            some.Run(4d);

            var more = new Sea();
            more.Field.Density = 12;
            more.Field.JellyCount = 6;
            more.Field.KelpCount = 8;
            more.Field.ShaftCount = 10;
            more.Run(4d);

            Assert.True(Light(more.Render()) > Light(some.Render()));
        });
    }

    [Fact]
    public void The_tint_arrives_at_the_covers_color_rather_than_stopping_short()
    {
        OnSta(() =>
        {
            var cover = Color.FromRgb(200, 100, 50);
            var sea = new Sea();
            sea.Field.Tint = true;
            sea.Field.TintSource = () => cover;

            // Ten easing times: in whole steps it stalled a dozen shades short.
            sea.Run(5d);

            Assert.Equal(cover, sea.Field.CurrentTint);
        });
    }

    [Fact]
    public void Blend_swaps_its_backdrop_and_carries_the_music_over()
    {
        OnSta(() =>
        {
            var sky = new Starfield();
            var ocean = new OceanField();
            var blend = new BlendField(sky, new BeatField(), new MusicEar()) { IsPlaying = true };

            blend.UseBackdrop(ocean);

            Assert.Same(ocean, blend.Backdrop);
            Assert.Same(ocean, blend.Children[0]);
            Assert.Equal(2, blend.Children.Count);
            Assert.True(ocean.IsPlaying);

            blend.UseBackdrop(sky);

            Assert.Same(sky, blend.Children[0]);
            Assert.Equal(2, blend.Children.Count);
        });
    }

    /// <summary>
    /// A sea laid out across a 1920-wide taskbar and playing a steady 120 BPM: a kick in
    /// the bass every half second, hats up top every quarter, and a slowly moving middle.
    /// </summary>
    private sealed class Sea
    {
        private double _time;

        public Sea()
        {
            Field = new OceanField
            {
                BandCount = () => 32,
                IsPlaying = true,
                Tint = false,
                LevelSource = Music,
            };

            Field.Measure(new Size(Width, Height));
            Field.Arrange(new Rect(0d, 0d, Width, Height));
            Field.UpdateLayout();
        }

        public OceanField Field { get; }

        public void Run(double seconds)
        {
            const double Step = 1d / 60d;
            for (double t = 0d; t < seconds; t += Step)
            {
                _time += Step;
                Field.Update(Step);
            }
        }

        public RenderTargetBitmap Render()
        {
            Field.InvalidateVisual();
            Field.Arrange(new Rect(0d, 0d, Width, Height));

            var bitmap = new RenderTargetBitmap((int)Width, (int)Height, 96d, 96d, PixelFormats.Pbgra32);
            bitmap.Render(Field);
            return bitmap;
        }

        private bool Music(double[] levels)
        {
            double kick = Math.Exp(-(_time % 0.5d) / 0.08d);
            double hat = Math.Exp(-((_time + 0.125d) % 0.25d) / 0.03d);

            for (int i = 0; i < levels.Length; i++)
            {
                double f = (double)i / (levels.Length - 1);
                double body = 0.45d + (0.3d * Math.Sin((_time * 1.7d) + (i * 0.6d)));
                double level = f < 0.25d ? 0.2d + (0.8d * kick) : f > 0.6d ? (body * 0.6d) + (0.5d * hat) : body;
                levels[i] = Math.Clamp(level, 0d, 1d);
            }

            return true;
        }
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    /// <summary>All the light in a frame, as the sum of its alpha.</summary>
    private static double Light(BitmapSource bitmap)
    {
        var pixels = Pixels(bitmap);
        double sum = 0d;
        for (int i = 3; i < pixels.Length; i += 4) sum += pixels[i];
        return sum;
    }

    /// <summary>WPF elements need a single-threaded apartment, which test threads are not.</summary>
    private static void OnSta(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { failure = e; }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
