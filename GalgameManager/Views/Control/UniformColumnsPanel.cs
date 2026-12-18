using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace GalgameManager.Views.Control;

/// <summary>
/// 等宽多列布局面板：在有足够宽度时按列均分全部水平空间，窄窗口时按最小列宽自动折行。
/// </summary>
public sealed class UniformColumnsPanel : Microsoft.UI.Xaml.Controls.Panel
{
    public double Spacing { get; set; } = 8;

    public double MinColumnWidth { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        List<UIElement> visible = GetVisibleChildren();
        int count = visible.Count;
        if (count == 0)
            return new Size(0, 0);

        bool hasFiniteWidth = double.IsFinite(availableSize.Width);
        int columns = ResolveColumns(count, availableSize.Width, hasFiniteWidth);
        if (!hasFiniteWidth)
        {
            double maxWidth = 0;
            double maxHeight = 0;
            foreach (UIElement child in visible)
            {
                child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
                maxWidth = Math.Max(maxWidth, child.DesiredSize.Width);
                maxHeight = Math.Max(maxHeight, child.DesiredSize.Height);
            }

            return new Size(maxWidth * count + Spacing * Math.Max(0, count - 1), maxHeight);
        }

        int rows = (count + columns - 1) / columns;
        double columnWidth = Math.Max(0, (availableSize.Width - Spacing * Math.Max(0, columns - 1)) / columns);
        double childAvailableHeight = rows == 1 ? availableSize.Height : double.PositiveInfinity;
        double totalHeight = 0;

        for (var row = 0; row < rows; row++)
        {
            int start = row * columns;
            int end = Math.Min(count, start + columns);
            double rowHeight = 0;
            for (int index = start; index < end; index++)
            {
                UIElement child = visible[index];
                child.Measure(new Size(columnWidth, childAvailableHeight));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
            }

            totalHeight += rowHeight;
            if (row > 0)
                totalHeight += Spacing;
        }

        return new Size(availableSize.Width, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        List<UIElement> visible = GetVisibleChildren();
        int count = visible.Count;
        if (count == 0)
            return finalSize;

        int columns = ResolveColumns(count, finalSize.Width, hasFiniteWidth: true);
        int rows = (count + columns - 1) / columns;
        double columnWidth = Math.Max(0, (finalSize.Width - Spacing * Math.Max(0, columns - 1)) / columns);
        double y = 0;

        for (var row = 0; row < rows; row++)
        {
            int start = row * columns;
            int end = Math.Min(count, start + columns);
            double rowHeight = 0;
            for (int index = start; index < end; index++)
                rowHeight = Math.Max(rowHeight, visible[index].DesiredSize.Height);

            if (rows == 1 && VerticalAlignment == VerticalAlignment.Stretch && finalSize.Height > rowHeight)
                rowHeight = finalSize.Height;

            for (int index = start; index < end; index++)
            {
                int column = index - start;
                double x = column * (columnWidth + Spacing);
                visible[index].Arrange(new Rect(x, y, columnWidth, rowHeight));
            }

            y += rowHeight + Spacing;
        }

        return finalSize;
    }

    private int ResolveColumns(int count, double availableWidth, bool hasFiniteWidth)
    {
        if (!hasFiniteWidth || MinColumnWidth <= 0)
            return count;

        int maxFit = Math.Max(1, (int)Math.Floor((availableWidth + Spacing) / (MinColumnWidth + Spacing)));
        return Math.Min(count, maxFit);
    }

    private List<UIElement> GetVisibleChildren()
    {
        List<UIElement> visible = new(Children.Count);
        foreach (UIElement child in Children)
        {
            if (child.Visibility != Visibility.Collapsed)
                visible.Add(child);
        }

        return visible;
    }
}
