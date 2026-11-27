using System.Windows;
using System.Windows.Media;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace Regain.Desktop.Controls;

public sealed class StarfieldCanvas : FrameworkElement
{
    private readonly record struct Star(double XRatio, double YRatio, double Radius, byte Alpha, bool IsTint);
    private readonly List<Star> _stars = [];

    public StarfieldCanvas()
    {
        IsHitTestVisible = false;
        var rng = new Random(4219);
        for (int i = 0; i < 120; i++)
        {
            _stars.Add(new Star(
                rng.NextDouble(),
                rng.NextDouble(),
                0.7 + rng.NextDouble() * 1.9,
                (byte)rng.Next(45, 210),
                i % 7 == 0));
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        // Soft nebula radial glow behind center timer
        var nebula = new RadialGradientBrush(
            WpfColor.FromArgb(46, 99, 102, 241),
            WpfColor.FromArgb(0, 15, 23, 42))
        {
            Center = new WpfPoint(0.5, 0.42),
            GradientOrigin = new WpfPoint(0.5, 0.42),
            RadiusX = 0.55,
            RadiusY = 0.50
        };
        dc.DrawRectangle(nebula, null, new Rect(0, 0, ActualWidth, ActualHeight));

        foreach (var star in _stars)
        {
            WpfBrush brush = star.IsTint
                ? new SolidColorBrush(WpfColor.FromArgb(star.Alpha, 165, 180, 252))
                : new SolidColorBrush(WpfColor.FromArgb(star.Alpha, 248, 250, 252));
            dc.DrawEllipse(
                brush,
                null,
                new WpfPoint(star.XRatio * ActualWidth, star.YRatio * ActualHeight),
                star.Radius,
                star.Radius);
        }
    }
}
