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
        new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush),
        typeof(WpfBrush),
        typeof(CircularProgressRing),
        new FrameworkPropertyMetadata(new SolidColorBrush(WpfColor.FromArgb(50, 148, 163, 184)), FrameworkPropertyMetadataOptions.AffectsRender));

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

        double radius = (size - StrokeThickness) / 2.0;
        var center = new WpfPoint(ActualWidth / 2.0, ActualHeight / 2.0);

        // Subtle outer ambient halo
        var haloPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb(24, 124, 107, 255)), StrokeThickness + 10);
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

        // Glowing leading dot at progress tip
        dc.DrawEllipse(WpfBrushes.White, null, endPoint, StrokeThickness * 0.32, StrokeThickness * 0.32);
    }
}
