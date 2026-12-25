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
    public event Action Completed;
    public bool Running => incoming != null;

    public PageTransition()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Visible = false;
        TabStop = false;
    }

    public static Bitmap CapturePage(Panel panel, bool transparent)
    {
        if (!panel.Visible || panel.Width <= 0 || panel.Height <= 0)
            throw new InvalidOperationException("Page must be visible to capture its children.");
        // RGB snapshot ignores the inconsistent alpha left by classic GDI
        // controls. Key out only the backdrop color on glass; solid themes
        // keep their full color. DWM remains behind the overlay.
        var result = new Bitmap(panel.Width, panel.Height, PixelFormat.Format24bppRgb);
        try
        {
            using (var g = Graphics.FromImage(result)) g.Clear(panel.BackColor);
            panel.DrawToBitmap(result, new Rectangle(Point.Empty, panel.Size));
            if (transparent) result.MakeTransparent(Color.Black);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void Start(Bitmap oldPage, Bitmap newPage, Rectangle bounds)
    {
        Stop();
        outgoing = oldPage; incoming = newPage;
        Bounds = bounds; progress = 0;
        Visible = true;
        BringToFront();
        Anim.Run((this, "page"), MotionMath.PageMs, t =>
        {
            if (t >= 1) { Stop(); Completed?.Invoke(); return; }
            progress = t;
            Invalidate();
        }, linear: true);
    }

    public void Stop()
    {
        Anim.Cancel((this, "page"));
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

    protected override void OnPaint(PaintEventArgs e)
    {
        Theme.FillBg(e.Graphics, ClientRectangle, Theme.Bg);
        if (incoming == null) return;
        var f = MotionMath.Page(progress);
        e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
        DrawFrame(e.Graphics, outgoing, ClientRectangle, f.oldOpacity);
        int w = (int)Math.Round(Width * f.scale), h = (int)Math.Round(Height * f.scale);
        DrawFrame(e.Graphics, incoming, new Rectangle((Width - w) / 2, (int)Math.Round((Height - h) * .46), w, h), f.opacity);
    }

    internal void VerifyMidFrame(Bitmap target)
    {
        double old = progress;
        try { progress = .5; DrawToBitmap(target, ClientRectangle); }
        finally { progress = old; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Stop(); opacity.Dispose(); }
        base.Dispose(disposing);
    }
}
