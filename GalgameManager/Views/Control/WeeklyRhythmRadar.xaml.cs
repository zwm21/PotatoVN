using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace GalgameManager.Views.Control;

/// <summary>每周节律 7 轴雷达图（周一..周日），纯 WinUI Polygon/Line 绘制。</summary>
public sealed partial class WeeklyRhythmRadar : UserControl
{
    private const int AxisCount = 7;
    private const int RingCount = 4;

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(WeeklyRhythmRadar),
            new PropertyMetadata(null, (d, _) => ((WeeklyRhythmRadar)d).Redraw()));

    public IReadOnlyList<string>? Labels
    {
        get => (IReadOnlyList<string>?)GetValue(LabelsProperty);
        set => SetValue(LabelsProperty, value);
    }

    public static readonly DependencyProperty LabelsProperty =
        DependencyProperty.Register(nameof(Labels), typeof(IReadOnlyList<string>), typeof(WeeklyRhythmRadar),
            new PropertyMetadata(null, (d, _) => ((WeeklyRhythmRadar)d).Redraw()));

    public WeeklyRhythmRadar()
    {
        InitializeComponent();
        Loaded += (_, _) => Redraw();
    }

    private void Root_OnSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        if (ChartCanvas is null || PrimaryProbe is null || PrimarySoftProbe is null ||
            GridProbe is null || MutedTextProbe is null)
            return;
        ChartCanvas.Children.Clear();
        double width = Root.ActualWidth;
        double height = Root.ActualHeight;
        if (width <= 0 || height <= 0) return;

        double cx = width / 2;
        double cy = height / 2;
        double radius = Math.Max(10, Math.Min(width, height) / 2 - 26);
        Brush gridBrush = GridProbe.Fill;
        Brush primaryBrush = PrimaryProbe.Fill;
        Brush softBrush = PrimarySoftProbe.Fill;
        Brush labelBrush = MutedTextProbe.Fill;

        for (int ring = 1; ring <= RingCount; ring++)
        {
            double r = radius * ring / RingCount;
            Polygon ringPolygon = new()
            {
                Stroke = gridBrush,
                StrokeThickness = 1,
                Fill = null,
                Opacity = ring == RingCount ? 1 : 0.6,
                Points = BuildPolygon(cx, cy, r, Enumerable.Repeat(1.0, AxisCount).ToArray()),
            };
            ChartCanvas.Children.Add(ringPolygon);
        }

        for (int i = 0; i < AxisCount; i++)
        {
            Point outer = PointAt(cx, cy, radius, i);
            ChartCanvas.Children.Add(new Line
            {
                X1 = cx,
                Y1 = cy,
                X2 = outer.X,
                Y2 = outer.Y,
                Stroke = gridBrush,
                StrokeThickness = 1,
                Opacity = 0.6,
            });
        }

        IReadOnlyList<double>? values = Values;
        double max = 0;
        if (values is not null)
            for (int i = 0; i < values.Count; i++)
                if (values[i] > max) max = values[i];

        if (values is not null && values.Count >= AxisCount && max > 0)
        {
            double[] normalized = new double[AxisCount];
            for (int i = 0; i < AxisCount; i++)
                normalized[i] = Math.Clamp(values[i] / max, 0, 1);

            ChartCanvas.Children.Add(new Polygon
            {
                Points = BuildPolygon(cx, cy, radius, normalized),
                Fill = softBrush,
                Stroke = primaryBrush,
                StrokeThickness = 2,
            });

            for (int i = 0; i < AxisCount; i++)
            {
                Point point = PointAt(cx, cy, radius * normalized[i], i);
                Ellipse dot = new()
                {
                    Width = 5,
                    Height = 5,
                    Fill = primaryBrush,
                };
                Canvas.SetLeft(dot, point.X - 2.5);
                Canvas.SetTop(dot, point.Y - 2.5);
                ChartCanvas.Children.Add(dot);
            }
        }

        IReadOnlyList<string>? labels = Labels;
        if (labels is null) return;
        for (int i = 0; i < AxisCount && i < labels.Count; i++)
        {
            Point labelPoint = PointAt(cx, cy, radius + 16, i);
            TextBlock label = new()
            {
                Text = labels[i],
                FontSize = 10,
                Foreground = labelBrush,
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, labelPoint.X - label.DesiredSize.Width / 2);
            Canvas.SetTop(label, labelPoint.Y - label.DesiredSize.Height / 2);
            ChartCanvas.Children.Add(label);
        }
    }

    private static PointCollection BuildPolygon(double cx, double cy, double radius, IReadOnlyList<double> normalized)
    {
        PointCollection points = new();
        for (int i = 0; i < AxisCount; i++)
            points.Add(PointAt(cx, cy, radius * normalized[i], i));
        return points;
    }

    private static Point PointAt(double cx, double cy, double radius, int index)
    {
        double angle = -Math.PI / 2 + index * 2 * Math.PI / AxisCount;
        return new Point(cx + Math.Cos(angle) * radius, cy + Math.Sin(angle) * radius);
    }
}
