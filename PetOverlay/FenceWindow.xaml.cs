using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace PetOverlay;

// The pen the pet is kept in: wooden rails along the fenced rectangle with posts
// spaced around them. Purely visual - the confinement itself is MainWindow's
// clamping. Fully click-through, since it sits Topmost over whatever the user is
// working in and a rail that ate clicks would be a trap.
public partial class FenceWindow : Window
{
    private const double Overhang = 8; // posts straddle the edge, so pad the window to fit them
    private const double PostSpacing = 28;

    private static readonly Brush Wood = Frozen(Color.FromRgb(0xC0, 0x8A, 0x50));
    private static readonly Brush PostWood = Frozen(Color.FromRgb(0xA8, 0x6F, 0x38));
    private static readonly Brush Outline = Frozen(Color.FromRgb(0x4A, 0x2C, 0x14));

    public Rect Area { get; }

    public FenceWindow(Rect area)
    {
        InitializeComponent();
        Area = area;

        Left = area.Left - Overhang;
        Top = area.Top - Overhang;
        Width = area.Width + (2 * Overhang);
        Height = area.Height + (2 * Overhang);
        RootCanvas.Width = Width;
        RootCanvas.Height = Height;

        AddRail(7, Outline);
        AddRail(3.5, Wood);
        AddPosts();

        ClickThrough.Apply(this);
    }

    private void AddRail(double thickness, Brush stroke)
    {
        var rail = new Rectangle
        {
            Width = Area.Width,
            Height = Area.Height,
            Stroke = stroke,
            StrokeThickness = thickness,
            RadiusX = 3,
            RadiusY = 3,
        };
        Canvas.SetLeft(rail, Overhang);
        Canvas.SetTop(rail, Overhang);
        RootCanvas.Children.Add(rail);
    }

    // Evenly spaced along each edge, corners included, so a post always marks
    // where the fence turns whatever the rectangle's size.
    private void AddPosts()
    {
        var corners = new[]
        {
            new Point(0, 0), new Point(Area.Width, 0),
            new Point(Area.Width, Area.Height), new Point(0, Area.Height),
        };
        for (var i = 0; i < 4; i++)
        {
            var from = corners[i];
            var to = corners[(i + 1) % 4];
            var length = (to - from).Length;
            var segments = Math.Max(1, (int)Math.Round(length / PostSpacing));
            for (var s = 0; s < segments; s++) // the far corner is the next edge's first post
            {
                var t = (double)s / segments;
                AddPost(new Point(from.X + ((to.X - from.X) * t), from.Y + ((to.Y - from.Y) * t)), s == 0 ? 12 : 9);
            }
        }
    }

    private void AddPost(Point onEdge, double size)
    {
        var post = new Rectangle
        {
            Width = size,
            Height = size,
            Fill = PostWood,
            Stroke = Outline,
            StrokeThickness = 2,
            RadiusX = 2,
            RadiusY = 2,
        };
        Canvas.SetLeft(post, Overhang + onEdge.X - (size / 2));
        Canvas.SetTop(post, Overhang + onEdge.Y - (size / 2));
        RootCanvas.Children.Add(post);
    }

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
