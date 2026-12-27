using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Shared by ScreenRec and Setup. All controls use the same cursor sample.
static class Reveal
{
    sealed class Light
    {
        public int Radius;
        public bool ShareWhenHovered;
        public Point? Center;
    }

    static readonly Dictionary<Control, Light> items = new Dictionary<Control, Light>();

    // Mouse reports can arrive much faster than Windows can present frames.
    // Sample immediately, then at most once per tick, including the final move.
    static readonly FrameClock frame = new FrameClock();
    static bool pending, paused;

    public static void Pause()
    {
        paused = true;
        Clear();
    }

    public static void Resume()
    {
        paused = false;
        Refresh();
    }

    static readonly Dictionary<(int radius, int alpha), Bitmap> textures = new Dictionary<(int, int), Bitmap>();

    static Reveal()
    {
        frame.Tick += (s, e) =>
        {
            if (pending) Refresh();
            else frame.Stop();
        };
    }

    public static void RequestMove()
    {
        if (paused || !Hardware.Motion) return;
        if (frame.Enabled) { pending = true; return; }
        Refresh();
        frame.Start();
    }

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point point);

    public static void Register(Control c, int radius, bool shareWhenHovered = false)
    {
        items.Add(c, new Light { Radius = radius, ShareWhenHovered = shareWhenHovered });
        c.Disposed += (s, e) =>
        {
            items.Remove(c);
            if (items.Count != 0) return;
            frame.Stop();
            pending = false;
            foreach (var bitmap in textures.Values) bitmap.Dispose();
            textures.Clear();
        };
        c.EnabledChanged += (s, e) => Refresh();
        c.VisibleChanged += (s, e) => Refresh();
    }

    public static Point? Center(Control c) => items[c].Center;

    public static void Refresh()
    {
        if(!Hardware.Motion)return;
        pending = false;
        if (paused || !Hardware.Motion) return;
        var screen = Control.MousePosition;
        // A drop-down or another window may cover the form, even during mouse capture.
        var handle = WindowFromPoint(screen);
        var hit = handle == IntPtr.Zero ? null : Control.FromChildHandle(handle);
        // WindowFromPoint skips disabled controls. They still occupy their tiles
        // while recording, so don't light their neighbours as if this were a gap.
        if (hit != null && !items.ContainsKey(hit))
        {
            var local = hit.PointToClient(screen);
            foreach (var child in items.Keys)
            {
                if (child.Parent != hit || !child.Visible || !child.Bounds.Contains(local)) continue;
                hit = child;
                break;
            }
        }
        Update(screen, hit);
    }

    public static void Clear()
    {
        pending = false;
        frame.Stop();
        Update(Point.Empty, null);
    }

    static Rectangle Footprint(Point center, int radius) =>
        new Rectangle(center.X - radius, center.Y - radius, radius * 2, radius * 2);

    // Erase the old footprint as well as painting the new one. For a gap
    // only the edge strips change, so the interior can stay untouched.
    static void Repaint(Control c, Point? before, Point? after, int radius)
    {
        var bounds = c.ClientRectangle;
        var dirty = Footprint(before ?? after.Value, radius);
        if (before.HasValue && after.HasValue)
            dirty = Rectangle.Union(dirty, Footprint(after.Value, radius));
        dirty.Intersect(bounds);
        if (dirty.Width <= 0 || dirty.Height <= 0) return;

        if ((before.HasValue && bounds.Contains(before.Value)) ||
            (after.HasValue && bounds.Contains(after.Value)))
        {
            c.Invalidate(dirty);
            return;
        }

        if (dirty.Top == bounds.Top) c.Invalidate(new Rectangle(dirty.Left, dirty.Top, dirty.Width, 1));
        if (dirty.Bottom == bounds.Bottom) c.Invalidate(new Rectangle(dirty.Left, dirty.Bottom - 1, dirty.Width, 1));
        if (dirty.Left == bounds.Left) c.Invalidate(new Rectangle(dirty.Left, dirty.Top, 1, dirty.Height));
        if (dirty.Right == bounds.Right) c.Invalidate(new Rectangle(dirty.Right - 1, dirty.Top, 1, dirty.Height));
    }

    static void Update(Point screen, Control hit)
    {
        var form = hit?.FindForm();
        // Only the large home tiles opt into sharing while hovered.
        // All other registered controls retain 2.0's exclusive hover:
        // nearby borders receive light only when the cursor is in a gap.
        Light hitLight = null;
        bool overControl = hit != null && items.TryGetValue(hit, out hitLight);
        foreach (var pair in items)
        {
            var c = pair.Key;
            var light = pair.Value;
            Point? next = null;
            bool receivesLight = !overControl || c == hit ||
                (hitLight.ShareWhenHovered && light.ShareWhenHovered);
            if (form != null && receivesLight && c.IsHandleCreated &&
                c.Visible && c.Enabled && c.FindForm() == form)
            {
                var local = c.PointToClient(screen);
                if (Near(c.ClientRectangle, local, light.Radius)) next = local;
            }

            // Invalidate both newly lit controls and those that just lost the light.
            if (next == light.Center) continue;
            var before = light.Center;
            light.Center = next;
            if (c.IsHandleCreated && c.Visible) Repaint(c, before, next, light.Radius);
        }
    }

    // Deterministic smoke-test of the same update path used by the cursor.
    internal static void VerifyCrossTile(Control first, Control adjacent)
    {
        try
        {
            Point inside = first.PointToScreen(new Point(first.Width - 8, first.Height / 2));
            Update(inside, first);
            if (!Center(first).HasValue || !first.ClientRectangle.Contains(Center(first).Value) ||
                !Center(adjacent).HasValue || adjacent.ClientRectangle.Contains(Center(adjacent).Value))
                throw new InvalidOperationException("Reveal did not reach the adjacent tile from inside the hovered tile.");

            Point far = first.PointToScreen(new Point(8, first.Height / 2));
            Update(far, first);
            if (!Center(first).HasValue || Center(adjacent).HasValue)
                throw new InvalidOperationException("Reveal lit a tile outside the light radius.");

            Point gap = first.PointToScreen(new Point(first.Width + 8, first.Height / 2));
            Update(gap, first.Parent);
            if (!Center(first).HasValue || !Center(adjacent).HasValue)
                throw new InvalidOperationException("Reveal did not reach both tiles from the gap.");
        }
        finally { Clear(); }
    }

    // Small controls must not inherit cross-tile hover.
    internal static void VerifyExclusiveHover(Control first, Control adjacent)
    {
        try
        {
            Point inside = first.PointToScreen(new Point(first.Width - 8, first.Height / 2));
            Update(inside, first);
            if (!Center(first).HasValue || !first.ClientRectangle.Contains(Center(first).Value) ||
                Center(adjacent).HasValue)
                throw new InvalidOperationException("A small control shared its hover light with a neighbor.");
        }
        finally { Clear(); }
    }

    static bool Near(Rectangle r, Point p, int radius)
    {
        int dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        int dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return dx < radius && dy < radius && dx * dx + dy * dy < radius * radius;
    }

    // Render each fixed intensity once. Animated opacity is applied at draw
    // time so the cache never holds a separate bitmap for every animation step.
    static Bitmap Texture(int radius, int alpha)
    {
        if (textures.TryGetValue((radius, alpha), out var bitmap)) return bitmap;
        int size = radius * 2;
        bitmap = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
        using var surface = Graphics.FromImage(bitmap);
        using var path = new GraphicsPath();
        path.AddEllipse(0, 0, size, size);
        using var brush = new PathGradientBrush(path)
        {
            CenterPoint = new Point(radius, radius),
            CenterColor = Color.FromArgb(alpha, 255, 255, 255),
            SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) }
        };
        surface.FillPath(brush, path);
        textures.Add((radius, alpha), bitmap);
        return bitmap;
    }

    public static void FillGlow(Graphics g, Point p, int radius, int alpha, double opacity = 1)
    {
        if (opacity <= 0) return;
        var bitmap = Texture(radius, alpha);
        var rect = Footprint(p, radius);
        if (opacity >= 1)
        {
            g.DrawImage(bitmap, rect, 0, 0, rect.Width, rect.Height, GraphicsUnit.Pixel);
            return;
        }
        using var fade = new ImageAttributes();
        fade.SetColorMatrix(new ColorMatrix { Matrix33 = (float)opacity });
        g.DrawImage(bitmap, rect, 0, 0, rect.Width, rect.Height, GraphicsUnit.Pixel, fade);
    }

    public static void BorderGlow(Graphics g, Rectangle r, Point p, int radius, int alpha, int thickness)
    {
        if (!Near(r, p, radius)) return;
        var bitmap = Texture(radius, alpha);
        var light = Footprint(p, radius);
        // Copy only the intersecting pixels. Never blend a corner twice.
        void Strip(int x, int y, int width, int height)
        {
            var dst = Rectangle.Intersect(light, new Rectangle(x, y, width, height));
            if (dst.Width <= 0 || dst.Height <= 0) return;
            g.DrawImage(bitmap, dst, dst.X - light.X, dst.Y - light.Y, dst.Width, dst.Height, GraphicsUnit.Pixel);
        }
        Strip(r.Left, r.Top, r.Width, thickness);
        Strip(r.Left, r.Bottom - thickness, r.Width, thickness);
        Strip(r.Left, r.Top + thickness, thickness, r.Height - 2 * thickness);
        Strip(r.Right - thickness, r.Top + thickness, thickness, r.Height - 2 * thickness);
    }
}

