using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace InputPilot.UI;

/// <summary>Wrap whole controls onto the next line. In add forms the first field can take a line of its own.</summary>
public partial class FlowPanel : Panel
{
    public double Spacing { get; set; } = 8;
    public double FirstFieldMinWidth { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        return LayoutRows(availableSize.Width, arrange: false);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        LayoutRows(finalSize.Width, arrange: true);
        return finalSize;
    }

    private Size LayoutRows(double width, bool arrange)
    {
        double first = 0;
        if (FirstFieldMinWidth > 0 && double.IsFinite(width))
        {
            double left = width - Children.Skip(1).Where(c => c.Visibility != Microsoft.UI.Xaml.Visibility.Collapsed).Sum(c => c.DesiredSize.Width + Spacing);
            first = left >= FirstFieldMinWidth ? left : width;
        }
        double x = 0, y = 0, line = 0, used = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child.Visibility == Microsoft.UI.Xaml.Visibility.Collapsed) continue;
            double w = i == 0 && first > 0 ? first : Math.Min(width, child.DesiredSize.Width);
            double h = child.DesiredSize.Height;
            if (x > 0 && x + w > width + 0.01)
            {
                y += line + Spacing;
                x = line = 0;
            }
            if (arrange) child.Arrange(new Rect(x, y, w, h));
            line = Math.Max(line, h);
            used = Math.Max(used, x + w);
            x += w + Spacing;
        }
        return new Size(used, y + line);
    }
}
