using System.Windows;
using System.Windows.Media.Imaging;

namespace PetOverlay;

// The petpet-meme hand: a glove that pats the pet's head for as long as the user
// keeps rubbing it. MainWindow owns the timing and squashes the pet to match; this
// only draws the hand where it's told. It sits right under the user's cursor, so it
// has to be click-through or it would swallow the very rubbing that drives it.
public partial class PatHand : Window
{
    // One pat, beat by beat: how far the pet is squashed (anchored at its feet) and
    // how far above the squashed head the hand is. Frame N of the art goes with beat N.
    public static readonly (double SquashX, double SquashY, double Lift)[] Beats =
    {
        (1.00, 1.00, 10), // up
        (1.04, 0.92, 3),  // coming down
        (1.10, 0.80, 0),  // touching
        (1.14, 0.74, 0),  // pressed
        (1.05, 0.90, 4),  // lifting off
    };

    // Art pixels (46x36, drawn at 2x like the pet): the middle of the fingers, and
    // the row that rests on the head. A little above the fingertips, so they drape
    // over the head instead of balancing on it.
    private const double ArtScale = 2;
    private const double PalmX = 19;
    private const double ContactRow = 25;

    // How far the raised hand reaches above the head, for stacking bubbles over it.
    public const double Reach = (ContactRow * ArtScale) + 2;

    private static readonly BitmapImage[] Frames = LoadFrames();

    public PatHand()
    {
        InitializeComponent();
        ClickThrough.Apply(this);
    }

    public void Pose(int beat, Point headTop)
    {
        HandImage.Source = Frames[beat];
        Left = headTop.X - (PalmX * ArtScale);
        Top = headTop.Y - (ContactRow * ArtScale) - Beats[beat].Lift;
    }

    private static BitmapImage[] LoadFrames()
    {
        var dir = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "pat");
        return Enumerable.Range(0, Beats.Length).Select(i =>
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(System.IO.Path.Combine(dir, $"hand_{i}.png"), UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }).ToArray();
    }
}
