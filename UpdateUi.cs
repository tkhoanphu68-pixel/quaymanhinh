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
    static readonly Rectangle GlyphBounds = new(0, 0, 76, 78);
    static readonly RectangleF OrbitBounds = new(5, 6, 64, 64);
    static readonly Color Track = Color.FromArgb(92, 92, 96);
    readonly System.Windows.Forms.Timer ringClock = new() { Interval = 15 };
    Bitmap white;
    Form owner;
    string heading = L.T("Software updates"), detail = L.T("Installed version:") + " " + Updater.Current;
    string checkedText = L.T("Not checked yet");
    UpdateState state;
    int progress = -2;
    bool settling, disposingRing;
    double spinStarted, settleStarted;
    UpdateRingFrame settleFrom;
    Color entryColor, settleColor;

    static double Now => System.Diagnostics.Stopwatch.GetTimestamp() *
        (1000.0 / System.Diagnostics.Stopwatch.Frequency);

    public UpdateStatusDisplay()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        white = ReadIcon("ScreenRec.UpdateIconWhite.png");
        ringClock.Tick += (_, _) =>
        {
            if (!CanAnimate) { SyncClock(); return; }
            if (settling && Now - settleStarted >= UpdateRingMotion.FinishMs)
                settling = false;
            Invalidate(GlyphBounds);
            SyncClock();
        };
        AccessibleName = "Software update status";
        AccessibleRole = AccessibleRole.StaticText;
    }

    static Bitmap ReadIcon(string name)
    {
        using var stream = typeof(UpdateStatusDisplay).Assembly.GetManifestResourceStream(name);
        if (stream == null) return null;
        using var img = Image.FromStream(stream);
        // Cache a small premultiplied icon once, rather than resampling at
        // every timer tick. The circle is the only changing graphic.
        var bitmap = new Bitmap(48, 48, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(img, new Rectangle(0, 0, 48, 48));
        }
        return bitmap;
    }

    static bool Busy(UpdateState value) =>
        value is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;

    static Color StateColor(UpdateState value) => value switch
    {
        UpdateState.Current => Color.FromArgb(65, 205, 126),
        UpdateState.Available or UpdateState.Waiting => Color.FromArgb(255, 190, 65),
        UpdateState.Failed => Color.FromArgb(241, 104, 104),
        UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing =>
            Theme.Mix(Theme.Accent, Color.White, .38),
        _ => Color.FromArgb(142, 142, 148)
    };

    bool CanAnimate => !disposingRing && !Program.SmokeTest && IsHandleCreated && Visible &&
        owner != null && !owner.IsDisposed && owner.WindowState != FormWindowState.Minimized &&
        Hardware.Motion;

    // Only run the 15 ms clock when there is visible motion. A static ring
    // costs nothing after settling, on a different tab, or in the tray.
    void SyncClock()
    {
        if (disposingRing || ringClock == null) return;
        if (!CanAnimate)
        {
            settling = false;
            ringClock.Stop();
        }
        else if (Busy(state) || settling)
        {
            if (!ringClock.Enabled) ringClock.Start();
        }
        else ringClock.Stop();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        owner = FindForm();
        if (owner != null) owner.Resize += OwnerResized;
        SyncClock();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (owner != null) owner.Resize -= OwnerResized;
        owner = null;
        if (!disposingRing) ringClock.Stop();
        settling = false;
        base.OnHandleDestroyed(e);
    }

    void OwnerResized(object sender, EventArgs e)
    {
        SyncClock();
        if (!disposingRing && Visible) Invalidate(GlyphBounds);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        SyncClock();
        if (!disposingRing && Visible) Invalidate(GlyphBounds);
    }

    (UpdateRingFrame frame, Color color) RingAt(double now)
    {
        Color target = StateColor(state);
        if (Busy(state))
        {
            // With animations disabled, display a fixed progress arc.
            if (!CanAnimate) return (new UpdateRingFrame(-90, 112), target);
            double elapsed = Math.Max(0, now - spinStarted);
            return (UpdateRingMotion.Spin(elapsed),
                Theme.Mix(entryColor, target, MotionMath.Smooth(0, UpdateRingMotion.EntryMs, elapsed)));
        }
        if (settling && CanAnimate)
        {
            double elapsed = Math.Max(0, now - settleStarted);
            return (UpdateRingMotion.Settle(settleFrom, elapsed),
                Theme.Mix(settleColor, target, MotionMath.Smooth(0, UpdateRingMotion.FinishMs, elapsed)));
        }
        return (UpdateRingMotion.Rest, target);
    }

    public void Set(UpdateState value, string title, string message, DateTime? last, int percent = -2)
    {
        if (state != value)
        {
            double now = Now;
            var before = RingAt(now);
            if (Busy(value) && !Busy(state))
            {
                spinStarted = now;
                entryColor = before.color;
                settling = false;
            }
            else if (!Busy(value) && Busy(state))
            {
                // Capture the exact last orbit position and color; do not
                // restart from a preset angle when the network request ends.
                settleFrom = before.frame;
                settleColor = before.color;
                settleStarted = now;
                settling = CanAnimate;
            }
            else if (!Busy(value)) settling = false;
            state = value;
        }
        // Percentage updates and repeat "Checking" messages do not reset the orbit.
        heading = title; detail = message; progress = percent;
        checkedText = last.HasValue ? L.T("Last checked:") + " " + last.Value.ToString("dd/MM/yyyy HH:mm") : L.T("Not checked yet");
        AccessibleDescription = title + ". " + message + ". " + checkedText;
        SyncClock();
        Invalidate();
    }

    static void DrawRing(Graphics g, UpdateRingFrame frame, Color color)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        const float stroke = 2.8f;
        using var pen = new Pen(color, stroke);
        if (frame.Sweep >= 355)
        {
            // At the point where rounded caps meet, paint a true ellipse:
            // no seam, doubled caps, or handoff to a different shape.
            g.DrawEllipse(pen, OrbitBounds);
        }
        else
        {
            using var track = new Pen(Track, stroke);
            g.DrawEllipse(track, OrbitBounds);
            pen.StartCap = pen.EndCap = LineCap.Round;
            g.DrawArc(pen, OrbitBounds, (float)(frame.Center - frame.Sweep / 2), (float)frame.Sweep);
        }
        g.SmoothingMode = old;
    }

    internal void VerifyRing()
    {
        // The settled indicator is a complete uniform ring, not a dot or
        // a nearly closed arc. Probe its four cardinal points offscreen.
        using var image = new Bitmap(GlyphBounds.Width, GlyphBounds.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.Transparent);
            DrawRing(g, UpdateRingMotion.Rest, StateColor(UpdateState.Current));
        }
        foreach (Point p in new[] { new Point(37, 6), new Point(69, 38), new Point(37, 70), new Point(5, 38) })
        {
            Color pixel = image.GetPixel(p.X, p.Y);
            if (pixel.A < 100 || pixel.G <= pixel.R)
                throw new InvalidOperationException("Update ring is not a complete status circle.");
        }
        if (image.GetPixel(37, 38).A != 0)
            throw new InvalidOperationException("Update ring must have a transparent center.");
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, e.ClipRectangle, Theme.Bg);
        if (e.ClipRectangle.IntersectsWith(GlyphBounds))
        {
            var ring = RingAt(Now);
            DrawRing(g, ring.frame, ring.color);
            if (white != null) g.DrawImageUnscaled(white, 13, 14);
        }
        // A frame of the spinner only invalidates the icon's rectangle.
        // Skip text and progress bar drawing on these small repaints.
        if (e.ClipRectangle.Right <= GlyphBounds.Right) return;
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
        if (disposing && !disposingRing)
        {
            disposingRing = true;
            ringClock.Stop(); ringClock.Dispose();
            if (owner != null) owner.Resize -= OwnerResized;
            owner = null;
            white?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class FeatureUpdateCard : Control
{
    static readonly Font Heading = new("Segoe UI", 15f);
    static readonly Font Body = new("Segoe UI", 10f);
    static readonly Color CardSurface = Color.FromArgb(16, 45, 54);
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
        primary.SetBounds(40, 115, 205, 32);
        secondary.SetBounds(255, 115, 162, 32);
        close.SetBounds(700,30,32,32);
        Controls.Add(close);
        close.Click+=(_,_)=>Secondary?.Invoke(FeatureAction.Dismiss);
        Controls.AddRange(new Control[] { primary, secondary });
        primary.Click += (_, _) => { if (Content != null) Install?.Invoke(); };
        secondary.Click += (_, _) => { if (Content != null) Secondary?.Invoke(Content.Page.SecondaryAction); };
        RefreshTheme();
    }

    public bool SetContent(FeaturePackage package)
    {
        if (ReferenceEquals(Content, package) || (package?.Fingerprint!=null && package.Fingerprint==Content?.Fingerprint)) return Content != null;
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
            next = FeatheredArtwork(img, 350, 184);
            artwork = next; next = null;
            Content = package;
            primary.Text = L.T(package.Page.PrimaryLabel);
            secondary.Text = L.T(package.Page.SecondaryLabel);
            BuildFrame();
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

    readonly RevealButton close=new(){Text="×",Font=new Font("Segoe UI",16),TabStop=true,AccessibleName=L.T("Close"),
        BaseColor=Color.FromArgb(23,48,55),HoverColor=Color.FromArgb(49,85,93)};
    Bitmap cached;
    IntPtr gpu;
    bool active,opening,waiting;
    double amount;
    public Action<double> Progress;
    public Action Appeared;
    public bool Moving=>active;
    void Buttons(bool enabled)
    {
        primary.Visible=secondary.Visible=close.Visible=enabled;
    }
    public void Present(bool show,bool animate)
    {
        if(active && show==opening)return;
        if(!active && ((show&&amount==1)||(!show&&amount==0))){Progress?.Invoke(amount);return;}
        StopAnimation();
        opening=show;
        if(show){Height=184;Visible=true;}
        waiting=show && animate && Hardware.Motion && !Program.SmokeTest && !Visible;
        if(waiting){Progress?.Invoke(1);return;}
        if(!animate||!Hardware.Motion||Program.SmokeTest||!Visible||cached==null){End();return;}
        Buttons(false);
        gpu=VisualLayer.Open(this,1,cached);
        if(gpu==IntPtr.Zero){End();return;}
        active=true;
        double from=amount;
        Anim.Run(this,400,t=>{
            if(!active || IsDisposed)return;
            amount=from+((opening?1:0)-from)*(1-Math.Pow(1-t,3));
            if(t>=1||VisualLayer.StepBanner(gpu,(float)amount,(float)Math.Max(1,184*amount))==0){End();return;}
            Progress?.Invoke(amount);
        },linear:true);
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(!Visible&&active)End();
        else if(Visible&&waiting&&IsHandleCreated)
            BeginInvoke(new Action(()=>{if(!IsDisposed&&Visible&&waiting){waiting=false;Present(true,true);}}));
    }
    void End()
    {
        StopAnimation();amount=opening?1:0;waiting=false;
        Buttons(opening);
        Visible=opening;
        Progress?.Invoke(amount);
        if(opening)Appeared?.Invoke();
        Invalidate();
    }
    public void StopAnimation(){active=false;Anim.Cancel(this);VisualLayer.Close(ref gpu);}
    void BuildFrame()
    {
        cached?.Dispose();
        cached=new Bitmap(758,184,PixelFormat.Format32bppPArgb);
        using(var g=Graphics.FromImage(cached))
        {
            g.Clear(CardSurface);
            g.DrawImageUnscaled(artwork,758-artwork.Width,0);
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            if(Content.Page.Html!=null)
            {
                using var stream=new MemoryStream(Content.Page.Html,false);
                using var image=Image.FromStream(stream);
                g.DrawImageUnscaled(image,40,26);
            }
            else
            {
                using var fmt=new StringFormat{Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
                g.DrawString(L.T(Content.Page.Title),Heading,Brushes.White,new RectangleF(39,28,565,36),fmt);
                fmt.FormatFlags=StringFormatFlags.LineLimit;
                using var detail=new SolidBrush(Color.FromArgb(232,244,245));
                g.DrawString(L.T(Content.Page.Description),Body,detail,new RectangleF(40,65,438,48),fmt);
            }
            foreach(var btn in new[]{primary,secondary,close})
            {
                using var back=new SolidBrush(btn.BaseColor);
                g.FillRectangle(back,btn.Bounds);
                using var centered=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                    Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap};
                g.DrawString(btn.Text,btn.Font,Brushes.White,btn.Bounds,centered);
            }
        }
        // Premultiplied edge ramp keeps the backdrop visible on both sides.
        var b=cached.LockBits(new Rectangle(0,0,758,184),ImageLockMode.ReadWrite,PixelFormat.Format32bppPArgb);
        try{
            var row=new byte[758*4];
            for(int y=0;y<184;y++){
                double k=MotionMath.Smooth(0,30,y)*MotionMath.Smooth(0,35,183-y);
                if(k==1)continue;
                var dst=IntPtr.Add(b.Scan0,y*b.Stride);
                Marshal.Copy(dst,row,0,row.Length);
                for(int x=0;x<row.Length;x++)row[x]=(byte)Math.Round(row[x]*k);
                Marshal.Copy(row,0,dst,row.Length);
            }
        }finally{cached.UnlockBits(b);}
    }
    public void SetBusy(bool busy){primary.Enabled=secondary.Enabled=close.Enabled=!busy;}
    public void RefreshTheme()
    {
        primary.BaseColor=Theme.Mix(Color.FromArgb(25,48,53),Theme.Accent,.7);
        if(Content!=null)BuildFrame();
        primary.Invalidate();Invalidate();
    }
    public void Clear()
    {
        StopAnimation();amount=0;waiting=opening=false;Visible=false;Content=null;
        cached?.Dispose();cached=null;artwork?.Dispose();artwork=null;
        AccessibleDescription="";Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Theme.FillBg(e.Graphics,ClientRectangle,Theme.Bg);
        if(!active&&cached!=null)e.Graphics.DrawImageUnscaled(cached,0,0);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){StopAnimation();cached?.Dispose();artwork?.Dispose();close.Font.Dispose();}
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
