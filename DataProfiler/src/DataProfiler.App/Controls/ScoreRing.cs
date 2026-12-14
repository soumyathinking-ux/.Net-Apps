using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DataProfiler.App.Controls;

/// <summary>A Fluent-style progress ring for the 0–100 quality score, with the score in the middle.</summary>
public sealed class ScoreRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(ScoreRing), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CaptionProperty = DependencyProperty.Register(
        nameof(Caption), typeof(string), typeof(ScoreRing), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(ScoreRing), new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextBrushProperty = DependencyProperty.Register(
        nameof(TextBrush), typeof(Brush), typeof(ScoreRing), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CaptionBrushProperty = DependencyProperty.Register(
        nameof(CaptionBrush), typeof(Brush), typeof(ScoreRing), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public Brush TrackBrush { get => (Brush)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }
    public Brush TextBrush { get => (Brush)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush CaptionBrush { get => (Brush)GetValue(CaptionBrushProperty); set => SetValue(CaptionBrushProperty, value); }

    private static readonly Brush ValueBrush = Freeze(new LinearGradientBrush(
        Color.FromRgb(0x00, 0x78, 0xD4), Color.FromRgb(0x00, 0xB7, 0xC3), 45));

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }

    // Never ask for more than the space given: a larger desired size makes WPF clip and shift the ring.
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : Math.Min(160, availableSize.Width),
            double.IsInfinity(availableSize.Height) ? 160 : Math.Min(160, availableSize.Height));

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        const double thickness = 12;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = size / 2 - thickness / 2 - 2;

        dc.DrawEllipse(null, new Pen(TrackBrush, thickness), center, radius, radius);

        var share = Math.Clamp(Value / 100.0, 0, 1);
        if (share > 0)
        {
            var pen = new Pen(ValueBrush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (share >= 0.999)
            {
                dc.DrawEllipse(null, pen, center, radius, radius);
            }
            else
            {
                var angle = share * 360;
                var start = PointOn(center, radius, -90);
                var end = PointOn(center, radius, -90 + angle);
                var figure = new PathFigure { StartPoint = start, IsClosed = false };
                figure.Segments.Add(new ArcSegment(end, new Size(radius, radius), 0, angle > 180, SweepDirection.Clockwise, true));
                var geometry = new PathGeometry([figure]);
                dc.DrawGeometry(null, pen, geometry);
            }
        }

        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var number = new FormattedText(Value.ToString("0", CultureInfo.InvariantCulture), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, face, size * 0.26, TextBrush, dpi);
        var caption = new FormattedText(Caption ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), Math.Max(11, size * 0.08), CaptionBrush, dpi);
        var top = center.Y - (number.Height + caption.Height) / 2;
        dc.DrawText(number, new Point(center.X - number.Width / 2, top));
        dc.DrawText(caption, new Point(center.X - caption.Width / 2, top + number.Height));
    }

    private static Point PointOn(Point c, double r, double degrees)
    {
        var rad = degrees * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }
}
