#if UWP
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using Path = Windows.UI.Xaml.Shapes.Path;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
#endif
using RabbitEars.Core.Format;
using Windows.Foundation;
using Windows.UI;

namespace RabbitEars.Ui;

/// <summary>
/// <c>ui:WatchMark</c>, a watch step's mark in the top corner of a tile's or row's art, as the Apple
/// clients draw it: a gold disc while unwatched, a gold ring holding the share left to watch once
/// started, and nothing once watched, when it leaves the accessibility tree too. With
/// <see cref="IsToggle"/> it is a watched toggle's face beside its label instead: no outline, no
/// name of its own, and once watched the ring alone in the text color.
/// </summary>
public sealed partial class WatchMark : Grid
{
#if UWP
    // The Apple TV app's, for the same 1920x1080 effective-pixel screen.
    private const double Side = 22, Outline = 3, Inset = 14, FaceSide = 30;
#else
    // The Mac app's.
    private const double Side = 10, Outline = 2, Inset = 8, FaceSide = 14;
#endif

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(int), typeof(WatchMark), new PropertyMetadata(WatchSteps.Unwatched, (o, _) => ((WatchMark)o).Draw()));

    private bool isToggle;

    public WatchMark()
    {
        Width = Height = Side + Outline;
        // The outline straddles the glyph's edge, so the inset reaches the middle of it.
        Margin = new Thickness(Inset - Outline / 2);
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        Draw();
    }

    public int Step
    {
        get => (int)GetValue(StepProperty);
        set => SetValue(StepProperty, value);
    }

    public bool IsToggle
    {
        get => isToggle;
        set
        {
            isToggle = value;
            Width = Height = value ? FaceSide : Side + Outline;
            Margin = new Thickness(value ? 0 : Inset - Outline / 2);
            VerticalAlignment = value ? VerticalAlignment.Center : VerticalAlignment.Top;
            AutomationProperties.SetAccessibilityView(this, value ? AccessibilityView.Raw : AccessibilityView.Content);
            Draw();
        }
    }

    // A Panel has no peer of its own, so without this the name would never reach assistive tech.
    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private void Draw()
    {
        Children.Clear();
        var step = Step;
        var watched = WatchSteps.IsWatched(step);
        Visibility = watched && !isToggle ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, WatchSteps.Label(step));
        if (watched && !isToggle) return;
        // Lucide's 24-unit grid: a ring of radius 10 drawn 2 wide, the share left a wedge of radius 10.
        var side = isToggle ? FaceSide : Side;
        var unit = side / 24;
        var brush = (Brush)Application.Current.Resources[watched ? "TextBrush" : "GoldBrush"];
        if (step <= WatchSteps.Unwatched)
            Children.Add(new Ellipse { Width = 22 * unit, Height = 22 * unit, Fill = brush });
        else
            Children.Add(new Ellipse { Width = 22 * unit, Height = 22 * unit, Stroke = brush, StrokeThickness = 2 * unit });
        if (WatchSteps.IsPartial(step))
            Children.Add(new Path { Width = side, Height = side, Fill = brush, Data = Wedge(WatchSteps.Snap(step), side / 2, 10 * unit) });
        if (!isToggle)
            Children.Add(new Ellipse { Stroke = new SolidColorBrush(Color.FromArgb(0x59, 0, 0, 0)), StrokeThickness = Outline });
    }

    // From where the watched share ends, clockwise from 12 o'clock, round to 12 o'clock.
    private static PathGeometry Wedge(int step, double center, double radius)
    {
        var angle = step / 100.0 * 2 * Math.PI;
        var figure = new PathFigure { StartPoint = new Point(center, center), IsClosed = true, IsFilled = true };
        figure.Segments.Add(new LineSegment { Point = new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle)) });
        figure.Segments.Add(new ArcSegment
        {
            Point = new Point(center, center - radius),
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = step < 50,
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }
}
