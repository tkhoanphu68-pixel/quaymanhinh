using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

internal enum UpdateState { Idle, Checking, Current, Available, Downloading, Waiting, Installing, Failed }

// UI follows ScreenRec's existing accent and compact rectangular layout. The
// only image here is the supplied update artwork, not a system Settings page.
internal sealed class UpdateStatusDisplay : Control
{
    static readonly Font Large = new("Segoe UI", 15f);
    static readonly Font Small = new("Segoe UI", 9.5f);
    Bitmap white, black;
    string heading = L.T("Software updates"), detail = L.T("Installed version:") + " " + Updater.Current;
    string checkedText = L.T("Not checked yet");
    UpdateState state;
    int progress = -2;

    public UpdateStatusDisplay()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        white = ReadIcon("ScreenRec.UpdateIconWhite.png");
        black = ReadIcon("ScreenRec.UpdateIconBlack.png");
        AccessibleName = "Software update status";
        AccessibleRole = AccessibleRole.StaticText;
    }

    static Bitmap ReadIcon(string name)
    {
        using var stream = typeof(UpdateStatusDisplay).Assembly.GetManifestResourceStream(name);
        if (stream == null) return null;
        using var img = Image.FromStream(stream);
        return new Bitmap(img);
    }

    public void Set(UpdateState value, string title, string message, DateTime? last, int percent = -2)
    {
        state = value; heading = title; detail = message; progress = percent;
        checkedText = last.HasValue ? L.T("Last checked:") + " " + last.Value.ToString("dd/MM/yyyy HH:mm") : L.T("Not checked yet");
        AccessibleDescription = title + ". " + message + ". " + checkedText;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        var icon = white;
        if (icon != null)
        {
            var old = g.InterpolationMode; g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(icon, new Rectangle(6, 10, 52, 52));
            g.InterpolationMode = old;
        }
        Color stateColor = state switch
        {
            UpdateState.Current => Color.FromArgb(65, 205, 126),
            UpdateState.Available or UpdateState.Waiting => Color.FromArgb(255, 190, 65),
            UpdateState.Failed => Color.FromArgb(241, 104, 104),
            UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing => Theme.Mix(Theme.Accent, Color.White, .3),
            _ => Color.Gray
        };
        using (var dot = new SolidBrush(stateColor)) g.FillRectangle(dot, 52, 56, 12, 12);
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        int w = Width - 82;
        TextRenderer.DrawText(g, heading, Large, new Rectangle(80, 0, w, 28), Color.White, F);
        TextRenderer.DrawText(g, detail, Small, new Rectangle(80, 31, w, 19), Color.FromArgb(217,217,217), F);
        TextRenderer.DrawText(g, checkedText, Small, new Rectangle(80, 51, w, 18), Theme.SubText, F);
        if (progress >= 0)
        {
            using var track = new SolidBrush(Color.FromArgb(70,70,74));
            using var fill = new SolidBrush(Theme.Accent);
            g.FillRectangle(track, 80, 73, w, 3);
            g.FillRectangle(fill, 80, 73, (int)(w * Math.Clamp(progress,0,100) / 100.0), 3);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { white?.Dispose(); black?.Dispose(); }
        base.Dispose(disposing);
    }
}

internal sealed class FeatureUpdateCard : Control
{
    static readonly Font Heading = new("Segoe UI", 15f);
    static readonly Font Body = new("Segoe UI", 10f);
    static readonly Color CardSurface = Color.FromArgb(22, 24, 37);
    readonly RevealButton primary = new() { Text = L.T("Download and install"), Bordered = true, TabStop = true };
    readonly RevealButton secondary = new() { Text = L.T("Release notes"), BaseColor = Theme.Button, TabStop = true };
    Bitmap artwork;
    public FeaturePackage Content { get; private set; }
    public event Action Install;
    public event Action<FeatureAction> Secondary;

