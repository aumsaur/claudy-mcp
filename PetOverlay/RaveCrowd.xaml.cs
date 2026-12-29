using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PetOverlay;

// The small crabs at a rave. RaveParty moves them; this only draws them where it's
// told. One window that stays put with everyone inside it, not one each: moving six
// transparent windows every tick took enough CPU to halve the frame rate. Fully
// click-through, since it lies over whatever the user is working in.
public partial class RaveCrowd : Window
{
    public const double CrabSize = 64; // 32x32 art at 2x, like the pet
    private const double FootLine = 62; // where a crab's feet are, down from its top

    private readonly Rect _area;

    public RaveCrowd(Rect area, int crabs)
    {
        InitializeComponent();
        _area = area;
        Left = area.Left;
        Top = area.Top;
        Width = area.Width;
        Height = area.Height;

        for (var i = 0; i < crabs; i++)
        {
            var image = new Image { Width = CrabSize, Height = CrabSize };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            Floor.Children.Add(image);
        }
        ClickThrough.Apply(this);
    }

    // centerX and floor are screen positions, like the pet's.
    public void Pose(int crab, BitmapImage frame, double centerX, double floor, double opacity)
    {
        var image = (Image)Floor.Children[crab];
        image.Source = frame;
        image.Opacity = opacity;
        Canvas.SetLeft(image, centerX - (CrabSize / 2) - _area.Left);
        Canvas.SetTop(image, floor - FootLine - _area.Top);
    }
}
