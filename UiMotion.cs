using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Fixed-size, shared texture bank: no radial-gradient creation on every repaint.
internal static class TilePulse
{
    const int Side = 96;
    static readonly Bitmap[] cache = new Bitmap[MotionMath.PulseFrames];
    static readonly byte[] radial = BuildRadialMap();

    static byte[] BuildRadialMap()
    {
        var map = new byte[Side * Side];
        for (int y = 0; y < Side; y++)
        for (int x = 0; x < Side; x++)
        {
            double dx = (x + .5 - Side / 2.0) / (Side / 2.0), dy = (y + .5 - Side / 2.0) / (Side / 2.0);
            map[y * Side + x] = (byte)Math.Min(255, (int)Math.Round(Math.Sqrt(dx * dx + dy * dy) * 255));
        }
        return map;
    }

    public static Rectangle Bounds(Point center, int height, int frame)
    {
        if (frame < 0) return Rectangle.Empty;
        int r = (int)Math.Ceiling(height * MotionMath.Pulse((double)frame / (MotionMath.PulseFrames - 1)).radius);
        return new Rectangle(center.X - r, center.Y - r, r * 2, r * 2);
    }

    static Bitmap Texture(int frame)
    {
        if (cache[frame] != null) return cache[frame];
        var shape = MotionMath.Pulse((double)frame / (MotionMath.PulseFrames - 1));
        var bitmap = new Bitmap(Side, Side, PixelFormat.Format32bppPArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, Side, Side), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            // A radial lookup table avoids expensive exponentials per pixel.
            var lut = new byte[256];
            for (int i = 0; i < lut.Length; i++)
                lut[i] = (byte)Math.Round(255 * shape.alpha * MotionMath.Profile(i / 255.0, shape.peak, shape.sigma));
            var row = new byte[Side * 4];
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                {
                    int a = lut[radial[y * Side + x]];
                    row[x * 4] = (byte)(245 * a / 255);
                    row[x * 4 + 1] = (byte)(248 * a / 255);
                    row[x * 4 + 2] = (byte)(242 * a / 255);
                    row[x * 4 + 3] = (byte)a;
                }
                Marshal.Copy(row, 0, IntPtr.Add(data.Scan0, y * data.Stride), row.Length);
            }
        }
        finally { bitmap.UnlockBits(data); }
        cache[frame] = bitmap;
        return bitmap;
    }

    public static void Draw(Graphics g, Point center, int height, int frame)
    {
        if (frame < 0 || frame >= MotionMath.PulseFrames - 1) return;
        var r = Bounds(center, height, frame);
        g.DrawImage(Texture(frame), r);
    }

    // Convert a white glyph mask to premultiplied colored pixels; this keeps
    // text antialiasing intact without black fringes during the tilt.
    public static Bitmap ContentTexture(Size size, Action<Graphics> renderMask,
        Color icon, Color title, Color subtitle)
    {
        using var mask = new Bitmap(size.Width, size.Height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(mask))
        {
            g.Clear(Color.Black);
            renderMask(g);
        }
        var result = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        var bounds = new Rectangle(Point.Empty, size);
        try
        {
            var src = mask.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var dst = result.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    var input = new byte[size.Width * 3];
                    var output = new byte[size.Width * 4];
                    for (int y = 0; y < size.Height; y++)
                    {
                        Marshal.Copy(IntPtr.Add(src.Scan0, y * src.Stride), input, 0, input.Length);
                        for (int x = 0; x < size.Width; x++)
                        {
                            int i = x * 3, j = x * 4;
                            int a = (input[i] + input[i+1] + input[i+2] + 1) / 3;
                            var c = x < 90 ? icon : y < 54 ? title : subtitle;
                            output[j] = (byte)(c.B * a / 255);
                            output[j+1] = (byte)(c.G * a / 255);
                            output[j+2] = (byte)(c.R * a / 255);
                            output[j+3] = (byte)a;
                        }
                        Marshal.Copy(output, 0, IntPtr.Add(dst.Scan0, y * dst.Stride), output.Length);
                    }
                }
                finally { result.UnlockBits(dst); }
            }
            finally { mask.UnlockBits(src); }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public static void Release()
    {
        for (int i = 0; i < cache.Length; i++) { cache[i]?.Dispose(); cache[i] = null; }
    }
}

