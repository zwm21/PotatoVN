using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace GalgameManager.Views.Control;

/// <summary>纯 WinUI Polyline/Polygon 迷你折线图，颜色跟随 DesignTokens 语义画刷。</summary>
public sealed partial class SparklineChart : UserControl
{
    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public static readonly DependencyProperty ValuesProperty =
        DependencyProperty.Register(nameof(Values), typeof(IReadOnlyList<double>), typeof(SparklineChart),
            new PropertyMetadata(null, (d, _) => ((SparklineChart)d).Redraw()));

    public SparklineChart()
    {
        InitializeComponent();
        Loaded += (_, _) => Redraw();
    }

    private void Root_OnSizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private void Redraw()
    {
        if (Root is null || LinePolyline is null || AreaPolygon is null) return;
        double width = Root.ActualWidth;
        double height = Root.ActualHeight;
        IReadOnlyList<double>? values = Values;
        if (width <= 0 || height <= 0 || values is null || values.Count == 0)
        {
            LinePolyline.Points = new PointCollection();
            AreaPolygon.Points = new PointCollection();
            return;
        }

        double max = 0;
        for (int i = 0; i < values.Count; i++)
            if (values[i] > max) max = values[i];

        double pad = 2;
        double usableWidth = Math.Max(0, width - pad * 2);
        double usableHeight = Math.Max(0, height - pad * 2);
        PointCollection linePoints = new();
        for (int i = 0; i < values.Count; i++)
        {
            double x = values.Count == 1 ? width / 2 : pad + usableWidth * i / (values.Count - 1);
            double normalized = max > 0 ? Math.Clamp(values[i] / max, 0, 1) : 0;
            double y = pad + usableHeight * (1 - normalized);
            linePoints.Add(new Point(x, y));
        }
        LinePolyline.Points = linePoints;

        PointCollection areaPoints = new();
        areaPoints.Add(new Point(pad, height));
        foreach (Point point in linePoints)
            areaPoints.Add(point);
        areaPoints.Add(new Point(width - pad, height));
        AreaPolygon.Points = areaPoints;
    }
}
