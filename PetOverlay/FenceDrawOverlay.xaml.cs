using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Point = System.Windows.Point;

namespace PetOverlay;

// Full-screen catcher for drawing a fence: press, drag a rectangle, release.
// Same shape as PlacementOverlay (spans the virtual desktop, captures the mouse
// on Loaded because Topmost alone doesn't guarantee input, cancels if capture
// is lost) - see the comments there for why each of those is needed. Drawn
// reports the rectangle in screen DIPs whatever its size; judging whether it's
// big enough is the pet's call, since "too small" gets a reaction, not silence.
public partial class FenceDrawOverlay : Window
{
    public event Action<Rect>? Drawn;
    public event Action? Cancelled;

    private Point? _start;
    private bool _resolved;

    public FenceDrawOverlay()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
        RootCanvas.Width = Width;
        RootCanvas.Height = Height;

        MouseLeftButtonDown += (_, e) =>
        {
            _start = e.GetPosition(this);
            UpdatePreview(_start.Value);
            Preview.Visibility = Visibility.Visible;
        };
        MouseMove += (_, e) =>
        {
            if (_start.HasValue) UpdatePreview(e.GetPosition(this));
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (!_start.HasValue) return;
            var rect = new Rect(_start.Value, e.GetPosition(this));
            rect.Offset(Left, Top);
            Resolve(rect);
        };
        MouseRightButtonDown += (_, _) => Resolve(null);
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Resolve(null);
        };

        Loaded += (_, _) =>
        {
            Activate();
            RootCanvas.CaptureMouse();
        };
        RootCanvas.LostMouseCapture += (_, _) => Resolve(null);
    }

    private void UpdatePreview(Point current)
    {
        var r = new Rect(_start!.Value, current);
        Canvas.SetLeft(Preview, r.X);
        Canvas.SetTop(Preview, r.Y);
        Preview.Width = r.Width;
        Preview.Height = r.Height;
    }

    private void Resolve(Rect? rect)
    {
        // Set first: releasing capture re-enters via LostMouseCapture.
        if (_resolved) return;
        _resolved = true;

        RootCanvas.ReleaseMouseCapture();
        Close();

        if (rect is Rect r) Drawn?.Invoke(r);
        else Cancelled?.Invoke();
    }
}