sealed class RevealFilter : IMessageFilter
{
    const int WM_MOUSEMOVE = 0x0200, WM_MOUSELEAVE = 0x02A3;
    public bool PreFilterMessage(ref Message m)
    {
        // WM_MOUSELEAVE also fires when crossing between child windows.
        if (m.Msg == WM_MOUSEMOVE) Reveal.RequestMove();
        else if (m.Msg == WM_MOUSELEAVE) Reveal.Refresh();
        return false;
    }
}

// One tick per composed frame, so 60/120/240 Hz screens each get their own rate.
// (A WinForms Timer only fires every 16-31 ms.) Tick runs on the UI thread.
sealed class FrameClock : IDisposable
{
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    volatile int run;
    public bool Enabled { get; private set; }
    public event EventHandler Tick;

    public void Start()
    {
        if (Enabled) return;
        Enabled = true;
        int mine = ++run;
        var ui = System.Threading.SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        new System.Threading.Thread(() =>
        {
            var done = new System.Threading.ManualResetEventSlim();
            var watch = new System.Diagnostics.Stopwatch();
            while (run == mine)
            {
                watch.Restart();
                if (DwmFlush() != 0) System.Threading.Thread.Sleep(15);
                // Never spin if DwmFlush returns at once (display off, remote session).
                else if (watch.Elapsed.TotalMilliseconds < 1) System.Threading.Thread.Sleep(3);
                if (run != mine) break;
                done.Reset();
                ui.Post(_ =>
                {
                    try { if (run == mine) Tick?.Invoke(this, EventArgs.Empty); }
                    finally { done.Set(); }
                }, null);
                // At most one tick queued: a slow frame is dropped, never piled up.
                while (!done.Wait(100) && run == mine) { }
            }
        }) { IsBackground = true }.Start();
    }

    public void Stop() { Enabled = false; run++; }
    public void Dispose() => Stop();
}
