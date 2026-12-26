using System.Windows;
using System.Windows.Controls.Primitives;

namespace PlasmaBar.Applets.SystemTray;

/// <summary>A grid as close to a square as possible, without unused rows.</summary>
public sealed class IconGrid : UniformGrid
{
    protected override Size MeasureOverride(Size constraint)
    {
        int count = InternalChildren.Cast<UIElement>().Count(c => c.Visibility != Visibility.Collapsed);
        Columns = (int)Math.Ceiling(Math.Sqrt(count));
        return base.MeasureOverride(constraint);
    }
}
