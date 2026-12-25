using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// A real per-pixel-alpha, non-activating, click-through owned window.
// GDI on the Acrylic/Mica HWND is not a reliable alpha compositing target:
// present motion through the Windows compositor instead.
internal sealed class MotionLayer : NativeWindow, IDisposable
{
    const int WS_POPUP = unchecked((int)0x80000000), WS_DISABLED = 0x08000000;
    const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20;
    const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    const uint ULW_ALPHA = 2;
    IntPtr dc, dib, oldObject;
    Bitmap pixels;
    Graphics canvas;
    Size size;
    IntPtr ownerHandle;
    bool failed;
    public bool Shown { get; private set; }

    [StructLayout(LayoutKind.Sequential)]
    struct XY { public int X, Y; public XY(int x, int y) { X=x; Y=y; } }
    [StructLayout(LayoutKind.Sequential)]
    struct Blend { public byte Op, Flags, ConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)]
    struct DibInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref DibInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll", SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc,
        ref XY dst, ref XY size, IntPtr srcDc, ref XY src, uint key, ref Blend blend, uint flags);

    void EnsureBuffer(Size requested)
    {
        if (pixels != null && size == requested) return;
        ReleaseBuffer();
        dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) throw new InvalidOperationException("Motion DC unavailable.");
        var info = new DibInfo { Size = 40, Width = requested.Width, Height = -requested.Height, Planes = 1, BitCount = 32 };
        dib = CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero || bits == IntPtr.Zero) throw new InvalidOperationException("Motion DIB unavailable.");
        oldObject = SelectObject(dc, dib);
        if (oldObject == IntPtr.Zero || oldObject == new IntPtr(-1)) throw new InvalidOperationException("Cannot select motion DIB.");
        pixels = new Bitmap(requested.Width, requested.Height, requested.Width * 4, PixelFormat.Format32bppPArgb, bits);
        canvas = Graphics.FromImage(pixels);
        size = requested;
    }

    public bool Present(Form owner, Point screen, Size requested, Action<Graphics> draw, byte windowAlpha = 255)
    {
        if (failed || owner == null || owner.IsDisposed || !owner.Visible || owner.WindowState == FormWindowState.Minimized ||
            requested.Width <= 0 || requested.Height <= 0) return false;
        try
        {
            if (Handle != IntPtr.Zero && ownerHandle != owner.Handle)
            {
                Hide(); DestroyHandle();
            }
            if (Handle == IntPtr.Zero)
            {
                ownerHandle = owner.Handle;
                CreateHandle(new CreateParams
                {
                    Parent = ownerHandle, Style = WS_POPUP | WS_DISABLED,
                    ExStyle = WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
                    X = screen.X, Y = screen.Y, Width = requested.Width, Height = requested.Height
                });
            }
            EnsureBuffer(requested);
            // Reuse the DIB and Graphics across frames. Native global alpha
            // handles a single fading page without a per-pixel ColorMatrix.
            canvas.ResetTransform();
            canvas.ResetClip();
            canvas.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            canvas.Clear(Color.FromArgb(0, 0, 0, 0));
            canvas.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
            canvas.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            draw(canvas);
            canvas.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
            var dst = new XY(screen.X, screen.Y);
            var dimensions = new XY(requested.Width, requested.Height);
            var source = new XY(0, 0);
            var blend = new Blend { ConstantAlpha = windowAlpha, AlphaFormat = 1 };
            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref dimensions, dc, ref source, 0, ref blend, ULW_ALPHA))
                throw new InvalidOperationException("Motion layer presentation failed.");
            if (!Shown) { ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */); Shown = true; }
            return true;
        }
        catch
        {
            failed = true;
            Hide();
            ReleaseBuffer();
            if (Handle != IntPtr.Zero) DestroyHandle();
            return false;
        }
    }

    public void Hide()
    {
        if (Shown && Handle != IntPtr.Zero) ShowWindow(Handle, 0);
        Shown = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; } // HTTRANSPARENT
        if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }  // MA_NOACTIVATE
        base.WndProc(ref m);
    }

    void ReleaseBuffer()
    {
        canvas?.Dispose(); canvas = null;
        pixels?.Dispose(); pixels = null;
        if (dc != IntPtr.Zero && oldObject != IntPtr.Zero && oldObject != new IntPtr(-1)) SelectObject(dc, oldObject);
        if (dib != IntPtr.Zero) DeleteObject(dib);
        if (dc != IntPtr.Zero) DeleteDC(dc);
        dc = dib = oldObject = IntPtr.Zero;
        size = Size.Empty;
    }

    public void Dispose()
    {
        Hide();
        if (Handle != IntPtr.Zero) DestroyHandle();
        ReleaseBuffer();
    }
}
