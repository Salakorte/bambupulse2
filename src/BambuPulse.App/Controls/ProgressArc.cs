using System.Windows;
using System.Windows.Media;

namespace BambuPulse.App.Controls;

public sealed class ProgressArc : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ProgressArc),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackProperty = RegisterBrush(nameof(Track));
    public static readonly DependencyProperty FillProperty = RegisterBrush(nameof(Fill));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    private static DependencyProperty RegisterBrush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(ProgressArc),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext context)
    {
        var radius = (Math.Min(ActualWidth, ActualHeight) - 14) / 2;
        if (radius <= 0) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        context.DrawEllipse(null, new Pen(Track, 7), center, radius, radius);
        if (radius > 9) context.DrawEllipse(null, new Pen(Track, 1), center, radius - 9, radius - 9);

        var fraction = Math.Clamp(Value / 100, 0, 1);
        var progress = new Pen(Fill, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (fraction >= 1)
            context.DrawEllipse(null, progress, center, radius, radius);
        else if (fraction > 0)
        {
            var radians = fraction * 2 * Math.PI;
            var end = new Point(center.X + radius * Math.Sin(radians), center.Y - radius * Math.Cos(radians));
            var arc = new StreamGeometry();
            using (var figure = arc.Open())
            {
                figure.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                figure.ArcTo(end, new Size(radius, radius), 0, fraction > 0.5, SweepDirection.Clockwise, true, false);
            }
            context.DrawGeometry(null, progress, arc);
        }
    }
}
