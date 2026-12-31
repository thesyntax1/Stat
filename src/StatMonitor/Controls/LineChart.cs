using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Media;

namespace StatMonitor.Controls;

/// <summary>
/// A lightweight, dependency-free line chart for the rolling telemetry history.
/// </summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(IEnumerable),
        typeof(LineChart),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.AffectsRender,
            OnValuesChanged));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum),
        typeof(double),
        typeof(LineChart),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush),
        typeof(Brush),
        typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush),
        typeof(Brush),
        typeof(LineChart),
        new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));

    private INotifyCollectionChanged? _observedCollection;

    public LineChart()
    {
        MinHeight = 120;
        SnapsToDevicePixels = true;
    }

    public IEnumerable? Values
    {
        get => (IEnumerable?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush GridBrush
    {
        get => (Brush)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = RenderSize.Width;
        var height = RenderSize.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        const double padding = 12;
        var chartRect = new Rect(
            padding,
            padding,
            Math.Max(0, width - padding * 2),
            Math.Max(0, height - padding * 2));
        if (chartRect.Width <= 0 || chartRect.Height <= 0)
        {
            return;
        }

        var gridPen = new Pen(GridBrush ?? Brushes.LightGray, 1);
        for (var index = 0; index <= 4; index++)
        {
            var y = chartRect.Y + chartRect.Height * index / 4;
            drawingContext.DrawLine(gridPen, new Point(chartRect.X, y), new Point(chartRect.Right, y));
        }

        var values = Values?.Cast<double>()
            .Where(value => !double.IsNaN(value) && !double.IsInfinity(value))
            .ToArray() ?? Array.Empty<double>();
        if (values.Length == 0)
        {
            return;
        }

        var maximum = Maximum > 0 ? Maximum : values.Max();
        if (maximum <= 0)
        {
            maximum = 1;
        }

        var points = values.Select((value, index) =>
        {
            var x = values.Length == 1
                ? chartRect.Right
                : chartRect.X + chartRect.Width * index / (values.Length - 1);
            var normalized = Math.Clamp(value, 0, maximum) / maximum;
            var y = chartRect.Bottom - normalized * chartRect.Height;
            return new Point(x, y);
        }).ToArray();

        var lineBrush = LineBrush ?? Brushes.DodgerBlue;
        if (points.Length == 1)
        {
            drawingContext.DrawEllipse(lineBrush, null, points[0], 4, 4);
            return;
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (var index = 1; index < points.Length; index++)
            {
                context.LineTo(points[index], true, false);
            }
        }

        drawingContext.DrawGeometry(null, new Pen(lineBrush, 2), geometry);
        drawingContext.DrawEllipse(lineBrush, null, points[^1], 4, 4);
    }

    private static void OnValuesChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var chart = (LineChart)sender;
        if (chart._observedCollection is not null)
        {
            chart._observedCollection.CollectionChanged -= chart.OnCollectionChanged;
        }

        chart._observedCollection = e.NewValue as INotifyCollectionChanged;
        if (chart._observedCollection is not null)
        {
            chart._observedCollection.CollectionChanged += chart.OnCollectionChanged;
        }

        chart.InvalidateVisual();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }
}
