using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
#if NETFRAMEWORK
using Blur = ScreenRecSetup.Blur;
#endif

// Acrylic is expensive to move on Windows 10. A high polling rate mouse asks for
// far more moves than DWM can draw, they queue up and the window trails behind.
// So: one move per composed frame, always to the newest cursor position.
sealed class WindowDrag
{
    readonly Form window;
    readonly Control grip;
    bool active;
    public event Action<bool> DragChanged;

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    public WindowDrag(Form window, Control grip)
    {
        this.window = window;
        this.grip = grip;
    }

    public void Begin(Point clientPoint)
    {
        if (active || !window.Visible || window.WindowState != FormWindowState.Normal) return;
        Point anchor = grip.PointToScreen(clientPoint), origin = window.Location, last = origin;
        IntPtr hwnd = window.Handle;
        if (!Blur.IsLive(hwnd))
        {
            const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
            ReleaseCapture();
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION,
                (IntPtr)((anchor.X & 0xffff) | (anchor.Y << 16)));
            return;
        }

        active = true;
        grip.Capture = true;
        Reveal.Pause();
        DragChanged?.Invoke(true);
        try
        {
            while (!window.IsDisposed && window.Visible)
            {
                if (DwmFlush() != 0) Thread.Sleep(15); // wait for the next frame
                Application.DoEvents();                // swallow every queued mouse report
                if (window.IsDisposed || !grip.Capture) break;
                if ((GetAsyncKeyState((int)Keys.Escape) & 0x8000) != 0) { window.Location = origin; break; }

                Point mouse = Control.MousePosition;
                Point target = new Point(origin.X + mouse.X - anchor.X, origin.Y + mouse.Y - anchor.Y);
                if (target != last)
                {
                    const uint NOSIZE = 1, NOZORDER = 4, NOACTIVATE = 0x10;
                    SetWindowPos(hwnd, IntPtr.Zero, target.X, target.Y, 0, 0, NOSIZE | NOZORDER | NOACTIVATE);
                    last = target;
                }
                if ((Control.MouseButtons & MouseButtons.Left) == 0) break;
            }
        }
        finally
        {
            active = false;
            if (!grip.IsDisposed) grip.Capture = false;
            Reveal.Resume();
            DragChanged?.Invoke(false);
        }
    }
}
