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
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDC(string driver, string device, string output, IntPtr mode);
    [DllImport("gdi32.dll")] static extern int GetDeviceCaps(IntPtr dc, int index);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW")] static extern IntPtr CreateTimer(IntPtr attributes, IntPtr name, uint flags, uint access);
    [DllImport("kernel32.dll")] static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr routine, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    // Refresh rate of the monitor the window is on.
    static int RefreshRate(IntPtr hwnd)
    {
        IntPtr dc = CreateDC(null, Screen.FromHandle(hwnd).DeviceName, null, IntPtr.Zero);
        if (dc == IntPtr.Zero) return 60;
        int hz = GetDeviceCaps(dc, 116 /* VREFRESH */);
        DeleteDC(dc);
        return hz > 1 ? hz : 60;
    }

    // Sleep(n) is only accurate to ~16 ms; the high resolution timer (1803+) is not.
    static void Wait(IntPtr timer, double ms)
    {
        if (ms <= 0) return;
        long due = -(long)(ms * 10000);
        if (timer != IntPtr.Zero && SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
            WaitForSingleObject(timer, 100);
        else Thread.Sleep((int)ms);
    }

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
        // Not DwmFlush: it also waits for our own move to be shown, so every step
        // cost two or more frames and the drag looked like 24-30 fps.
        double frameMs = 1000.0 / RefreshRate(hwnd);
        IntPtr timer = CreateTimer(IntPtr.Zero, IntPtr.Zero, 2 /* HIGH_RESOLUTION */, 0x1F0003);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double next = 0;
        try
        {
            while (!window.IsDisposed && window.Visible)
            {
                next = Math.Max(next + frameMs, clock.Elapsed.TotalMilliseconds); // late frames are dropped
                Wait(timer, next - clock.Elapsed.TotalMilliseconds);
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
            if (timer != IntPtr.Zero) CloseHandle(timer);
            if (!grip.IsDisposed) grip.Capture = false;
            Reveal.Resume();
            DragChanged?.Invoke(false);
        }
    }
}
