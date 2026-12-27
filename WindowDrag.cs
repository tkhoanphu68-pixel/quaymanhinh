using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
#if NETFRAMEWORK
using Blur = ScreenRecSetup.Blur;
#endif

// Windows moves the window itself (smooth, follows the mouse). Live Acrylic makes
// that move lag badly on Windows 10, so it is a flat tint until the button is released.
sealed class WindowDrag
{
    readonly Form window;
    readonly Control grip;

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    public WindowDrag(Form window, Control grip)
    {
        this.window = window;
        this.grip = grip;
    }

    public void Begin(Point clientPoint)
    {
        if (!window.Visible || window.WindowState != FormWindowState.Normal) return;
        const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
        Point p = grip.PointToScreen(clientPoint);
        IntPtr hwnd = window.Handle;
        Blur.Suspend(hwnd);
        try
        {
            ReleaseCapture();
            // Returns only after the move loop ends.
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION,
                (IntPtr)((p.X & 0xffff) | (p.Y << 16)));
        }
        finally { if (!window.IsDisposed) Blur.Resume(hwnd); }
    }
}
