using System.Windows;
using System.Windows.Media;

namespace PingPilot.App.Controls;

/// <summary>
/// Small software rendered chart. No GPU acceleration, no chart package, cheap to redraw on a
/// low end machine. Values are drawn as they arrive.
/// </summary>
public sealed class SparklineChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values),
        typeof(IReadOnlyList<double>),
        typeof(SparklineChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 1 || height <= 1)
        {
            return;
        }

        var lineBrush = TryFindResource("ChartBrush") as Brush ?? Brushes.RoyalBlue;
        var fillBrush = TryFindResource("ChartFillBrush") as Brush ?? Brushes.Transparent;
        var gridBrush = TryFindResource("BorderBrush") as Brush ?? Brushes.LightGray;

        var gridPen = new Pen(gridBrush, 0.5);
        gridPen.Freeze();

        for (var i = 1; i <= 3; i++)
        {
            var y = height * i / 4.0;
            drawingContext.DrawLine(gridPen, new Point(0, y), new Point(width, y));
        }

        var values = Values;
        if (values is null || values.Count < 2)
        {
            return;
        }

        var minimum = double.MaxValue;
        var maximum = double.MinValue;
        foreach (var value in values)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                continue;
            }

            minimum = Math.Min(minimum, value);
            maximum = Math.Max(maximum, value);
        }

        if (minimum > maximum)
        {
            return;
        }

        var range = Math.Max(maximum - minimum, 1);
        var padding = 4.0;
        var usable = Math.Max(1, height - (padding * 2));

        double X(int index) => values.Count == 1 ? 0 : index * (width / (values.Count - 1));
        double Y(double value) => height - padding - ((value - minimum) / range * usable);

        var lineGeometry = new StreamGeometry();
        using (var context = lineGeometry.Open())
        {
            context.BeginFigure(new Point(X(0), Y(values[0])), isFilled: false, isClosed: false);
            for (var i = 1; i < values.Count; i++)
            {
                context.LineTo(new Point(X(i), Y(values[i])), isStroked: true, isSmoothJoin: true);
            }
        }

        lineGeometry.Freeze();

        var fillGeometry = new StreamGeometry();
        using (var context = fillGeometry.Open())
        {
            context.BeginFigure(new Point(X(0), height), isFilled: true, isClosed: true);
            context.LineTo(new Point(X(0), Y(values[0])), isStroked: false, isSmoothJoin: true);
            for (var i = 1; i < values.Count; i++)
            {
                context.LineTo(new Point(X(i), Y(values[i])), isStroked: false, isSmoothJoin: true);
            }

            context.LineTo(new Point(X(values.Count - 1), height), isStroked: false, isSmoothJoin: true);
        }

        fillGeometry.Freeze();

        var linePen = new Pen(lineBrush, 2);
        linePen.Freeze();

        drawingContext.DrawGeometry(fillBrush, null, fillGeometry);
        drawingContext.DrawGeometry(null, linePen, lineGeometry);
    }
}
