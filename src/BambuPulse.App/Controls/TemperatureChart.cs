using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BambuPulse.Core;

namespace BambuPulse.App.Controls;

public sealed class TemperatureChart : FrameworkElement
{
    public static readonly DependencyProperty SamplesProperty = DependencyProperty.Register(
        nameof(Samples), typeof(IReadOnlyList<TemperatureSample>), typeof(TemperatureChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinutesProperty = DependencyProperty.Register(
        nameof(Minutes), typeof(int), typeof(TemperatureChart),
        new FrameworkPropertyMetadata(15, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WarmProperty = RegisterBrush(nameof(Warm));
    public static readonly DependencyProperty CoolProperty = RegisterBrush(nameof(Cool));
    public static readonly DependencyProperty GridLineProperty = RegisterBrush(nameof(GridLine));
    public static readonly DependencyProperty LabelBrushProperty = RegisterBrush(nameof(LabelBrush));

    public IReadOnlyList<TemperatureSample>? Samples { get => (IReadOnlyList<TemperatureSample>?)GetValue(SamplesProperty); set => SetValue(SamplesProperty, value); }
    public int Minutes { get => (int)GetValue(MinutesProperty); set => SetValue(MinutesProperty, value); }
    public Brush Warm { get => (Brush)GetValue(WarmProperty); set => SetValue(WarmProperty, value); }
    public Brush Cool { get => (Brush)GetValue(CoolProperty); set => SetValue(CoolProperty, value); }
    public Brush GridLine { get => (Brush)GetValue(GridLineProperty); set => SetValue(GridLineProperty, value); }
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    private static DependencyProperty RegisterBrush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(TemperatureChart),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override void OnRender(DrawingContext context)
    {
        if (Samples is not { Count: > 1 } samples || ActualWidth < 85 || ActualHeight < 50) return;
        var end = samples[^1].Time;
        var start = end.AddMinutes(-Minutes);
        var visible = samples.Where(s => s.Time >= start).ToArray();
        var max = visible.Select(s => Math.Max(s.Nozzle ?? 0, s.Bed ?? 0)).Max();
        var ceiling = Math.Max(50, Math.Ceiling(max / 50) * 50);
        var plot = new Rect(42, 10, ActualWidth - 52, ActualHeight - 34);
        var axis = new Pen(GridLine, 1);
        for (var row = 0; row <= 4; row++)
        {
            var y = plot.Top + plot.Height * row / 4;
            context.DrawLine(axis, new Point(plot.Left, y), new Point(plot.Right, y));
            DrawLabel(context, $"{ceiling * (4 - row) / 4:0}°", new Point(0, y - 7));
        }
        for (var col = 0; col <= 3; col++)
        {
            var tick = start.AddMinutes(Minutes * col / 3.0).ToLocalTime();
            var at = plot.Left + (plot.Width - 48) * col / 3;
            DrawLabel(context, tick.ToString("t", CultureInfo.CurrentCulture), new Point(at, plot.Bottom + 7));
        }

        context.PushClip(new RectangleGeometry(plot));
        DrawSeries(context, visible, start, plot, ceiling, s => s.Nozzle, Warm);
        DrawSeries(context, visible, start, plot, ceiling, s => s.Bed, Cool);
        context.Pop();
    }

    private void DrawSeries(DrawingContext context, TemperatureSample[] samples, DateTimeOffset start,
        Rect plot, double ceiling, Func<TemperatureSample, double?> read, Brush brush)
    {
        var points = new List<Point>(samples.Length);
        var area = brush is SolidColorBrush solid
            ? new LinearGradientBrush(Color.FromArgb(48, solid.Color.R, solid.Color.G, solid.Color.B),
                Color.FromArgb(0, solid.Color.R, solid.Color.G, solid.Color.B), 90)
            : null;

        void DrawRun()
        {
            if (points.Count == 0) return;
            if (points.Count == 1)
            {
                context.DrawEllipse(brush, null, points[0], 2, 2);
                points.Clear();
                return;
            }

            var line = new StreamGeometry();
            using (var figure = line.Open())
            {
                figure.BeginFigure(points[0], false, false);
                figure.PolyLineTo(points.GetRange(1, points.Count - 1), true, false);
            }

            var shape = new StreamGeometry();
            using (var figure = shape.Open())
            {
                figure.BeginFigure(new Point(points[0].X, plot.Bottom), true, true);
                figure.PolyLineTo(points, false, false);
                figure.LineTo(new Point(points[^1].X, plot.Bottom), false, false);
            }
            context.DrawGeometry(area, null, shape);
            context.DrawGeometry(null, new Pen(brush, 2), line);
            points.Clear();
        }

        foreach (var sample in samples)
        {
            if (read(sample) is not double value) { DrawRun(); continue; }
            points.Add(new Point(plot.Left + (sample.Time - start).TotalMinutes / Minutes * plot.Width,
                plot.Bottom - value / ceiling * plot.Height));
        }
        DrawRun();
    }

    private void DrawLabel(DrawingContext context, string label, Point position)
    {
        var typeface = new Typeface("Segoe UI");
        var formatted = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface,
            11, LabelBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawText(formatted, position);
    }
}
