using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Fixed-size, shared texture bank: no radial-gradient creation on every repaint.
internal static class TilePulse
{
    const int Side = 96;
    static readonly Bitmap[] cache = new Bitmap[MotionMath.PulseFrames];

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
                    double dx = (x + .5 - Side / 2.0) / (Side / 2.0), dy = (y + .5 - Side / 2.0) / (Side / 2.0);
                    int i = Math.Min(255, (int)Math.Round(Math.Sqrt(dx * dx + dy * dy) * 255));
                    int a = lut[i];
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

// An entire page is cached once. No per-frame repositioning of HWNDs or
// recapture, no resizing the form, no DWM/Acrylic state changes.
internal sealed class PageTransition : Control
{
    Bitmap outgoing, incoming;
    double progress;
    readonly ImageAttributes opacity = new();
    readonly MotionLayer layer = new();
    bool finishPending;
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

    public void Start(Bitmap oldPage, Bitmap newPage, Rectangle bounds)
    {
        Stop();
        outgoing = oldPage; incoming = newPage;
        finishPending = false;
        Bounds = bounds; progress = 0;
        Visible = true;
        BringToFront();
        Anim.Run((this, "page"), MotionMath.PageMs, t =>
        {
            if (t >= 1) { Stop(); Completed?.Invoke(); return; }
            progress = t;
            if (Theme.BlurOn && t > 0) PresentLayer();
            else Invalidate();
        }, linear: true);
    }

    public void Stop()
    {
        Anim.Cancel((this, "page"));
        layer.Hide();
        finishPending = false;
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

    void PaintFrame(Graphics g)
    {
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        if (incoming == null) return;
        var f = MotionMath.Page(progress);
        g.InterpolationMode = InterpolationMode.Bilinear;
        DrawFrame(g, outgoing, ClientRectangle, f.oldOpacity);
        int w = (int)Math.Round(Width * f.scale), h = (int)Math.Round(Height * f.scale);
        DrawFrame(g, incoming, new Rectangle((Width - w) / 2, (int)Math.Round((Height - h) * .46), w, h), f.opacity);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (!Theme.BlurOn) { PaintFrame(e.Graphics); return; }
        // Only the live material stays in the main HWND. Real alpha blending
        // of the moving foreground is done by UpdateLayeredWindow.
        Theme.FillBg(e.Graphics, ClientRectangle, Theme.Bg);
        if (!layer.Shown) PresentLayer();
    }

    void PresentLayer()
    {
        if (!Running || finishPending || !Visible) return;
        if (!layer.Present(FindForm(), PointToScreen(Point.Empty), Size, PaintFrame))
        {
            finishPending = true;
            BeginInvoke(new Action(() =>
            {
                if (!Running || !finishPending) return;
                Stop();
                Completed?.Invoke();
            }));
        }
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
