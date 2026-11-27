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

    private static readonly WpfBrush[] WhitePalette = BuildPalette(248, 250, 252);
    private static readonly WpfBrush[] TintPalette = BuildPalette(165, 180, 252);
    private static readonly WpfPen ConstellationPen = CreateFrozenPen(WpfColor.FromArgb(26, 165, 180, 252), 1.0);
    private static readonly RadialGradientBrush PrimaryNebula = CreateFrozenRadial(
        WpfColor.FromArgb(56, 108, 92, 231),
        WpfColor.FromArgb(0, 10, 15, 35),
        new WpfPoint(0.36, 0.44),
        0.48,
        0.52);
    private static readonly RadialGradientBrush HorizonNebula = CreateFrozenRadial(
        WpfColor.FromArgb(30, 56, 189, 248),
        WpfColor.FromArgb(0, 7, 11, 24),
        new WpfPoint(0.82, 0.78),
        0.40,
        0.40);

    public StarfieldCanvas()
    {
        IsHitTestVisible = false;
        var rng = new Random(4219);
        for (int i = 0; i < 140; i++)
        {
            _stars.Add(new Star(
                rng.NextDouble(),
                rng.NextDouble(),
                0.6 + rng.NextDouble() * 2.0,
                (byte)rng.Next(55, 220),
                rng.NextDouble() * Math.PI * 2.0,
                i % 6 == 0,
                i % 5 == 0));
        }

        _twinkleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _twinkleTimer.Tick += (_, _) =>
        {
            var host = Window.GetWindow(this);
            if (host is not null && (host.WindowState == WindowState.Minimized || !host.IsVisible))
            {
                return;
            }
            _tickPhase += 0.35;
            InvalidateVisual();
        };
        Loaded += (_, _) =>
        {
            var host = Window.GetWindow(this);
            if (host is not null)
            {
                host.StateChanged += OnHostStateOrVisibilityChanged;
                host.IsVisibleChanged += OnHostIsVisibleChanged;
            }
            UpdateTwinkleTimerState();
        };
        Unloaded += (_, _) =>
        {
            _twinkleTimer.Stop();
            var host = Window.GetWindow(this);
            if (host is not null)
            {
                host.StateChanged -= OnHostStateOrVisibilityChanged;
                host.IsVisibleChanged -= OnHostIsVisibleChanged;
            }
        };
    }

    private void OnHostStateOrVisibilityChanged(object? sender, EventArgs e) => UpdateTwinkleTimerState();
    private void OnHostIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateTwinkleTimerState();

    private void UpdateTwinkleTimerState()
    {
        var host = Window.GetWindow(this);
        bool active = host is null || (host.WindowState != WindowState.Minimized && host.IsVisible);
        if (active && !_twinkleTimer.IsEnabled) _twinkleTimer.Start();
        else if (!active && _twinkleTimer.IsEnabled) _twinkleTimer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        dc.DrawRectangle(PrimaryNebula, null, new Rect(0, 0, ActualWidth, ActualHeight));
        dc.DrawRectangle(HorizonNebula, null, new Rect(0, 0, ActualWidth, ActualHeight));

        var c1 = new WpfPoint(ActualWidth * 0.72, ActualHeight * 0.14);
        var c2 = new WpfPoint(ActualWidth * 0.79, ActualHeight * 0.19);
        var c3 = new WpfPoint(ActualWidth * 0.85, ActualHeight * 0.13);
        var c4 = new WpfPoint(ActualWidth * 0.90, ActualHeight * 0.22);
        dc.DrawLine(ConstellationPen, c1, c2);
        dc.DrawLine(ConstellationPen, c2, c3);
        dc.DrawLine(ConstellationPen, c3, c4);

        foreach (var star in _stars)
        {
            byte alpha = star.BaseAlpha;
            if (star.Twinkles)
            {
                double wave = 0.65 + 0.35 * Math.Sin(_tickPhase + star.PhaseOffset);
                alpha = (byte)Math.Clamp((int)(star.BaseAlpha * wave), 25, 245);
            }

            int bucket = Math.Clamp(alpha / 16, 0, 15);
            var brush = star.IsTint ? TintPalette[bucket] : WhitePalette[bucket];

            dc.DrawEllipse(
                brush,
                null,
                new WpfPoint(star.XRatio * ActualWidth, star.YRatio * ActualHeight),
                star.Radius,
                star.Radius);
        }
    }

    private static WpfBrush[] BuildPalette(byte r, byte g, byte b)
    {
        var arr = new WpfBrush[16];
        for (int i = 0; i < 16; i++)
        {
            byte a = (byte)Math.Clamp(16 * i + 15, 20, 250);
            var brush = new SolidColorBrush(WpfColor.FromArgb(a, r, g, b));
            brush.Freeze();
            arr[i] = brush;
        }
        return arr;
    }

    private static WpfPen CreateFrozenPen(WpfColor color, double thickness)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        var pen = new WpfPen(brush, thickness);
        pen.Freeze();
        return pen;
    }

    private static RadialGradientBrush CreateFrozenRadial(WpfColor inner, WpfColor outer, WpfPoint center, double rx, double ry)
    {
        var b = new RadialGradientBrush(inner, outer)
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = rx,
            RadiusY = ry
        };
        b.Freeze();
        return b;
    }
}
