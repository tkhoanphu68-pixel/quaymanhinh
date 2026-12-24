using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Shared by ScreenRec and Setup. All controls use the same cursor sample.
static class Reveal
{
    sealed class Light
    {
        public int Radius;
        public Point? Center;
    }

    static readonly Dictionary<Control, Light> items = new Dictionary<Control, Light>();

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(Point point);

    public static void Register(Control c, int radius)
    {
        items.Add(c, new Light { Radius = radius });
        c.Disposed += (s, e) => items.Remove(c);
        c.EnabledChanged += (s, e) => Refresh();
        c.VisibleChanged += (s, e) => Refresh();
    }

    public static Point? Center(Control c) => items[c].Center;

    public static void Refresh()
    {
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

    public static void Clear() => Update(Point.Empty, null);

    static void Update(Point screen, Control hit)
    {
        var form = hit?.FindForm();
        // Over a Reveal control the light belongs exclusively to that control.
        // In the gaps each nearby border receives the same light in local coordinates.
        bool exclusive = hit != null && items.ContainsKey(hit);
        foreach (var pair in items)
        {
            var c = pair.Key;
            var light = pair.Value;
            Point? next = null;
            if (form != null && (!exclusive || c == hit) && c.IsHandleCreated &&
                c.Visible && c.Enabled && c.FindForm() == form)
            {
                var local = c.PointToClient(screen);
                if (Near(c.ClientRectangle, local, light.Radius)) next = local;
            }

            // Invalidate both newly lit controls and those that just lost the light.
            if (next == light.Center) continue;
            light.Center = next;
            if (c.IsHandleCreated && c.Visible) c.Invalidate();
        }
    }

    static bool Near(Rectangle r, Point p, int radius)
    {
        int dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        int dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return dx < radius && dy < radius && dx * dx + dy * dy < radius * radius;
    }

    public static void FillGlow(Graphics g, Point p, int radius, int alpha)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(p.X - radius, p.Y - radius, radius * 2, radius * 2);
        using var brush = new PathGradientBrush(path)
        {
            CenterPoint = p,
            CenterColor = Color.FromArgb(alpha, 255, 255, 255),
            SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) }
        };
        g.FillPath(brush, path);
    }

    public static void BorderGlow(Graphics g, Rectangle r, Point p, int radius, int alpha, int thickness)
    {
        if (!Near(r, p, radius)) return;
        var state = g.Save();
        g.IntersectClip(r);
        g.ExcludeClip(Rectangle.Inflate(r, -thickness, -thickness));
        FillGlow(g, p, radius, alpha);
        g.Restore(state);
    }
}

sealed class RevealFilter : IMessageFilter
{
    const int WM_MOUSEMOVE = 0x0200, WM_MOUSELEAVE = 0x02A3;
    public bool PreFilterMessage(ref Message m)
    {
        // WM_MOUSELEAVE also fires when crossing between child windows.
        if (m.Msg == WM_MOUSEMOVE || m.Msg == WM_MOUSELEAVE) Reveal.Refresh();
        return false;
    }
}
