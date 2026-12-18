using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PetOverlay;

// Makes a decorative window invisible to the mouse. IsHitTestVisible alone only
// stops WPF handling input - the OS still routes the mouse on painted pixels of a
// layered window to it - so this sets WS_EX_TRANSPARENT as well.
internal static class ClickThrough
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExToolWindow = 0x80;
    private const int WsExNoActivate = 0x08000000;

    // Call from the window's constructor; applied as soon as it has a handle.
    internal static void Apply(Window window)
    {
        window.IsHitTestVisible = false;
        window.SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            var ex = GetWindowLong(hwnd, GwlExStyle);
            SetWindowLong(hwnd, GwlExStyle, ex | WsExTransparent | WsExToolWindow | WsExNoActivate);
        };
    }

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