// Complete the real control paint before removing the compositor surface.
// No blank frame between the final animation frame and the live UI.
internal static class MotionHandoff
{
    [DllImport("user32.dll")]
    static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr rgn, uint flags);
    public static void PaintNow(Control c)
    {
        if (c == null || c.IsDisposed || !c.Visible || !c.IsHandleCreated) return;
        const uint RDW_INVALIDATE = 1, RDW_NOERASE = 0x20, RDW_ALLCHILDREN = 0x80, RDW_UPDATENOW = 0x100;
        if (!RedrawWindow(c.Handle, IntPtr.Zero, IntPtr.Zero,
            RDW_INVALIDATE | RDW_NOERASE | RDW_ALLCHILDREN | RDW_UPDATENOW)) c.Refresh();
    }
}

// An entire page is cached once. No per-frame repositioning of HWNDs or
// recapture, no resizing the form, no DWM/Acrylic state changes.
internal sealed class PageTransition : Control
{
    Bitmap outgoing, incoming;
    double progress;
    readonly ImageAttributes opacity = new();
    readonly MotionLayer layer = new();
    bool finishPending, handingOff;
    (int size, int alpha, int oldAlpha)? lastFrame;
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    public event Action Completed;
    public bool Running => incoming != null;

    public PageTransition()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Visible = false;
        TabStop = false;
    }

    internal sealed class TransparentCaptureException : InvalidOperationException
    {
        public TransparentCaptureException() : base("Page backdrop could not be captured transparently.") { }
    }

    static IEnumerable<Surface> Surfaces(Control root)
    {
        if (root is Surface surface) yield return surface;
        foreach (Control child in root.Controls)
            if (child.Visible)
                foreach (var nested in Surfaces(child)) yield return nested;
    }

    static Bitmap CaptureMatte(Panel panel, Color? matte)
    {
        var result = new Bitmap(panel.Width, panel.Height, PixelFormat.Format24bppRgb);
        var previous = Theme.SnapshotMatte;
        var surfaces = matte.HasValue
            ? Surfaces(panel).Select(p => (panel: p, color: p.BackColor)).ToArray()
            : Array.Empty<(Surface panel, Color color)>();
        try
        {
            Theme.SnapshotMatte = matte;
            // Also set the native brush color while printing. Some GDI
            // children obtain their parent's brush instead of calling Paint.
            foreach (var item in surfaces) item.panel.BackColor = matte.Value;
            using (var g = Graphics.FromImage(result)) g.Clear(matte ?? panel.BackColor);
            panel.DrawToBitmap(result, new Rectangle(Point.Empty, panel.Size));
            return result;
        }
        catch { result.Dispose(); throw; }
        finally
        {
            foreach (var item in surfaces) item.panel.BackColor = item.color;
            Theme.SnapshotMatte = previous;
        }
    }

    public static Bitmap CapturePage(Panel panel, bool transparent)
    {
        if (!panel.Visible || panel.Width <= 0 || panel.Height <= 0)
            throw new InvalidOperationException("Page must be visible to capture its children.");
        if (!transparent) return CaptureMatte(panel, null);

        // Recover real coverage instead of keying out pure black. Keying only
        // black made antialiased letters and the entire soft ripple opaque.
        using var dark = CaptureMatte(panel, Color.Black);
        using var light = CaptureMatte(panel, Color.White);
        var image = RecoverAlpha(dark, light);
        // A Surface that failed to print its matte must not turn into a
        // full opaque rectangle on glass. Navigation falls back to live UI.
        if (image.GetPixel(0, 0).A > 8 || image.GetPixel(image.Width - 1, image.Height - 1).A > 8)
        {
            image.Dispose();
            throw new TransparentCaptureException();
        }
        return image;
    }

    static Bitmap RecoverAlpha(Bitmap dark, Bitmap light)
    {
        var bounds = new Rectangle(Point.Empty, dark.Size);
        var result = new Bitmap(dark.Width, dark.Height, PixelFormat.Format32bppPArgb);
        try
        {
            var a = dark.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                var b = light.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try
                {
                    var output = result.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    try
                    {
                        var rowA = new byte[dark.Width * 3];
                        var rowB = new byte[dark.Width * 3];
                        var rowOut = new byte[dark.Width * 4];
                        for (int y = 0; y < dark.Height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(a.Scan0, a.Stride * y), rowA, 0, rowA.Length);
                            Marshal.Copy(IntPtr.Add(b.Scan0, b.Stride * y), rowB, 0, rowB.Length);
                            for (int x = 0, i = 0, j = 0; x < dark.Width; x++, i += 3, j += 4)
                            {
                                byte alpha = MotionMath.RecoverAlpha(
                                    rowA[i], rowA[i+1], rowA[i+2], rowB[i], rowB[i+1], rowB[i+2]);
                                rowOut[j] = rowA[i];
                                rowOut[j+1] = rowA[i+1];
                                rowOut[j+2] = rowA[i+2];
                                rowOut[j+3] = alpha;
                            }
                            Marshal.Copy(rowOut, 0, IntPtr.Add(output.Scan0, output.Stride * y), rowOut.Length);
                        }
                    }
                    finally { result.UnlockBits(output); }
                }
                finally { light.UnlockBits(b); }
            }
            finally { dark.UnlockBits(a); }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    IntPtr gpu;
    System.Windows.Forms.Timer completion;
    public void Start(Bitmap oldPage, Bitmap newPage, Rectangle bounds)
    {
        Stop();
        outgoing = oldPage; incoming = newPage;
        finishPending = handingOff = false;
        Bounds = bounds; progress = 0; lastFrame = null;
        Visible = true;
        BringToFront();
        if (Program.SmokeTest) return; // raster-only test, no live compositor needed
        gpu=VisualLayer.Open(this,0,incoming,outgoing);
        if(gpu!=IntPtr.Zero)
        {
            layer.Hide();
            completion=new System.Windows.Forms.Timer{Interval=MotionMath.PageMs};
            completion.Tick+=(_,_)=>Complete();
            completion.Start();
            MotionHandoff.PaintNow(this);
            return;
        }
        // First frame is actually presented before the caller hides old HWNDs.
        if (Theme.BlurOn && !PresentCurrentFrame())
            throw new InvalidOperationException("Motion compositor unavailable.");
        MotionHandoff.PaintNow(this);
        Anim.Run((this, "page"), MotionMath.PageMs, t =>
        {
            if (!Running || handingOff || t <= 0) return;
            progress = t;
            // The last part of the decelerating tail often differs by less
            // than a quarter pixel or one alpha level. Keep the clock but
            // skip redundant GDI/UpdateLayeredWindow submissions.
            var f = MotionMath.Page(t);
            var key = ((int)Math.Round(Width * f.scale * 4),
                (int)Math.Round(f.opacity * 255), (int)Math.Round(f.oldOpacity * 255));
            if (t < 1 && lastFrame == key) return;
            lastFrame = key;
            if (Theme.BlurOn)
            {
                if (!PresentCurrentFrame()) { RequestComplete(); return; }
            }
            else
            {
                Invalidate();
                if (t >= 1) Update();
            }
            if (t >= 1) Complete();
        }, linear: true);
    }

    // Keep both surfaces alive while MainForm restores and paints the
    // destination. Stop() is called only after the real page is ready.
    public void BeginHandoff()
    {
        handingOff = true;
        Anim.Cancel((this, "page"));
    }

    [DllImport("dwmapi.dll")] static extern int DwmFlush();

    // The handoff below reorders child windows, which drops the animation layer
    // before the real page has painted (one blank frame = flash). Hold the last
    // frame in a separate top-level layer until the page is on screen.
    public void Cover()
    {
        if (!Running || !Visible || Program.SmokeTest) return;
        if (layer.Present(FindForm(), PointToScreen(Point.Empty), Size, g => g.DrawImageUnscaled(incoming, 0, 0)))
            DwmFlush();
    }

    // Let DWM compose the painted page before the cover goes away.
    public void Settle() { if (layer.Shown) DwmFlush(); }

    void Complete()
    {
        if (!Running || handingOff) return;
        BeginHandoff();
        if (Completed != null) Completed.Invoke();
        else Stop();
    }

    void RequestComplete()
    {
        if (finishPending || handingOff) return;
        finishPending = true;
        BeginInvoke(new Action(() =>
        {
            if (Running && finishPending && !handingOff) Complete();
        }));
    }

    public void Stop()
    {
        Anim.Cancel((this, "page"));
        completion?.Dispose();completion=null;
        VisualLayer.Close(ref gpu);
        layer.Hide();
        finishPending = handingOff = false; lastFrame = null;
        if (!IsDisposed && Visible) Visible = false;
        outgoing?.Dispose(); outgoing = null;
        incoming?.Dispose(); incoming = null;
        progress = 0;
    }

    void DrawFrame(Graphics g, Bitmap bitmap, Rectangle dst, float alpha)
    {
        if (bitmap == null || alpha <= 0) return;
        opacity.SetColorMatrix(new ColorMatrix { Matrix33 = alpha });
        g.DrawImage(bitmap, dst, 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, opacity);
    }

    RectangleF Scaled(float scale)
    {
        float w = Width * scale, h = Height * scale;
        return new RectangleF((Width - w) * .5f, (Height - h) * .46f, w, h);
    }

    void PaintFrame(Graphics g)
    {
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        if (incoming == null) return;
        var f = MotionMath.Page(progress);
        g.InterpolationMode = InterpolationMode.Bilinear;
        DrawFrame(g, outgoing, ClientRectangle, f.oldOpacity);
        if (f.opacity >= .999f) g.DrawImage(incoming, Scaled(f.scale));
        else DrawFrame(g, incoming, Rectangle.Round(Scaled(f.scale)), f.opacity);
    }

    bool PresentCurrentFrame()
    {
        if (!Running || !Visible || handingOff) return false;
        var f = MotionMath.Page(progress);
        // For most of the animation only one bitmap is needed. The OS
        // applies opacity to the entire premultiplied window in one operation.
        if (outgoing == null || f.oldOpacity <= 0)
            return layer.Present(FindForm(), PointToScreen(Point.Empty), Size,
                g => g.DrawImage(incoming, Scaled(f.scale)),
                (byte)Math.Clamp((int)Math.Round(f.opacity * 255), 0, 255));
        if (f.opacity <= 0)
            return layer.Present(FindForm(), PointToScreen(Point.Empty), Size,
                g => g.DrawImageUnscaled(outgoing, 0, 0));
        return layer.Present(FindForm(), PointToScreen(Point.Empty), Size, PaintFrame);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if(gpu!=IntPtr.Zero){Theme.FillBg(e.Graphics,ClientRectangle,Theme.Bg);return;}
        if (!Theme.BlurOn) { PaintFrame(e.Graphics); return; }
        Theme.FillBg(e.Graphics, ClientRectangle, Theme.Bg);
        // Timer owns presentation, WM_PAINT only clears the native background.
        if (!Program.SmokeTest && Running && !layer.Shown && !handingOff && !finishPending && !PresentCurrentFrame())
            RequestComplete();
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_LBUTTONDOWN = 0x0201;
        if (m.Msg == WM_LBUTTONDOWN && Running && !handingOff && !Program.SmokeTest)
        {
            var owner = FindForm();
            int pos = unchecked((int)m.LParam.ToInt64());
            var screen = PointToScreen(new Point((short)(pos & 0xffff), (short)(pos >> 16)));
            Complete();
            // Deliver this same physical click to the now-visible control in
            // our own form, not to a different process or the desktop.
            Control target = owner;
            while (target != null && !target.IsDisposed)
            {
                var next = target.GetChildAtPoint(target.PointToClient(screen),
                    GetChildAtPointSkip.Invisible | GetChildAtPointSkip.Disabled);
                if (next == null || next == this) break;
                target = next;
            }
            if (target != null && target != owner && target != this &&
                target.Visible && target.Enabled && target.IsHandleCreated && !target.IsDisposed)
            {
                Point p = target.PointToClient(screen);
                if (target.ClientRectangle.Contains(p))
                    SendMessage(target.Handle, WM_LBUTTONDOWN, m.WParam,
                        new IntPtr((p.X & 0xffff) | ((p.Y & 0xffff) << 16)));
            }
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
    }

    internal void VerifyMidFrame(Bitmap target)
    {
        double old = progress;
        try
        {
            progress = .5;
            using var g = Graphics.FromImage(target);
            PaintFrame(g);
        }
        finally { progress = old; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Stop(); layer.Dispose(); opacity.Dispose(); }
        base.Dispose(disposing);
    }
}
