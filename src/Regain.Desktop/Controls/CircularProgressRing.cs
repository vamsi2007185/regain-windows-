using System.Windows;
using System.Windows.Media;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfSize = System.Windows.Size;

namespace Regain.Desktop.Controls;

public sealed class CircularProgressRing : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress),
        typeof(double),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness),
        typeof(double),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(WpfBrush),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(new SolidColorBrush(WpfColor.FromArgb(55, 148, 163, 184)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ProgressBrushProperty = DependencyProperty.Register(
        nameof(ProgressBrush),
        typeof(WpfBrush),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(new SolidColorBrush(WpfColor.FromRgb(124, 107, 255)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public WpfBrush TrackBrush
    {
        get => (WpfBrush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public WpfBrush ProgressBrush
    {
        get => (WpfBrush)GetValue(ProgressBrushProperty);
        set => SetValue(ProgressBrushProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= StrokeThickness * 2) return;

        double radius = (size - StrokeThickness - 16) / 2.0;
        if (radius <= 0) return;

        var center = new WpfPoint(ActualWidth / 2.0, ActualHeight / 2.0);

        // Outer delicate orbital dial ring & 12 subtle ticks
        var orbitPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb(40, 165, 180, 252)), 1.2);
        double outerRadius = radius + StrokeThickness * 0.72;
        dc.DrawEllipse(null, orbitPen, center, outerRadius, outerRadius);

        var tickPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb(65, 148, 163, 184)), 1.5);
        for (int i = 0; i < 12; i++)
        {
            double angle = (i * 30.0 - 90.0) * Math.PI / 180.0;
            var p1 = new WpfPoint(center.X + (outerRadius - 4) * Math.Cos(angle), center.Y + (outerRadius - 4) * Math.Sin(angle));
            var p2 = new WpfPoint(center.X + (outerRadius + 2) * Math.Cos(angle), center.Y + (outerRadius + 2) * Math.Sin(angle));
            dc.DrawLine(tickPen, p1, p2);
        }

        // Ambient halo behind progress ring
        var haloPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb(28, 124, 107, 255)), StrokeThickness + 12);
        dc.DrawEllipse(null, haloPen, center, radius, radius);

        // Background track ring
        var trackPen = new WpfPen(TrackBrush, StrokeThickness);
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        double clamped = Math.Clamp(Progress, 0.0, 1.0);
        if (clamped <= 0.0001) return;

        var progressPen = new WpfPen(ProgressBrush, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };

        if (clamped >= 0.9999)
        {
            dc.DrawEllipse(null, progressPen, center, radius, radius);
            return;
        }

        double startAngle = -90.0;
        double sweepAngle = clamped * 360.0;
        double startRad = startAngle * Math.PI / 180.0;
        double endRad = (startAngle + sweepAngle) * Math.PI / 180.0;

        var startPoint = new WpfPoint(
            center.X + radius * Math.Cos(startRad),
            center.Y + radius * Math.Sin(startRad));
        var endPoint = new WpfPoint(
            center.X + radius * Math.Cos(endRad),
            center.Y + radius * Math.Sin(endRad));

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(startPoint, isFilled: false, isClosed: false);
            ctx.ArcTo(
                endPoint,
                new WpfSize(radius, radius),
                0,
                sweepAngle > 180.0,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, progressPen, geometry);

        // Glowing leading dot at tip
        dc.DrawEllipse(new SolidColorBrush(WpfColor.FromArgb(90, 255, 255, 255)), null, endPoint, StrokeThickness * 0.52, StrokeThickness * 0.52);
        dc.DrawEllipse(WpfBrushes.White, null, endPoint, StrokeThickness * 0.30, StrokeThickness * 0.30);
    }
}