    public FeatureUpdateCard()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Featured ScreenRec update";
        primary.SetBounds(20, 139, 208, 34);
        secondary.SetBounds(238, 139, 163, 34);
        Controls.AddRange(new Control[] { primary, secondary });
        primary.Click += (_, _) => { if (Content != null) Install?.Invoke(); };
        secondary.Click += (_, _) => { if (Content != null) Secondary?.Invoke(Content.Page.SecondaryAction); };
        RefreshTheme();
    }

    public bool SetContent(FeaturePackage package)
    {
        if (ReferenceEquals(Content, package)) return Content != null;
        Clear();
        if (package == null || !FeatureUpdateService.ValidThumbnail(package.Thumbnail)) return false;
        Bitmap next = null;
        try
        {
            using var stream = new MemoryStream(package.Thumbnail, false);
            using var img = Image.FromStream(stream, false, true);
            if (img.Width > 2048 || img.Height > 2048) return false;
            // Decode once into a small, cached opaque slot. No image scaling
            // on the mouse-move path and no source stream kept open.
            // One cached image: a softly defocused transition on the left,
            // gradually revealing the sharp illustration on the right.
            next = FeatheredArtwork(img, 316, 184);
            artwork = next; next = null;
            Content = package;
            primary.Text = L.T(package.Page.PrimaryLabel);
            secondary.Text = L.T(package.Page.SecondaryLabel);
            AccessibleDescription = package.Page.Title + ". " + package.Page.Description;
            Invalidate();
            return true;
        }
        catch { Clear(); return false; }
        finally { next?.Dispose(); }
    }

    static Bitmap FeatheredArtwork(Image image, int w, int h)
    {
        using var sharp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(sharp))
        {
            g.Clear(CardSurface);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            double scale = Math.Max((double)w / image.Width, (double)h / image.Height);
            float rw = (float)(image.Width * scale), rh = (float)(image.Height * scale);
            g.DrawImage(image, new RectangleF((w-rw)/2, (h-rh)/2, rw, rh));
        }
        using var tiny = new Bitmap(26, 15, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(tiny))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(sharp, new Rectangle(0,0,tiny.Width,tiny.Height));
        }
        using var soft = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(soft))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(tiny, new Rectangle(0,0,w,h));
        }
        var result = new Bitmap(w,h,PixelFormat.Format32bppPArgb);
        var rect = new Rectangle(0,0,w,h);
        try
        {
            var a = sharp.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try
            {
                var b = soft.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                try
                {
                    var dst = result.LockBits(rect,ImageLockMode.WriteOnly,PixelFormat.Format32bppPArgb);
                    try
                    {
                        byte[] ar = new byte[w*4], br = new byte[w*4], output = new byte[w*4];
                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(IntPtr.Add(a.Scan0,y*a.Stride),ar,0,ar.Length);
                            Marshal.Copy(IntPtr.Add(b.Scan0,y*b.Stride),br,0,br.Length);
                            for (int x = 0; x < w; x++)
                            {
                                double fade = MotionMath.Smooth(0,112,x);
                                double detail = MotionMath.Smooth(30,152,x);
                                int at = x*4;
                                for (int c = 0; c < 3; c++)
                                {
                                    int bg = c == 0 ? CardSurface.B : c == 1 ? CardSurface.G : CardSurface.R;
                                    double pixel = br[at+c] + (ar[at+c]-br[at+c])*detail;
                                    output[at+c] = (byte)Math.Clamp((int)Math.Round(bg+(pixel-bg)*fade),0,255);
                                }
                                output[at+3] = 255;
                            }
                            Marshal.Copy(output,0,IntPtr.Add(dst.Scan0,y*dst.Stride),output.Length);
                        }
                    }
                    finally { result.UnlockBits(dst); }
                }
                finally { soft.UnlockBits(b); }
            }
            finally { sharp.UnlockBits(a); }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void SetBusy(bool busy) { primary.Enabled = !busy; secondary.Enabled = !busy; }
    public void RefreshTheme()
    {
        primary.BaseColor = Theme.Mix(Color.FromArgb(32,32,32), Theme.Accent, .65);
        primary.Invalidate(); Invalidate();
    }

    public void Clear()
    {
        Content = null;
        artwork?.Dispose(); artwork = null;
        AccessibleDescription = "";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        // Quiet navy surface, independent of the wallpaper/accent; artwork
        // gets a dedicated full-height slot rather than competing with text.
        Color surface = CardSurface;
        using (var b = new SolidBrush(surface)) g.FillRectangle(b, ClientRectangle);
        if (artwork != null)
            g.DrawImageUnscaled(artwork, Width-artwork.Width, 0);
        using (var pen = new Pen(Color.FromArgb(57,75,91)))
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        if (Content == null) return;
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, L.T(Content.Page.Title), Heading, new Rectangle(20, 14, 385, 55), Color.White, F);
        TextRenderer.DrawText(g, L.T(Content.Page.Description), Body, new Rectangle(20, 72, 385, 58),
            Color.FromArgb(226,226,226), F);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) artwork?.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class AboutDisplay : Control
{
    static readonly Font Head = new("Segoe UI Light", 25f);
    static readonly Font LabelFont = new("Segoe UI", 10f);
    static readonly Font Strong = new("Segoe UI Semibold", 11f);
    const int IconSize = 76;
    Bitmap icon;
    bool originalLogo;

    public AboutDisplay()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "About ScreenRec";
        AccessibleDescription = "ScreenRec " + Updater.Current + ", by FluxCM. Windows screen recorder.";
    }
    public void SetIcon(Icon logo)
    {
        icon?.Dispose(); icon = null; originalLogo = false;
        // Load the supplied 1620 px original once. Render a premultiplied
        // thumbnail at its final size, never enlarge a 16/32 px shell icon.
        try
        {
            using var stream = typeof(AboutDisplay).Assembly.GetManifestResourceStream("ScreenRec.AppLogo.png");
            if (stream != null)
            {
                using var image = Image.FromStream(stream);
                icon = new Bitmap(IconSize, IconSize, PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(icon);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                using var attributes = new ImageAttributes();
                attributes.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(image, new Rectangle(0, 0, IconSize, IconSize), 0, 0,
                    image.Width, image.Height, GraphicsUnit.Pixel, attributes);
                originalLogo = true;
            }
        }
        catch { icon?.Dispose(); icon = null; }
        if (icon == null && logo != null)
        {
            using var best = new Icon(logo, new Size(IconSize, IconSize));
            icon = best.ToBitmap();
        }
        Invalidate();
    }

    internal void VerifyIcon()
    {
        if (!originalLogo || icon == null || icon.Width != IconSize || icon.Height != IconSize ||
            icon.GetPixel(0, 0).A > 8 || icon.GetPixel(IconSize / 2, IconSize / 2).A < 250)
            throw new InvalidOperationException("About logo resource or alpha coverage is invalid.");
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        // Only the original artwork; the rounded transparent corners reveal
        // the same backdrop as the rest of the About page.
        if (icon != null) g.DrawImageUnscaled(icon, 0, 8);
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, "ScreenRec", Head, new Rectangle(96, 4, Width-96, 45), Color.White, F);
        TextRenderer.DrawText(g, L.T("Version") + " " + Updater.Current + " Re  •  FluxCM", LabelFont,
            new Rectangle(96, 50, Width-96, 24), Theme.SubText, F);
        TextRenderer.DrawText(g, L.T("Lightweight Windows recorder for full screen, regions and windows, with system audio and microphone."),
            LabelFont, new Rectangle(0, 102, Width, 56), Color.FromArgb(235,235,235),
            TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
        using (var line = new Pen(Theme.Frame)) g.DrawLine(line, 0, 169, Width, 169);
        TextRenderer.DrawText(g, L.T("Developer"), Strong, new Rectangle(0, 183, 165, 23), Color.White, F);
        TextRenderer.DrawText(g, "Nguyen Khoi Nguyen  /  FluxCM", LabelFont,
            new Rectangle(175, 183, Width-175, 23), Theme.SubText, F);
        TextRenderer.DrawText(g, L.T("Platform"), Strong, new Rectangle(0, 216, 165, 23), Color.White, F);
        TextRenderer.DrawText(g, "Windows 10 / 11  •  x64  •  .NET 8", LabelFont,
            new Rectangle(175, 216, Width-175, 23), Theme.SubText, F);
        TextRenderer.DrawText(g, L.T("Components"), Strong, new Rectangle(0, 249, 165, 23), Color.White, F);
        TextRenderer.DrawText(g, "ScreenRecorderLib  •  Update icon by Icons8", LabelFont,
            new Rectangle(175, 249, Width-175, 23), Theme.SubText, F);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) icon?.Dispose();
        base.Dispose(disposing);
    }
}
