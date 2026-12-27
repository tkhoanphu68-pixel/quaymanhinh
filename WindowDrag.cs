using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Keep the existing Acrylic surface alive. Sample the current screen position
// instead of issuing a window move for every input report.
sealed class WindowDrag : IMessageFilter
{
    const int WM_KEYDOWN = 0x0100;
    const int FrameMs = 15;
    static readonly long FrameTicks = Stopwatch.Frequency * FrameMs / 1000;
    readonly Form window;
    readonly Control grip;
    readonly System.Windows.Forms.Timer frame = new System.Windows.Forms.Timer { Interval = FrameMs };
    Point origin, anchor;
    long nextMove, lastReport;
    bool active, pending;

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    public WindowDrag(Form window, Control grip)
    {
        this.window = window;
        this.grip = grip;
        grip.MouseMove += (s, e) =>
        {
            if (!active) return;
            pending = true;
            lastReport = Stopwatch.GetTimestamp();
            Sample(lastReport);
        };
        frame.Tick += (s, e) =>
        {
            if (!active) return;
            if (!grip.Capture || (Control.MouseButtons & MouseButtons.Left) == 0)
            {
                End(grip.Capture);
                return;
            }
            // Continuous movement is paced directly by MouseMove. Only flush
            // after a quiet interval, so a timer tick cannot race the next report.
            long now = Stopwatch.GetTimestamp();
            if (pending && now - lastReport >= FrameTicks) Sample(now);
        };
        grip.MouseUp += (s, e) =>
        {
            if (e.Button == MouseButtons.Left) End(true);
        };
        grip.MouseCaptureChanged += (s, e) => { if (!grip.Capture) End(false); };
        window.Deactivate += (s, e) => End(false);
        window.VisibleChanged += (s, e) => { if (!window.Visible) End(false); };
        window.HandleDestroyed += (s, e) => End(false);
        window.Disposed += (s, e) => frame.Dispose();
    }

    public event Action<bool> DragChanged;
    public void Begin(Point clientPoint, bool acrylic)
    {
        if (active || !window.Visible || window.WindowState != FormWindowState.Normal) return;
        anchor = grip.PointToScreen(clientPoint);
        origin = window.Location;
        if (acrylic) grip.Capture = true;
        if (!acrylic || !grip.Capture)
        {
            // Preserve standard caption handling for opaque windows.
            const int WM_NCLBUTTONDOWN = 0xA1, HTCAPTION = 2;
            ReleaseCapture();
            SendMessage(window.Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION,
                (IntPtr)((anchor.X & 0xffff) | (anchor.Y << 16)));
            return;
        }

        active = true; DragChanged?.Invoke(true);
        pending = false;
        nextMove = 0;
        Reveal.Pause();
        Application.AddMessageFilter(this);
        frame.Start();
    }

    void Sample(long now)
    {
        if (now < nextMove) return;
        pending = false;
        Point target = Target(Control.MousePosition);
        if (target == window.Location) return;
        nextMove = now + FrameTicks;
        window.Location = target;
    }

    Point Target(Point screen) => new Point(origin.X + screen.X - anchor.X, origin.Y + screen.Y - anchor.Y);

    void End(bool commit, bool cancel = false)
    {
        if (!active) return;
        active = pending = false;
        frame.Stop();
        Application.RemoveMessageFilter(this);
        if (window.IsHandleCreated && window.Visible && window.WindowState == FormWindowState.Normal)
        {
            // Always apply the last sample, even for a press/release within one frame.
            if (commit) window.Location = Target(Control.MousePosition);
            else if (cancel) window.Location = origin;
        }
        if (grip.IsHandleCreated && grip.Capture) grip.Capture = false;
        Reveal.Resume(); DragChanged?.Invoke(false);
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (!active || m.Msg != WM_KEYDOWN || m.WParam != (IntPtr)Keys.Escape) return false;
        End(false, cancel: true);
        return true;
    }
}
