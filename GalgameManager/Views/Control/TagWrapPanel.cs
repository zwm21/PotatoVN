using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace GalgameManager.Views.Control;

public sealed class TagWrapPanel : Grid
{
    public double Spacing { get; set; } = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        double x = 0;
        double y = 0;
        double rowHeight = 0;

        foreach (UIElement child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            Size desiredSize = child.DesiredSize;
            if (x > 0 && x + desiredSize.Width > availableSize.Width)
            {
                y += rowHeight + Spacing;
                x = 0;
                rowHeight = 0;
            }

            x += desiredSize.Width + Spacing;
            rowHeight = Math.Max(rowHeight, desiredSize.Height);
        }

        return new Size(availableSize.Width, y + rowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        double y = 0;
        double rowHeight = 0;

        foreach (UIElement child in Children)
        {
            Size desiredSize = child.DesiredSize;
            if (x > 0 && x + desiredSize.Width > finalSize.Width)
            {
                y += rowHeight + Spacing;
                x = 0;
                rowHeight = 0;
            }

            child.Arrange(new Rect(x, y, desiredSize.Width, desiredSize.Height));
            x += desiredSize.Width + Spacing;
            rowHeight = Math.Max(rowHeight, desiredSize.Height);
        }

        return finalSize;
    }
}
