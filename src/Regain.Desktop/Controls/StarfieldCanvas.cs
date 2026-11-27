using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace Regain.Desktop.Controls;

public sealed class StarfieldCanvas : FrameworkElement
{
    private readonly record struct Star(
        double XRatio,
        double YRatio,
        double Radius,
        byte BaseAlpha,
        double PhaseOffset,
        bool IsTint,
        bool Twinkles);

    private readonly List<Star> _stars = [];
    private readonly DispatcherTimer _twinkleTimer;
    private double _tickPhase;

    public StarfieldCanvas()
    {
        IsHitTestVisible = false;
        var rng = new Random(4219);
        for (int i = 0; i < 150; i++)
        {
            _stars.Add(new Star(
                rng.NextDouble(),
                rng.NextDouble(),
                0.6 + rng.NextDouble() * 2.0,
                (byte)rng.Next(55, 220),
                rng.NextDouble() * Math.PI * 2.0,
                i % 6 == 0,
                i % 4 == 0));
        }

        _twinkleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(120)
        };
        _twinkleTimer.Tick += (_, _) =>
        {
            _tickPhase += 0.14;
            InvalidateVisual();
        };
        Loaded += (_, _) => _twinkleTimer.Start();
        Unloaded += (_, _) => _twinkleTimer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        // Primary celestial nebula glow behind the focus ring
        var nebula = new RadialGradientBrush(
            WpfColor.FromArgb(56, 108, 92, 231),
            WpfColor.FromArgb(0, 10, 15, 35))
        {
            Center = new WpfPoint(0.36, 0.44),
            GradientOrigin = new WpfPoint(0.36, 0.44),
            RadiusX = 0.48,
            RadiusY = 0.52
        };
        dc.DrawRectangle(nebula, null, new Rect(0, 0, ActualWidth, ActualHeight));

        // Secondary teal horizon glow
        var horizonGlow = new RadialGradientBrush(
            WpfColor.FromArgb(30, 56, 189, 248),
            WpfColor.FromArgb(0, 7, 11, 24))
        {
            Center = new WpfPoint(0.82, 0.78),
            GradientOrigin = new WpfPoint(0.82, 0.78),
            RadiusX = 0.40,
            RadiusY = 0.40
        };
        dc.DrawRectangle(horizonGlow, null, new Rect(0, 0, ActualWidth, ActualHeight));

        // Subtle constellation lines in upper-right quadrant
        var constPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb(26, 165, 180, 252)), 1.0);
        var c1 = new WpfPoint(ActualWidth * 0.72, ActualHeight * 0.14);
        var c2 = new WpfPoint(ActualWidth * 0.79, ActualHeight * 0.19);
        var c3 = new WpfPoint(ActualWidth * 0.85, ActualHeight * 0.13);
        var c4 = new WpfPoint(ActualWidth * 0.90, ActualHeight * 0.22);
        dc.DrawLine(constPen, c1, c2);
        dc.DrawLine(constPen, c2, c3);
        dc.DrawLine(constPen, c3, c4);

        foreach (var star in _stars)
        {
            byte alpha = star.BaseAlpha;
            if (star.Twinkles)
            {
                double wave = 0.65 + 0.35 * Math.Sin(_tickPhase + star.PhaseOffset);
                alpha = (byte)Math.Clamp((int)(star.BaseAlpha * wave), 25, 245);
            }

            WpfBrush brush = star.IsTint
                ? new SolidColorBrush(WpfColor.FromArgb(alpha, 165, 180, 252))
                : new SolidColorBrush(WpfColor.FromArgb(alpha, 248, 250, 252));

            dc.DrawEllipse(
                brush,
                null,
                new WpfPoint(star.XRatio * ActualWidth, star.YRatio * ActualHeight),
                star.Radius,
                star.Radius);
        }
    }
}
