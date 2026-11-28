using System.Windows;
using System.Windows.Media;

namespace BambuPulse.App.Controls;

public sealed class CameraFrame : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(ImageSource), typeof(CameraFrame),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSourceChanged));

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    private static void OnSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (Aspect(e.OldValue as ImageSource) != Aspect(e.NewValue as ImageSource))
            ((CameraFrame)sender).InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Source is not { } source || Aspect(source) == 0) return new Size();
        var scale = Math.Min(availableSize.Width / source.Width, availableSize.Height / source.Height);
        if (!double.IsFinite(scale)) scale = 1;
        return new Size(source.Width * scale, source.Height * scale);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Source is not { } source || Aspect(source) == 0) return;
        var scale = Math.Min(ActualWidth / source.Width, ActualHeight / source.Height);
        var width = source.Width * scale;
        var height = source.Height * scale;
        if (width <= 0 || height <= 0) return;

        var bounds = new Rect((ActualWidth - width) / 2, (ActualHeight - height) / 2, width, height);
        dc.PushClip(new RectangleGeometry(bounds, 10, 10));
        dc.DrawImage(source, bounds);
        dc.Pop();
    }

    private static double Aspect(ImageSource? source) =>
        source is { Width: > 0, Height: > 0 } ? source.Width / source.Height : 0;
}
