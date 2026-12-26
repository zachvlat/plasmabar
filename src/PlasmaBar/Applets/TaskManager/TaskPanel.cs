using System.Windows;
using System.Windows.Controls;

namespace PlasmaBar.Applets.TaskManager;

/// <summary>
/// A row or column of task buttons. Buttons with a label are longer, and all of
/// them shrink when there is no more room.
/// </summary>
public sealed class TaskPanel : System.Windows.Controls.Panel
{
    public static readonly DependencyProperty OrientationProperty = Register(nameof(Orientation), Orientation.Horizontal);
    public static readonly DependencyProperty ShowLabelsProperty = Register(nameof(ShowLabels), false);
    public static readonly DependencyProperty IconLengthProperty = Register(nameof(IconLength), 38.0);
    public static readonly DependencyProperty LabelLengthProperty = Register(nameof(LabelLength), 170.0);

    public Orientation Orientation { get => (Orientation)GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }

    public bool ShowLabels { get => (bool)GetValue(ShowLabelsProperty); set => SetValue(ShowLabelsProperty, value); }

    public double IconLength { get => (double)GetValue(IconLengthProperty); set => SetValue(IconLengthProperty, value); }

    public double LabelLength { get => (double)GetValue(LabelLengthProperty); set => SetValue(LabelLengthProperty, value); }

    private bool IsVertical => Orientation == Orientation.Vertical;

    protected override Size MeasureOverride(Size available)
    {
        (double icon, double label) = GetLengths(IsVertical ? available.Height : available.Width);
        double total = 0;
        double across = 0;
        foreach (UIElement child in InternalChildren)
        {
            double length = HasLabel(child) ? label : icon;
            child.Measure(IsVertical ? new Size(available.Width, length) : new Size(length, available.Height));
            total += length;
            across = Math.Max(across, IsVertical ? child.DesiredSize.Width : child.DesiredSize.Height);
        }

        return IsVertical ? new Size(across, total) : new Size(total, across);
    }

    protected override Size ArrangeOverride(Size size)
    {
        (double icon, double label) = GetLengths(IsVertical ? size.Height : size.Width);
        double position = 0;
        foreach (UIElement child in InternalChildren)
        {
            double length = HasLabel(child) ? label : icon;
            child.Arrange(IsVertical
                ? new Rect(0, position, size.Width, length)
                : new Rect(position, 0, length, size.Height));
            position += length;
        }

        return size;
    }

    private (double Icon, double Label) GetLengths(double available)
    {
        int count = InternalChildren.Count;
        int labels = InternalChildren.Cast<UIElement>().Count(HasLabel);
        int icons = count - labels;

        double label = labels == 0 ? 0 : Math.Min(LabelLength, (available - (icons * IconLength)) / labels);
        bool fits = labels == 0 ? icons * IconLength <= available : label >= IconLength;
        return fits ? (IconLength, label) : (available / count, available / count);
    }

    /// <summary>Pinned apps that are not running show only their icon.</summary>
    private bool HasLabel(UIElement child) =>
        ShowLabels && child is FrameworkElement { DataContext: TaskGroupViewModel { HasWindows: true } };

    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(
        name, typeof(T), typeof(TaskPanel),
        new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsMeasure));
}
