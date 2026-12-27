using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ScreenRecorderLib;

static class Program
{
    internal static bool SmokeTest { get; private set; }
    internal static bool WindowShown;
    internal static bool SuppressAutoUpdate;
    static bool failed;
    const string UpdateSignal=@"Local\FluxCM.ScreenRec.ShowUpdates";
    static bool NotifyRunningInstance()
    {
        try
        {
            if(!EventWaitHandle.TryOpenExisting(UpdateSignal,out var signal))return false;
            using(signal)return signal.Set();
        }
        catch{return false;}
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int MessageBoxW(IntPtr owner, string text, string title, uint flags);

    [STAThread]
    static int Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--banner-worker")return HtmlFeature.Worker();
        if(args.Contains("--updates") && NotifyRunningInstance())return 0;
        SmokeTest = args.Contains("--smoke-test");
        SuppressAutoUpdate = args.Contains("--skip-auto-update");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) Report("Unhandled error", ex);
        };
        try
        {
            RunUI();
            return SmokeTest && (failed || !WindowShown) ? 1 : 0;
        }
        catch (Exception ex)
        {
            Report("ScreenRec could not start", ex);
            return 1;
        }
    }

    // Keep type loading and JIT of the WinForms code inside Main's try block.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RunUI()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            Report("ScreenRec window error", e.Exception);
            if (SmokeTest) Application.ExitThread();
        };
        ApplicationConfiguration.Initialize();
        L.Use(SmokeTest ? "en" : L.SavedOrSystem());
        using var form = new MainForm();
        EventWaitHandle signal=null;
        RegisteredWaitHandle listener=null;
        if(!SmokeTest)
        {
            try{
                signal=new EventWaitHandle(false,EventResetMode.AutoReset,UpdateSignal,out bool owner);
                if(owner)form.Shown+=(_,_)=>listener=ThreadPool.RegisterWaitForSingleObject(signal,(_,_)=>{
                    try{form.BeginInvoke(new Action(form.OpenUpdateTab));}catch(InvalidOperationException){}
                },null,Timeout.Infinite,false);
            }catch{signal?.Dispose();signal=null;}
        }
        try{Application.Run(form);}
        finally{listener?.Unregister(null);signal?.Dispose();}
    }

    internal static void Report(string stage, Exception ex)
    {
        failed = true;
        string log = null;
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, SmokeTest ? "smoke-test.log" : "error.log");
            File.AppendAllText(file, $"{DateTimeOffset.Now:O} | ScreenRec {typeof(Program).Assembly.GetName().Version} | {stage}\r\n" +
                $"{RuntimeInformation.OSDescription} | {RuntimeInformation.ProcessArchitecture} | {RuntimeInformation.FrameworkDescription}\r\n{ex}\r\n\r\n");
            log = file;
        }
        catch { /* A read-only profile must not suppress the error dialog. */ }
        if (SmokeTest) return;

        string detail = ex.GetBaseException().Message;
        string message = stage + "\n\n" + detail;
        if (log != null) message += "\n\nDetails saved to\n" + log;
        try { MessageBoxW(IntPtr.Zero, message, "ScreenRec", 0x10); }
        catch { /* WinForms itself may have failed to initialize. */ }
    }

    internal static void CheckCaptureFiles()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "ScreenRecorderLib.dll")))
            throw new FileNotFoundException("ScreenRecorderLib.dll is missing. Reinstall ScreenRec from the complete installer.");
        foreach (var file in new[] { "msvcp140.dll", "concrt140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, file)) &&
                !File.Exists(Path.Combine(Environment.SystemDirectory, file)))
                throw new DllNotFoundException(file + " is missing. Install or repair Microsoft Visual C++ v14 Redistributable (x64).");
        }
        foreach (var file in new[] { "mf.dll", "mfplat.dll", "mfreadwrite.dll" })
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, file)))
                throw new DllNotFoundException(file + " is missing. Media Foundation is required. On Windows N, install Media Feature Pack under Optional features.");
        }
    }
}

// ================================ Theme ================================
static class Theme
{
    public static bool BgFollow;
    public static int Opacity = 70;   // % colour layer over the blur
    public static Color Bg => BgFollow && !BlurOn ? Mix(Color.Black, Accent, Opacity / 250.0) : Color.Black;
    public static readonly Color Frame   = Color.FromArgb(64, 64, 64);
    public static Color Accent = Color.FromArgb(222, 38, 72);
    public static bool BlurOn;
    public static bool MicaActive;
    // Non-null only during synchronous offscreen page capture.
    internal static Color? SnapshotMatte;

    public static Color Shade(Color c, double f) =>
        Color.FromArgb(c.A, (int)(c.R * f), (int)(c.G * f), (int)(c.B * f));

    public static Color Mix(Color a, Color b, double t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    // Dark tint used behind the blur: black with a hint of the accent colour
    public static Color BlurTint() => BgFollow ? Shade(Accent, 0.35) : Color.Black;

    // Fill a background. With blur ON the "black" background must stay transparent (alpha 0)
    // so the blurred desktop shows through; any other colour is painted normally.
    public static void FillBg(Graphics g, Rectangle r, Color c)
    {
        if (c.ToArgb() == Color.Black.ToArgb()) c = Bg;
        if (BlurOn && c.ToArgb() == Bg.ToArgb())
        {
            if (SnapshotMatte is Color matte)
            {
                using var brush = new SolidBrush(matte);
                g.FillRectangle(brush, r);
                return;
            }
            var old = g.CompositingMode;
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            using var clear = new SolidBrush(MicaActive && BgFollow ? Color.FromArgb(Opacity, Shade(Accent,.46)) : Color.FromArgb(0,0,0,0));
            g.FillRectangle(clear, r);
            g.CompositingMode = old;
        }
        else
        {
            using var b = new SolidBrush(c);
            g.FillRectangle(b, r);
        }
    }
    public static readonly Color Field   = Color.FromArgb(32, 32, 32);
    public static readonly Color Button  = Color.FromArgb(51, 51, 51);
    public static readonly Color SubText = Color.FromArgb(175, 175, 175);
}

// Double-buffered panel (no flicker)
sealed class Surface : Panel
{
    public Surface()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (Theme.SnapshotMatte.HasValue || Theme.MicaActive)
            Theme.FillBg(e.Graphics, e.ClipRectangle, Theme.Bg);
        else base.OnPaintBackground(e);
    }
}

// ======================= Animation clock (Windows 10 easing) =======================
static class Anim
{
    sealed class Job
    {
        public object Key;
        public Stopwatch Watch = Stopwatch.StartNew();
        public int Delay, Duration;
        public bool Linear;
        public Action<double> Step;
    }

    static readonly List<Job> jobs = new();
    static System.Windows.Forms.Timer timer;
    static bool highResolution;
    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint period);

    static void StopIfIdle()
    {
        if (jobs.Count != 0) return;
        timer?.Stop();
        if (highResolution) { timeEndPeriod(1); highResolution = false; }
    }

    public static void Cancel(object key)
    {
        jobs.RemoveAll(j => j.Key.Equals(key));
        StopIfIdle();
    }

    // step receives 0..1 (decelerate curve). A new job with the same key replaces the old one.
    public static void Run(object key, int durationMs, Action<double> step, int delayMs = 0, bool linear = false)
    {
        jobs.RemoveAll(j => j.Key.Equals(key));
        if (!Hardware.Motion) { step(1); return; }
        step(0);
        jobs.Add(new Job { Key = key, Duration = durationMs, Delay = delayMs, Step = step, Linear = linear });
        if (timer == null)
        {
            timer = new System.Windows.Forms.Timer { Interval = 15 };
            timer.Tick += (_, _) => Tick();
        }
        if (!timer.Enabled)
        {
            highResolution = timeBeginPeriod(1) == 0;
            timer.Start();
        }
    }

    static void Tick()
    {
        foreach (var j in jobs.ToArray())
        {
            if (!jobs.Contains(j)) continue;
            double t = (j.Watch.Elapsed.TotalMilliseconds - j.Delay) / (double)j.Duration;
            if (t < 0) continue;
            if (t >= 1) { jobs.Remove(j); j.Step(1); }
            else j.Step(j.Linear ? t : 1 - Math.Pow(1 - t, 4));
        }
        StopIfIdle();
    }
}

// ===================== Big tile (like Windows Settings) =====================
sealed class Tile : Control
{
    static readonly Font IconFont  = new("Segoe MDL2 Assets", 26f);
    static readonly Font TitleFont = new("Segoe UI", 13f);
    static readonly Font SubFont   = new("Segoe UI", 10f);

    string glyph = "", title = "", subtitle = "";
    const int Radius = 140;
    bool filled;
    double hover, press;   // animated 0..1
    Point pressPoint;
    long pressStarted;
    int pulseFrame = -1;
    Bitmap contentCache;
    MotionLayer motionLayer;
    bool layerFailed, motionQueued, restoringLayer;
    (string glyph, string title, string sub, Size size, Color icon, Color label, Color subtitle) contentKey;

    public string Glyph    { get => glyph;    set { glyph = value;    Invalidate(); } }
    public string Title    { get => title;    set { title = value;    Invalidate(); } }
    public string Subtitle { get => subtitle; set { if (subtitle != value) { subtitle = value; Invalidate(); } } }
    public bool Filled     { get => filled;   set { filled = value;   Invalidate(); } }

    public Tile()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Reveal.Register(this, Radius, shareWhenHovered: true);
    }

    void StartHover()
    {
        Anim.Run((this, "hover"), 200, t =>
        {
            int alpha = filled ? 55 : 36;
            int previous = (int)Math.Round(hover * alpha);
            hover = t;
            if ((int)Math.Round(hover * alpha) != previous) InvalidateMotion();
        });
    }

    void EndHover()
    {
        // Only the inside of the hovered tile uses this animation.
        Anim.Cancel((this, "hover"));
        hover = 0;
    }

    void AnimatePress(double to, int ms)
    {
        double from = press;
        Anim.Run((this, "press"), ms, t =>
        {
            double next = from + (to - from) * t;
            if (Math.Abs(next - press) < .015 && t < 1) return;
            press = next;
            InvalidateMotion();
        });
    }

    void SetPulseFrame(int next)
    {
        if (pulseFrame == next) return;
        var before = TilePulse.Bounds(pressPoint, Height, pulseFrame);
        pulseFrame = next;
        var after = TilePulse.Bounds(pressPoint, Height, pulseFrame);
        var dirty = before.IsEmpty ? after : after.IsEmpty ? before : Rectangle.Union(before, after);
        dirty.Intersect(ClientRectangle);
        InvalidateMotion(dirty);
    }

    void BeginPress(Point p)
    {
        if (!Hardware.Motion) return;
        SetPulseFrame(-1);
        pressPoint = p;
        pressStarted = Environment.TickCount64;
        Anim.Cancel((this, "release"));
        press = Math.Max(press, .20); // even a fast click has a visible initial response
        InvalidateMotion();
        AnimatePress(1, MotionMath.PressMs);
        Anim.Run((this, "pulse"), MotionMath.PulseMs, t =>
        {
            SetPulseFrame(t >= 1 ? -1 : Math.Min(MotionMath.PulseFrames - 2,
                (int)(t * (MotionMath.PulseFrames - 1))));
        }, linear: true);
    }

    void ReleasePress()
    {
        if (press <= 0) return;
        int wait = (int)Math.Max(0, MotionMath.PressMs - (Environment.TickCount64 - pressStarted));
        if (wait == 0) { Anim.Cancel((this, "release")); AnimatePress(0, MotionMath.ReleaseMs); }
        else Anim.Run((this, "release"), 1, t =>
        {
            if (t >= 1) AnimatePress(0, MotionMath.ReleaseMs);
        }, delayMs: wait, linear: true);
    }

    void ResetPress(bool restore = true)
    {
        Anim.Cancel((this, "release"));
        Anim.Cancel((this, "press"));
        Anim.Cancel((this, "pulse"));
        press = 0;
        pulseFrame = -1;
        if (restore) RestoreLiveLayer(); else motionLayer?.Hide();
    }

    internal void CancelMotion(bool restore = true)
    {
        // Moving an idle window must not invalidate all four tiles.
        if (press <= 0 && pulseFrame < 0 && motionLayer?.Shown != true) return;
        ResetPress(restore);
        if (restore) Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { StartHover(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { EndHover(); if (press > 0 && !Capture) ReleasePress(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (Enabled && e.Button == MouseButtons.Left) BeginPress(e.Location); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { if (e.Button == MouseButtons.Left) ReleasePress(); base.OnMouseUp(e); }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture && press > 0) ReleasePress(); base.OnMouseCaptureChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { if (!Enabled) ResetPress(); Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnVisibleChanged(EventArgs e)
    {
        if (!Visible)
        {
            EndHover();
            ResetPress(false);
        }
        base.OnVisibleChanged(e);
    }

    void PaintContents(Graphics g, Color iconCol, Color titleCol, Color subCol)
    {
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.Top;
        int x = 20, y = 22;
        TextRenderer.DrawText(g, glyph, IconFont, new Rectangle(x, y, 60, 56), iconCol, F);
        TextRenderer.DrawText(g, title, TitleFont, new Rectangle(x + 70, y, Width - 104, 30), titleCol,
            F | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, subtitle, SubFont, new Rectangle(x + 70, y + 32, Width - 104, Height - 64), subCol,
            F | TextFormatFlags.WordBreak);
    }

    Bitmap ContentLayer(Color iconCol, Color titleCol, Color subCol)
    {
        var key = (glyph, title, subtitle, Size, iconCol, titleCol, subCol);
        if (contentCache != null && contentKey == key) return contentCache;
        contentCache?.Dispose(); contentCache = null;
        contentCache = TilePulse.ContentTexture(Size,
            g => PaintContents(g, Color.White, Color.White, Color.White), iconCol, titleCol, subCol);
        contentKey = key;
        return contentCache;
    }

    bool MotionActive => Enabled && (pulseFrame >= 0 || press > .015);

    void InvalidateMotion(Rectangle? dirty = null)
    {
        if (!Theme.BlurOn || motionLayer?.Shown != true || layerFailed)
        {
            if (dirty.HasValue) { if (!dirty.Value.IsEmpty) Invalidate(dirty.Value); }
            else Invalidate();
        }
        QueueMotionFrame();
    }

    void RestoreLiveLayer()
    {
        if (motionLayer?.Shown != true) return;
        if (Visible && IsHandleCreated && !IsDisposed)
        {
            restoringLayer = true;
            try { MotionHandoff.PaintNow(this); }
            finally { restoringLayer = false; }
        }
        motionLayer.Hide();
    }

    void QueueMotionFrame()
    {
        if (Theme.SnapshotMatte.HasValue || (!Theme.BlurOn && motionLayer?.Shown != true) ||
            (!MotionActive && motionLayer?.Shown != true) || layerFailed || !Visible || !IsHandleCreated || IsDisposed || motionQueued) return;
        motionQueued = true;
        BeginInvoke(new Action(() =>
        {
            try
            {
                if (IsDisposed || !Visible) return;
                if (!MotionActive || !Theme.BlurOn)
                {
                    RestoreLiveLayer();
                    return;
                }
                motionLayer ??= new MotionLayer();
                bool alreadyShown = motionLayer.Shown;
                if (motionLayer.Present(FindForm(), PointToScreen(Point.Empty), Size, g => PaintTile(g, true)))
                {
                    if (!alreadyShown) MotionHandoff.PaintNow(this);
                }
                else { layerFailed = true; Invalidate(); }
            }
            finally { motionQueued = false; }
        }));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (restoringLayer) { PaintTile(e.Graphics, false); return; }
        if (Theme.BlurOn && !Theme.SnapshotMatte.HasValue && MotionActive && !layerFailed && Visible)
        {
            QueueMotionFrame();
            if (motionLayer?.Shown == true)
            {
                Theme.FillBg(e.Graphics, ClientRectangle, filled ? Theme.Shade(Theme.Accent, .76) : Theme.Bg);
                return;
            }
            PaintTile(e.Graphics, false);
            return;
        }
        if (motionLayer?.Shown == true) QueueMotionFrame();
        PaintTile(e.Graphics, !(Theme.BlurOn && layerFailed && !Theme.SnapshotMatte.HasValue));
    }

    void PaintTile(Graphics g, bool animate)
    {
        bool on = Enabled;
        var face = ClientRectangle;
        Color back = filled ? Theme.Shade(Theme.Accent, 0.76) : Theme.Bg;
        Theme.FillBg(g, face, back);

        if (on && Reveal.Center(this) is Point p && ClientRectangle.Contains(p) && hover > 0.02)
            Reveal.FillGlow(g, p, Radius, filled ? 55 : 36, hover);

        // Press pulse is separate from hover and stays anchored at mouse-down.
        if (on && animate && pulseFrame >= 0) TilePulse.Draw(g, pressPoint, Height, pulseFrame);

        // The edge never shrinks or tilts, even while the content is pressed.
        if (on && Reveal.Center(this) is Point borderPoint)
        {
            bool inside = ClientRectangle.Contains(borderPoint);
            int alpha = inside ? (filled ? 170 : 200) : 125;
            Reveal.BorderGlow(g, face, borderPoint, Radius, alpha, inside ? 2 : 1);
        }

        Color iconCol = !on ? Color.FromArgb(90, 90, 90) : (filled ? Color.White : Theme.Accent);
        Color titleCol = !on ? Color.FromArgb(110, 110, 110) : Color.White;
        Color subCol = !on ? Color.FromArgb(90, 90, 90) : (filled ? Color.FromArgb(245, 215, 220) : Theme.SubText);

        if (!animate || Width <= 0 || Height <= 0 ||
            (press <= .015 && pulseFrame < 0 && !Theme.SnapshotMatte.HasValue))
            PaintContents(g, iconCol, titleCol, subCol);
        else if (press <= .015)
            g.DrawImageUnscaled(ContentLayer(iconCol, titleCol, subCol), 0, 0);
        else
        {
            // Cached glyph + labels only; an inexpensive three-point projection
            // approximates the approved small 3-D tilt without moving child HWNDs.
            var bitmap = ContentLayer(iconCol, titleCol, subCol);
            var points = new[]
            {
                MotionMath.Project(0, 0, Size, pressPoint, press),
                MotionMath.Project(Width, 0, Size, pressPoint, press),
                MotionMath.Project(0, Height, Size, pressPoint, press)
            };
            var previous = g.InterpolationMode;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.DrawImage(bitmap, points);
            g.InterpolationMode = previous;
        }
    }

    internal void VerifyMotionFrame()
    {
        try
        {
            pressPoint = new Point(Width / 4, Height / 4);
            press = .8; pulseFrame = MotionMath.PulseFrames / 3;
            using var frame = new Bitmap(Width, Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(frame)) PaintTile(g, true);
            if (Theme.BlurOn && !filled)
            {
                if (frame.GetPixel(Width - 1, Height - 1).A > 8 ||
                    frame.GetPixel(pressPoint.X, pressPoint.Y).A == 0)
                    throw new InvalidOperationException("Tile ripple lost its alpha coverage.");
            }
        }
        finally { ResetPress(); Invalidate(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            EndHover(); ResetPress(false);
            motionLayer?.Dispose(); motionLayer = null;
            contentCache?.Dispose(); contentCache = null;
        }
        base.Dispose(disposing);
    }

}

// ============ Flat button with Reveal light (also used for caption buttons) ============
sealed class RevealButton : Control
{
    const int Radius = 90;
    bool hot, pressed;
    public Color BaseColor = Theme.Bg;
    public Color? HoverColor;   // solid hover colour (red for the Close button)
    public Color? PressColor;
    public bool Bordered;

    public RevealButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        SetStyle(ControlStyles.StandardDoubleClick,false);
        Reveal.Register(this, Radius);
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnMouseEnter(EventArgs e) { hot = true;  Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (TabStop && Enabled && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space))
        {
            e.SuppressKeyPress = true;
            OnClick(EventArgs.Empty);
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool on = Enabled;

        Color back = BaseColor;
        if (pressed && on)
            back = PressColor ?? Color.FromArgb(Math.Min(255, BaseColor.R + 45), Math.Min(255, BaseColor.G + 45), Math.Min(255, BaseColor.B + 45));
        else if (hot && on && HoverColor.HasValue)
            back = HoverColor.Value;
        Theme.FillBg(g, ClientRectangle, back);

        if (Bordered)
        {
            using var pen = new Pen(Color.FromArgb(95, 95, 95));
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        if (on && Reveal.Center(this) is Point p)
        {
            bool inside = ClientRectangle.Contains(p);
            if (inside && !pressed && !HoverColor.HasValue) Reveal.FillGlow(g, p, Radius, 40);
            if (!inside || !HoverColor.HasValue)
                Reveal.BorderGlow(g, ClientRectangle, p, Radius, inside ? 180 : 105, 1);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle,
            on ? Color.White : Color.FromArgb(110, 110, 110),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (TabStop && Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
    }
}

// ======================= Region selection overlay =======================
sealed class RegionForm : Form
{
    public Rectangle Selected;
    Point start;
    Rectangle rect;
    bool drag;

    public RegionForm(Rectangle bounds)
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        Opacity = 0.35;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
        base.OnKeyDown(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        start = e.Location; drag = true; rect = Rectangle.Empty;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!drag) return;
        rect = Rectangle.FromLTRB(
            Math.Min(start.X, e.X), Math.Min(start.Y, e.Y),
            Math.Max(start.X, e.X), Math.Max(start.Y, e.Y));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!drag) return;
        drag = false;
        if (rect.Width < 32 || rect.Height < 32) { rect = Rectangle.Empty; Invalidate(); return; }
        // Even dimensions so the video encoder never complains
        Selected = new Rectangle(rect.X & ~1, rect.Y & ~1, rect.Width & ~1, rect.Height & ~1);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawString(L.T("Drag to select the area to record  •  Esc to cancel"),
            Font, Brushes.White, 20, 20);
        if (rect.IsEmpty) return;
        e.Graphics.FillRectangle(Brushes.White, rect);
        using var pen = new Pen(Color.Red, 2);
        e.Graphics.DrawRectangle(pen, rect);
        e.Graphics.DrawString($"{rect.Width} x {rect.Height}", Font, Brushes.Yellow, rect.X + 4, rect.Y + 4);
    }
}



// ===================== Windows 10 acrylic / blur-behind =====================
static class Blur
{
    public const int Off = 0, Acrylic = 4;

    [StructLayout(LayoutKind.Sequential)]
    struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    struct WcaData { public int Attribute; public IntPtr Data; public UIntPtr SizeOfData; }

    [DllImport("user32.dll")]
    static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WcaData data);

    // Last Acrylic tint per window, so a drag can put it back.
    static readonly System.Collections.Generic.Dictionary<IntPtr, (Color tint, int alpha)> live = new System.Collections.Generic.Dictionary<IntPtr, (Color tint, int alpha)>();

    public static void Suspend(IntPtr hwnd)
    {
        // 2 = plain translucent colour: no blur, so it costs nothing to move.
        if (live.TryGetValue(hwnd, out var a)) Apply(hwnd, 2, a.tint, 240);
    }

    public static void Resume(IntPtr hwnd)
    {
        if (live.TryGetValue(hwnd, out var a)) Apply(hwnd, Acrylic, a.tint, a.alpha);
    }

    // state: Off / Acrylic.  tint is blended on top of the blur, alpha 0-255.
    public static void Set(IntPtr hwnd, int state, Color tint, int alpha)
    {
        if (state == Acrylic) live[hwnd] = (tint, alpha); else live.Remove(hwnd);
        Apply(hwnd, state, tint, alpha);
    }

    static void Apply(IntPtr hwnd, int state, Color tint, int alpha)
    {
        var accent = new AccentPolicy
        {
            AccentState = state,
            AccentFlags = state == Off ? 0 : 2,
            GradientColor = state == Off ? 0 : unchecked((alpha << 24) | (tint.B << 16) | (tint.G << 8) | tint.R),
            AnimationId = 0
        };
        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WcaData { Attribute = 19 /* WCA_ACCENT_POLICY */, Data = ptr, SizeOfData = (UIntPtr)(uint)size };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        catch { /* API not available: window simply stays opaque */ }
        finally { Marshal.FreeHGlobal(ptr); }
    }
}

// ============================ On / Off switch ============================
sealed class ToggleSwitch : Control
{
    bool on, hot;
    double knob;   // 0 = left, 1 = right (animated)
    public event EventHandler CheckedChanged;

    public bool Checked
    {
        get => on;
        set
        {
            if (on == value) return;
            on = value;
            double from = knob, to = on ? 1 : 0;
            Anim.Run((this, "knob"), 200, t => { knob = from + (to - from) * t; Invalidate(); });
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ToggleSwitch()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Size = new Size(110, 28);
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { hot = true;  Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnClick(EventArgs e) { Focus(); Checked = !on; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) Checked = !on;
        base.OnKeyDown(e);
    }

    static System.Drawing.Drawing2D.GraphicsPath Stadium(RectangleF r)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        float d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 90, 180);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 180);
        p.CloseFigure();
        return p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        if (on)
        {
            using var path = Stadium(new RectangleF(2, 4, 40, 20));
            using var b = new SolidBrush(Theme.Accent);
            g.FillPath(b, path);
            g.FillEllipse(Brushes.White, (float)(9 + 16 * knob), 9f, 10f, 10f);
        }
        else
        {
            using var path = Stadium(new RectangleF(3, 5, 38, 18));
            using var pen = new Pen(hot ? Color.White : Color.FromArgb(200, 200, 200), 2);
            g.DrawPath(pen, path);
            g.FillEllipse(Brushes.White, (float)(9 + 16 * knob), 9f, 10f, 10f);
        }

        TextRenderer.DrawText(g, on ? L.T("On") : L.T("Off"), Font, new Rectangle(52, 0, Math.Max(1, Width - 52), Height), Color.White,
            TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

// ============================ Accent colour grid ============================
sealed class SwatchPicker : Control
{
    public static readonly Color[] Palette =
    {
        Color.FromArgb(222, 38, 72),  Color.FromArgb(255, 185, 0),  Color.FromArgb(247, 99, 12),  Color.FromArgb(234, 67, 0),
        Color.FromArgb(232, 17, 35),  Color.FromArgb(227, 0, 140),  Color.FromArgb(191, 0, 119),  Color.FromArgb(136, 23, 152),
        Color.FromArgb(116, 77, 169), Color.FromArgb(0, 120, 215),  Color.FromArgb(0, 99, 177),   Color.FromArgb(0, 153, 188),
        Color.FromArgb(0, 178, 148),  Color.FromArgb(0, 204, 106),  Color.FromArgb(16, 124, 16),  Color.FromArgb(118, 118, 118)
    };
    const int S = 28, G = 8, COLS = 8;
    int hotIdx = -1;
    Color value = Theme.Accent;

    public event EventHandler ValueChanged;
    public Color Value { get => value; set { this.value = value; Invalidate(); } }

    public SwatchPicker()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Size = new Size(COLS * (S + G) - G + 8, 2 * (S + G) - G + 8);
    }

    Rectangle CellRect(int i) => new(4 + (i % COLS) * (S + G), 4 + (i / COLS) * (S + G), S, S);

    int HitTest(Point p)
    {
        for (int i = 0; i < Palette.Length; i++)
            if (CellRect(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int h = HitTest(e.Location);
        if (h != hotIdx) { hotIdx = h; Invalidate(); }
        base.OnMouseMove(e);
    }
    protected override void OnMouseLeave(EventArgs e) { hotIdx = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseClick(MouseEventArgs e)
    {
        int i = HitTest(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0)
        {
            value = Palette[i];
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        for (int i = 0; i < Palette.Length; i++)
        {
            var r = CellRect(i);
            using (var b = new SolidBrush(Palette[i])) g.FillRectangle(b, r);

            bool selected = Palette[i].ToArgb() == value.ToArgb();
            if (selected || i == hotIdx)
            {
                using var pen = new Pen(selected ? Color.White : Color.FromArgb(170, 170, 170), 2);
                g.DrawRectangle(pen, r.X - 3, r.Y - 3, r.Width + 5, r.Height + 5);
            }
        }
    }
}

sealed class OpacitySlider : Control
{
    int value = 70;
    public event Action Changed;
    public int Value { get => value; set { int next=Math.Clamp(value,0,100); if(next==this.value)return; this.value=next; Invalidate(); } }
    public OpacitySlider() { DoubleBuffered = true; Cursor = Cursors.Hand; }
    void Pick(int x)
    {
        int before=value;
        Value=(int)Math.Round((x-4)*100.0/Math.Max(1,Width-58));
        if(before!=value) { Update(); Changed?.Invoke(); }
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if(e.Button==MouseButtons.Left){Capture=true;Pick(e.X);}
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if(Capture && (e.Button&MouseButtons.Left)!=0) Pick(e.X);
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left && Capture) { Capture=false; Pick(e.X); }
        base.OnMouseUp(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        int w = Width - 58, x = 4 + value * w / 100;
        g.FillRectangle(Brushes.Gray, 4, 13, w, 2);
        using var a = new SolidBrush(Theme.Accent);
        g.FillRectangle(a, 4, 13, x - 4, 2);
        g.FillRectangle(a, x - 4, 3, 8, 22);
        TextRenderer.DrawText(g, value + "%", Font, new Point(w + 14, 4), Color.White);
    }
}

// ========================= Pivot header (text tab) =========================
sealed class PivotTab : Control
{
    // This window has a fixed pixel layout; use a shared pixel-size font
    // instead of shrinking each label independently during every repaint.
    static readonly Font[] Fonts = Enumerable.Range(10, 7).Reverse()
        .Select(px => new Font("Segoe UI", px, GraphicsUnit.Pixel)).ToArray();
    const TextFormatFlags MeasureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
    Font tabFont = Fonts[0];
    int underlineWidth;
    bool hot, active;

    static int Measure(string label, Font font) =>
        TextRenderer.MeasureText(label, font, Size.Empty, MeasureFlags).Width;

    internal static (Font font, int[] widths, int gap) Fit(string[] labels, int available)
    {
        foreach (var font in Fonts)
        {
            var widths = labels.Select(t => Measure(t, font) + 4).ToArray();
            int gap = Math.Min(24, (available - widths.Sum()) / Math.Max(1, labels.Length - 1));
            if (gap >= 14) return (font, widths, gap);
        }
        // Defensive fallback for unexpectedly large fallback-script metrics.
        // Never overlap neighbouring hit targets, even on a nonstandard host.
        var smallest = Fonts[^1];
        var measured = labels.Select(t => Measure(t, smallest) + 4).ToArray();
        const int fallbackGap = 8;
        int budget = Math.Max(labels.Length, available - fallbackGap * (labels.Length - 1));
        int total = measured.Sum();
        for (int i = 0; i < measured.Length; i++)
            measured[i] = Math.Max(1, measured[i] * budget / Math.Max(1, total));
        return (smallest, measured, fallbackGap);
    }

    public void SetTabFont(Font font)
    {
        tabFont = font;
        underlineWidth = Measure(Text, font);
        Invalidate();
    }
    public bool Active { get => active; set { active = value; Invalidate(); } }

    public PivotTab()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        TabStop = false;
    }

    protected override void OnTextChanged(EventArgs e) { underlineWidth = Measure(Text, tabFont ?? Fonts[0]); Invalidate(); base.OnTextChanged(e); }
    protected override void OnMouseEnter(EventArgs e) { hot = true;  Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        Color c = active ? Color.White : (hot ? Color.FromArgb(220, 220, 220) : Color.FromArgb(150, 150, 150));
        TextRenderer.DrawText(g, Text, tabFont, new Rectangle(0, 0, Width, Height - 6), c,
            MeasureFlags | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        if (active)
        {
            int w = Math.Min(Width, underlineWidth);
            using var b = new SolidBrush(Theme.Accent);
            g.FillRectangle(b, 0, Height - 3, w, 3);
        }
    }
}

// ====================== Windows 10 style ComboBox ======================
sealed class ComboItems
{
    readonly List<object> list = new();
    readonly RevealCombo owner;
    public ComboItems(RevealCombo owner) { this.owner = owner; }
    public int Count => list.Count;
    public object this[int i] => list[i];
    public void Add(object o) { list.Add(o); owner.Invalidate(); }
    public void AddRange(object[] a) { list.AddRange(a); owner.Invalidate(); }
    public void Clear() { list.Clear(); owner.ItemsCleared(); }
    public List<string> Strings() => list.Select(o => o?.ToString() ?? "").ToList();
}

sealed class RevealCombo : Control
{
    static readonly Font ChevronFont = new("Segoe MDL2 Assets", 8f);
    const int Radius = 90;
    readonly ComboItems items;
    int sel = -1;
    bool hot, open;
    long lastClose;
    DropList pop;

    public ComboItems Items => items;
    public event EventHandler SelectedIndexChanged;

    public RevealCombo()
    {
        Reveal.Register(this, Radius);
        items = new ComboItems(this);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        TabStop = true;
        Height = 32;
    }

    public int SelectedIndex
    {
        get => sel;
        set
        {
            if (value < -1 || value >= items.Count) value = -1;
            if (sel == value) { Invalidate(); return; }
            sel = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public object SelectedItem => sel >= 0 && sel < items.Count ? items[sel] : null;

    internal void ItemsCleared() { sel = -1; Invalidate(); }

    protected override void OnMouseEnter(EventArgs e) { hot = true;  Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        // the click that closed the list (by deactivating it) must not reopen it
        if (Environment.TickCount64 - lastClose < 250) return;
        ShowDropDown();
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (items.Count == 0) return;
        if (e.KeyCode == Keys.Down) SelectedIndex = Math.Clamp(sel + 1, 0, items.Count - 1);
        else if (e.KeyCode == Keys.Up) SelectedIndex = Math.Clamp(sel - 1, 0, items.Count - 1);
        else if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) ShowDropDown();
    }

    void ShowDropDown()
    {
        if (items.Count == 0 || pop != null) return;

        const int itemH = 32;
        var origin = PointToScreen(Point.Empty);
        var wa = Screen.FromControl(this).WorkingArea;
        int maxRows = Math.Max(3, Math.Min(10, (wa.Height - 20) / itemH));
        int rows = Math.Min(items.Count, maxRows);

        int top, y;
        if (items.Count <= maxRows)
        {
            top = 0;
            y = origin.Y - Math.Max(sel, 0) * itemH;   // selected item sits right over the box (Windows 10 behaviour)
        }
        else
        {
            top = Math.Clamp(sel - rows / 2, 0, items.Count - rows);
            y = origin.Y + Height;
        }
        int h = rows * itemH;
        y = Math.Max(wa.Top + 4, Math.Min(y, wa.Bottom - h - 4));

        var list = new DropList(items.Strings(), sel, top, itemH, new Rectangle(origin.X, y, Width, h));
        pop = list;
        open = true;
        Invalidate();
        list.FormClosed += (_, _) =>
        {
            if (pop != list) return;          // may be raised more than once
            int chosen = list.Chosen;
            pop = null;
            open = false;
            lastClose = Environment.TickCount64;
            Invalidate();
            if (chosen >= 0 && IsHandleCreated) BeginInvoke(new Action(() => SelectedIndex = chosen));
        };
        list.Show(FindForm());
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);

        Color border = open ? Theme.Accent
                     : hot ? Color.FromArgb(235, 235, 235)
                     : Color.FromArgb(150, 150, 150);
        using (var pen = new Pen(border, 2))
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);

        if (Enabled && !open && Reveal.Center(this) is Point p)
        {
            bool inside = ClientRectangle.Contains(p);
            Reveal.BorderGlow(g, ClientRectangle, p, Radius, inside ? 110 : 85, inside ? 2 : 1);
        }

        const TextFormatFlags L = TextFormatFlags.NoPadding | TextFormatFlags.Left |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        string text = SelectedItem?.ToString() ?? "";
        TextRenderer.DrawText(g, text, Font, new Rectangle(12, 0, Width - 44, Height),
            Enabled ? Color.White : Color.FromArgb(110, 110, 110), L);
        TextRenderer.DrawText(g, "\uE70D", ChevronFont, new Rectangle(Width - 32, 0, 20, Height),
            Color.White, TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

        if (Focused && !open)
        {
            using var dot = new Pen(Color.FromArgb(90, 255, 255, 255)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            g.DrawRectangle(dot, 4, 4, Width - 9, Height - 9);
        }
    }
}

// The pop-up list: dark panel, accent-coloured selected row, light on hover
sealed class DropList : Form
{
    static readonly Font ItemFont = new("Segoe UI", 10f);
    readonly List<string> items;
    readonly int selected, itemH;
    int top, hover = -1;
    Point lastPt;
    public int Chosen = -1;

    public DropList(List<string> items, int selected, int topIndex, int itemH, Rectangle bounds)
    {
        this.items = items; this.selected = selected; this.top = topIndex; this.itemH = itemH;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        BackColor = Theme.BlurOn ? Color.Black : Color.FromArgb(38, 38, 38);
        DoubleBuffered = true;
        KeyPreview = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x20000;   // CS_DROPSHADOW
            cp.ExStyle |= 0x80;         // WS_EX_TOOLWINDOW (not in Alt-Tab)
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (Theme.BlurOn) Blur.Set(Handle, Blur.Acrylic, Theme.BlurTint(), Theme.Opacity * 255 / 100);
    }

    int Rows => ClientSize.Height / itemH;

    bool closing;
    void CloseOnce()
    {
        if (closing || IsDisposed) return;
        closing = true;
        Close();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!closing && IsHandleCreated) BeginInvoke(new Action(CloseOnce));
    }

    // Windows 10 drop-down animation: the list unfolds from the selected row
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        int h = Height;
        int rowTop = Math.Clamp((Math.Max(selected, 0) - top) * itemH, 0, Math.Max(0, h - itemH));
        Anim.Run((this, "open"), 230, t =>
        {
            if (IsDisposed) return;
            if (t >= 1) { Region = null; return; }
            int y0 = (int)(rowTop * (1 - t));
            int y1 = (int)(rowTop + itemH + (h - rowTop - itemH) * t);
            Region = new Region(new Rectangle(0, y0, Width, y1 - y0));
        });
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int previous = hover;
        lastPt = e.Location;
        int i = top + e.Y / itemH;
        hover = (e.Y >= 0 && i < items.Count) ? i : -1;
        if (previous != hover && previous >= top) Invalidate(new Rectangle(0, (previous - top) * itemH, Width, itemH));
        if (hover >= top) Invalidate(new Rectangle(0, (hover - top) * itemH, Width, itemH));
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && hover >= 0) { Chosen = hover; CloseOnce(); }
        base.OnMouseClick(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (items.Count > Rows)
        {
            top = Math.Clamp(top - Math.Sign(e.Delta), 0, items.Count - Rows);
            Invalidate();
        }
        base.OnMouseWheel(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) CloseOnce();
        else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
        {
            int cur = hover < 0 ? selected : hover;
            hover = Math.Clamp(cur + (e.KeyCode == Keys.Down ? 1 : -1), 0, items.Count - 1);
            if (hover < top) top = hover;
            if (hover >= top + Rows) top = hover - Rows + 1;
            Invalidate();
        }
        else if (e.KeyCode == Keys.Enter && hover >= 0) { Chosen = hover; CloseOnce(); }
        base.OnKeyDown(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        for (int r = 0; r < Rows; r++)
        {
            int i = top + r;
            if (i >= items.Count) break;
            var rc = new Rectangle(0, r * itemH, Width, itemH);
            if (!e.ClipRectangle.IntersectsWith(rc)) continue;

            Color? bg = null;
            if (i == selected) bg = i == hover ? Theme.Shade(Theme.Accent, 0.58) : Theme.Shade(Theme.Accent, 0.42);
            else if (i == hover) bg = Color.FromArgb(72, 72, 72);
            if (bg.HasValue) { using var b = new SolidBrush(bg.Value); g.FillRectangle(b, rc); }

            if (i == hover)   // Reveal light inside the hovered row
            {
                var saved = g.Save();
                g.IntersectClip(rc);
                Reveal.FillGlow(g, lastPt, 110, 38);
                g.Restore(saved);
            }

            if (i == hover) Reveal.BorderGlow(g, rc, lastPt, 80, 170, 1);
            TextRenderer.DrawText(g, items[i], ItemFont, new Rectangle(12, rc.Y, Width - 28, itemH), Color.White,
                TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }

        if (items.Count > Rows)   // thin scroll indicator
        {
            int trackH = Height - 8;
            int thumbH = Math.Max(20, trackH * Rows / items.Count);
            int thumbY = 4 + (trackH - thumbH) * top / Math.Max(1, items.Count - Rows);
            using var b = new SolidBrush(Color.FromArgb(130, 130, 130));
            g.FillRectangle(b, Width - 4, thumbY, 2, thumbH);
        }
    }
}

// Read-only box with the same 2px Windows 10 border (used for the save folder)
sealed class FieldBox : Control
{
    public FieldBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        Height = 32;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        using (var pen = new Pen(Color.FromArgb(110, 110, 110), 2))
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(12, 0, Width - 24, Height), Color.White,
            TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
    }
}

// ================================ Main form ================================
sealed partial class MainForm : Form
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    const int WM_HOTKEY = 0x0312;
    const int WM_ENTERSIZEMOVE = 0x0231;
    const int WM_EXITSIZEMOVE = 0x0232;
    const int HOTKEY_ID = 1;
    const uint VK_F9 = 0x78;

    // window geometry: 1px frame, 32px custom title bar, content below
    const int W = 760, H = 484, TITLE_H = 32;

    // ---- custom title bar ----
    readonly Surface titleBar = new();
    readonly RevealButton btnMin = new()
    {
        Text = "\uE921", Font = new Font("Segoe MDL2 Assets", 9f)
    };
    readonly RevealButton btnClose = new()
    {
        Text = "\uE8BB", Font = new Font("Segoe MDL2 Assets", 9f),
        HoverColor = Color.FromArgb(232, 17, 35), PressColor = Color.FromArgb(241, 112, 122)
    };

    // ---- pages ----
    readonly Surface home = new();
    readonly Surface pageSource = new();
    readonly Surface pageSettings = new();
    readonly PageTransition pageMotion = new();

    // ---- home tiles ----
    readonly Tile tRec = new() { Glyph = "\uE714", Title = L.T("Record screen"), Filled = true };
    readonly Tile tSource = new() { Glyph = "\uE7F4", Title = L.T("Capture source"), Subtitle = L.T("Full screen, region, window") };
    readonly Tile tVideos = new() { Glyph = "\uE8B7", Title = L.T("Recordings"), Subtitle = L.T("View and open your videos") };
    readonly Tile tSettings = new() { Glyph = "\uE713", Title = L.T("Settings"), Subtitle = L.T("Audio, resolution, FPS, codec") };
    readonly Label lblStatus = new() { Text = L.T("Ready"), AutoSize = false, ForeColor = Theme.SubText, BackColor = Color.Transparent };

    // ---- source page ----
    readonly RevealCombo cbSource = new();
    readonly RevealCombo cbWindow = new() { Visible = false };
    readonly RevealButton btnRefresh = new()
    {
        Text = "\uE72C", Font = new Font("Segoe MDL2 Assets", 11f),
        BaseColor = Theme.Button, Visible = false
    };
    readonly RevealButton btnRegion = new()
    {
        Text = L.T("Select region..."), BaseColor = Theme.Button, Visible = false
    };

    // ---- settings page ----
    readonly RevealCombo cbAudio = new();
    readonly RevealCombo cbRes = new();
    readonly RevealCombo cbFps = new();
    readonly RevealCombo cbCodec = new();
    readonly FieldBox txtFolder = new();
    readonly RevealButton btnBrowse = new() { Text = L.T("Browse..."), BaseColor = Theme.Button };
    readonly Label lblFree = new() { AutoSize = false, ForeColor = Theme.SubText, BackColor = Color.Transparent };
    readonly CheckBox chkFixedFps = new() { Text = L.T("Fixed FPS"), AutoSize = true, BackColor = Color.Transparent, ForeColor = Color.White };
    readonly CheckBox chkCursor = new() { Text = L.T("Show mouse cursor"), Checked = true, AutoSize = true };
    readonly CheckBox chkTray   = new() { Text = L.T("Minimize to tray while recording"), Checked = true, AutoSize = true };

    // ---- settings: tabs + personalization ----
    readonly PivotTab tabRec = new() { Text = L.T("Recording"), Active = true };
    readonly PivotTab tabPers = new() { Text = L.T("Personalization") };
    readonly Surface panelRec = new();
    readonly Surface panelPers = new();
    readonly SwatchPicker swatches = new();
    readonly RevealButton btnCustom = new() { Text = L.T("Custom color..."), BaseColor = Theme.Button };
    readonly ToggleSwitch tglBlur = new();
    readonly ToggleSwitch tglBg = new();
    readonly OpacitySlider sldOpacity = new();
    readonly Label lblBlurDesc = new()
    {
        Text = L.T("Keep the Acrylic background while moving the window and recording."),
        ForeColor = Theme.SubText, BackColor = Color.Transparent, Font = new Font("Segoe UI", 9.5f)
    };

    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "ScreenRec" };
    readonly RevealFilter revealFilter = new();

    readonly string settingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec", "settings.txt");

    string outDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScreenRec");
    Rectangle region = Rectangle.Empty;
    // Do not resolve the mixed-mode capture DLL while constructing the form.
    List<(IntPtr Handle, string Title)> windows = new();
    IDisposable rec;
    Action stopCapture;
    Stopwatch sw = new();
    bool recording;

    // Borderless window that still minimizes from the taskbar and has a drop shadow
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x20000 | 0x80000;   // WS_MINIMIZEBOX | WS_SYSMENU
            cp.ClassStyle |= 0x20000;        // CS_DROPSHADOW
            return cp;
        }
    }

    public MainForm()
    {
        Text = "ScreenRec";
        FormBorderStyle = FormBorderStyle.None;      // no system title bar: we draw our own
        BackColor = Theme.Frame;                      // shows as the 1px window frame
        ForeColor = Color.White;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(W, H);
        Font = new Font("Segoe UI", 10f);
        DoubleBuffered = true;

        // the app icon (taskbar + tray)
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        if (Icon != null) tray.Icon = Icon;

        cbSource.Items.AddRange(new object[] { L.T("Full screen"), L.T("Region (drag to select)"), L.T("Window") });
        cbSource.SelectedIndex = 0;
        cbAudio.Items.AddRange(new object[] { L.T("System audio only"), L.T("System audio + Microphone"), L.T("No audio"), L.T("Microphone only") });
        cbAudio.SelectedIndex = 0;
        cbRes.Items.AddRange(new object[] { L.T("Native"), "1080p", "720p", "480p" });
        cbRes.SelectedIndex = 0;
        cbFps.Items.AddRange(new object[] { "24", "30", "60" });
        cbFps.SelectedIndex = 1;
        cbCodec.Items.AddRange(new object[] { L.T("H.264 (best compatibility)"), L.T("HEVC / H.265 (smaller files)") });
        cbCodec.SelectedIndex = 0;

        BuildHome();
        BuildSourcePage();
        BuildSettingsPage();
        BuildTitleBar();
        pageMotion.Completed += FinishPageMotion;
        Controls.Add(pageMotion);
        ShowPage(home);

        Application.AddMessageFilter(revealFilter);
        Activated += (_, _) => Reveal.Refresh();
        Deactivate += (_, _) => { CancelVisualMotion(); Reveal.Clear(); };
        LocationChanged += (_, _) => CancelVisualMotion();

        // ---- events ----
        tRec.Click += (_, _) => Toggle();
        tSource.Click += (_, _) => ShowPage(pageSource);
        tSettings.Click += (_, _) => ShowPage(pageSettings);
        tVideos.Click += (_, _) => OpenRecordings();
        btnBrowse.Click += (_, _) => BrowseFolder();
        btnRegion.Click += (_, _) => PickRegion();
        btnRefresh.Click += (_, _) => RefreshWindows();
        tabRec.Click += (_, _) => ShowSettingsTab(0);
        tabPers.Click += (_, _) => ShowSettingsTab(1);
        swatches.ValueChanged += (_, _) => SetAccent(swatches.Value);
        btnCustom.Click += (_, _) => PickCustomColor();
        tglBlur.CheckedChanged += (_, _) =>
        {
            Theme.BlurOn = Hardware.Accelerated && tglBlur.Checked;
            ApplyTheme(); // update every panel on both OS versions, not only DWM
        };
        btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        btnClose.Click += (_, _) => Close();
        cbSource.SelectedIndexChanged += (_, _) => { UpdateSourceUi(); UpdateSummary(); };
        cbRes.SelectedIndexChanged += (_, _) => UpdateSummary();
        cbFps.SelectedIndexChanged += (_, _) => UpdateSummary();
        chkFixedFps.CheckedChanged += (_, _) => UpdateSummary();
        timer.Tick += (_, _) => UpdateRecordingClock();
        VisibleChanged += (_, _) =>
        {
            if (!Visible) CancelVisualMotion();
            else { TryOpeningMotion(); if(settingsReady) ChangeTint(); }
            SyncRecordingClock();
        };
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) CancelVisualMotion(); SyncRecordingClock(); };

        tray.Visible = false;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add(L.T("Show window"), null, (_, _) => RestoreFromTray());
        menu.Items.Add(L.T("Stop recording"), null, (_, _) => { if (recording) Toggle(); });
        menu.Items.Add(L.T("Pause / Resume"),null,(_,_)=>PauseResume());
        menu.Items.Add(L.T("Screenshot"),null,(_,_)=>_ = Screenshot(false));
        menu.Items.Add(L.T("Statistics"),null,(_,_)=>ShowStats());
        menu.Items.Add(L.T("Exit"), null, (_, _) => Close());
        tray.ContextMenuStrip = menu;

        // On supported Windows 11 builds use Mica by default on fresh installs.
        // Loading a saved "blur=0" still takes precedence.
        if (NativeBackdrop.SupportsMica && Hardware.Accelerated) tglBlur.Checked = true;
        if (!Program.SmokeTest) LoadSettings();
        savedBlur=tglBlur.Checked;
        if (!Hardware.Accelerated) { tglBlur.Checked=false; tglBlur.Enabled=false; }
        InitializeTint();
        settingsReady = true;
        InitializeFeatures();
        ApplyTheme();
        txtFolder.Text = outDir;
        UpdateFreeSpace();
        UpdateSourceUi();
        UpdateSummary();
    }

    // ------------------------------ Layout ------------------------------
    void BuildTitleBar()
    {
        titleBar.SetBounds(1, 1, W - 2, TITLE_H);
        titleBar.BackColor = Theme.Bg;

        var iconFont = new Font("Segoe MDL2 Assets", 10f);
        var titleFont = new Font("Segoe UI", 9f);
        Bitmap logo = null;
        try { if (Icon != null) logo = Icon.ToBitmap(); } catch { }
        titleBar.Paint += (_, e) =>
        {
            if(currentPage==home)return;
            const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            if (logo != null)
            {
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(logo, new Rectangle(10, (TITLE_H - 20) / 2, 20, 20));   // fixed size
            }
            else TextRenderer.DrawText(e.Graphics, "\uE714", iconFont, new Rectangle(12, 0, 22, TITLE_H), Theme.Accent, F);
            TextRenderer.DrawText(e.Graphics, "ScreenRec", titleFont, new Rectangle(38, 0, 300, TITLE_H), Color.White, F);
        };
        var drag = new WindowDrag(this, titleBar);
        titleBar.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                CancelVisualMotion();
                drag.Begin(e.Location);
            }
        };

        btnClose.SetBounds(W - 2 - 46, 0, 46, TITLE_H);
        btnMin.SetBounds(W - 2 - 92, 0, 46, TITLE_H);
        titleBar.Controls.Add(btnMin);
        titleBar.Controls.Add(btnClose);
        Controls.Add(titleBar);
    }

    void PlacePage(Panel p)
    {
        p.SetBounds(1, 1 + TITLE_H, W - 2, H - 2 - TITLE_H);
        p.BackColor = Theme.Bg;
    }

    void BuildHome()
    {
        PlacePage(home);
        home.Controls.Add(new BrandMark { Bounds=new Rectangle(24,0,405,60) });
        tRec.SetBounds(24, 74, 345, 103);
        tSource.SetBounds(389, 74, 345, 103);
        tVideos.SetBounds(24, 195, 345, 103);
        tSettings.SetBounds(389, 195, 345, 103);
        lblStatus.SetBounds(27, 396, 705, 30);
        BuildQuickActions();

        home.Controls.AddRange(new Control[] { tRec, tSource, tVideos, tSettings, lblStatus });
        Controls.Add(home);
    }

    void BuildPage(Panel p, string title)
    {
        PlacePage(p);
        p.Visible = false;

        var back = new RevealButton
        {
            Text = "\uE72B",
            Font = new Font("Segoe MDL2 Assets", 14f),
            Bounds = new Rectangle(20, 18, 44, 40)
        };
        back.Click += (_, _) => ShowPage(home);

        p.Controls.Add(back);
        p.Controls.Add(new Label
        {
            Text = title,
            Font = new Font("Segoe UI Light", 22f),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(72, 14)
        });
        Controls.Add(p);
    }

    int AddRow(Panel p, int y, string label, Control c, int width = 330)
    {
        p.Controls.Add(new Label
        {
            Text = label, Left = 40, Top = y + 4, Width = 168, Height = 32, AutoEllipsis = true,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        c.SetBounds(210, y, width, 32);
        p.Controls.Add(c);
        return y + 46;
    }

    void BuildSourcePage()
    {
        BuildPage(pageSource, L.T("Capture source"));
        int y = 100;
        y = AddRow(pageSource, y, L.T("Record"), cbSource);

        // Window picker and region button share the same row
        pageSource.Controls.Add(new Label
        {
            Text = L.T("Details"), Left = 40, Top = y + 5, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        cbWindow.SetBounds(210, y, 290, 32);
        btnRefresh.SetBounds(506, y, 34, 32);
        btnRegion.SetBounds(210, y, 330, 32);
        pageSource.Controls.AddRange(new Control[] { cbWindow, btnRefresh, btnRegion });
    }

    void BuildSettingsPage()
    {
        BuildPage(pageSettings, L.T("Settings"));

        pageSettings.Controls.AddRange(new Control[] { tabRec, tabPers });

        panelRec.SetBounds(0, 112, W - 2, 336);
        panelPers.SetBounds(0, 112, W - 2, 336);
        panelRec.BackColor = panelPers.BackColor = Theme.Bg;
        pageSettings.Controls.AddRange(new Control[] { panelRec, panelPers });

        // ---------- Recording ----------
        int y = 8;
        y = AddRow(panelRec, y, L.T("Audio"), cbAudio);
        y = AddRow(panelRec, y, L.T("Resolution"), cbRes);
        chkFixedFps.Location = new Point(558, y + 5);
        panelRec.Controls.Add(chkFixedFps);
        y = AddRow(panelRec, y, L.T("Frame rate (FPS)"), cbFps);
        y = AddRow(panelRec, y, L.T("Video codec"), cbCodec);

        panelRec.Controls.Add(new Label
        {
            Text = L.T("Save to"), Left = 40, Top = y + 7, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        txtFolder.SetBounds(210, y, 240, 32);
        btnBrowse.SetBounds(458, y, 82, 32);
        panelRec.Controls.AddRange(new Control[] { txtFolder, btnBrowse });
        y += 38;
        lblFree.SetBounds(210, y, 330, 22);
        panelRec.Controls.Add(lblFree);
        y += 32;

        foreach (var c in new[] { chkCursor, chkTray })
        {
            c.ForeColor = Color.White;
            c.BackColor = Color.Transparent;
            c.Left = 40; c.Top = y;
            panelRec.Controls.Add(c);
            y += 32;
        }

        // ---------- Personalization ----------
        panelPers.Controls.Add(new Label
        {
            Text = L.T("Accent color"), Left = 40, Top = 14, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        swatches.Location = new Point(206, 8);
        btnCustom.SetBounds(210, 90, 160, 32);

        panelPers.Controls.Add(new Label
        {
            Text = NativeBackdrop.SupportsMica ? L.T("Mica background") : L.T("Blur background"), Left = 40, Top = 151, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        tglBlur.Location = new Point(210, 146);
        lblBlurDesc.SetBounds(210, 184, 520, 44);
        panelPers.Controls.AddRange(new Control[] { swatches, btnCustom, tglBlur, lblBlurDesc });
        panelPers.Controls.Add(new Label { Text = L.T("Accent background"), Left = 40, Top = 241, Width = 165, BackColor = Color.Transparent });
        tglBg.Location = new Point(210, 236);
        panelPers.Controls.Add(new Label { Text = L.T("Color opacity"), Left = 40, Top = 285, Width = 165, BackColor = Color.Transparent });
        sldOpacity.SetBounds(210, 280, 260, 28);
        panelPers.Controls.AddRange(new Control[] { tglBg, sldOpacity });
        tglBg.CheckedChanged += (_, _) => { Theme.BgFollow = tglBg.Checked; ApplyTheme(); };
        sldOpacity.Changed += ChangeTint;

        // ---- Software update / About ----
        panelUpd.SetBounds(0, 112, W - 2, 336);
        panelAbout.SetBounds(0, 112, W - 2, 336);
        panelUpd.BackColor = panelAbout.BackColor = Theme.Bg;
        featureCard.SetBounds(0, 0, 758, 184);
        featureCard.Progress=LayoutProgress;
        featureCard.Appeared=()=>RememberBanner(false);
        featureCard.Visible = false;
        statusUpdate.SetBounds(40, 12, 678, 78);
        btnCheck.SetBounds(40, 100, 180, 32);
        btnUpdate.SetBounds(232, 100, 180, 32);
        btnReleaseHistory.SetBounds(424, 100, 146, 32);
        lblAutoTitle.SetBounds(40, 160, 490, 25);
        lblAutoHint.SetBounds(40, 185, 520, 23);
        tglAuto.SetBounds(590, 160, 116, 32);
        panelUpd.Controls.AddRange(new Control[] { featureCard, statusUpdate, btnCheck,
            btnUpdate, btnReleaseHistory, lblAutoTitle, lblAutoHint, tglAuto });

        aboutDisplay.SetBounds(40, 6, 678, 274);
        aboutDisplay.SetIcon(Icon);
        btnProject.SetBounds(40, 287, 166, 32);
        lblCopyright.SetBounds(222, 291, 496, 24);
        panelAbout.Controls.AddRange(new Control[] { aboutDisplay, btnProject, lblCopyright });

        panelLanguage.SetBounds(0, 112, W - 2, 336);
        panelLanguage.BackColor = Theme.Bg;
        var languageHeading = new Label { Text = L.T("Language"), Font = new Font("Segoe UI", 15f),
            ForeColor = Color.White, BackColor = Color.Transparent };
        languageHeading.SetBounds(40, 18, 670, 36);
        lblLanguage.SetBounds(40, 66, 670, 32);
        lblLanguage.Font = new Font("Segoe UI", 12f);
        lblLanguage.Text = L.Name(L.Current) + "  (" + L.Current + ")";
        btnLanguage.SetBounds(40, 118, 250, 36);
        lblLanguageNote.SetBounds(40, 172, 670, 48);
        btnLanguageRestart.SetBounds(40, 232, 250, 36);
        btnLanguage.Click += (_, _) => ChooseLanguage();
        btnLanguageRestart.Click += (_, _) =>
        {
            if (recording || busySaving || updating || countdown!=null) return;
            SaveSettings();
            Application.Restart();
        };
        panelLanguage.Controls.AddRange(new Control[] { languageHeading, lblLanguage, btnLanguage, lblLanguageNote, btnLanguageRestart });
        pageSettings.Controls.AddRange(new Control[] { tabUpd, tabAbout, tabLanguage, panelUpd, panelAbout, panelLanguage });
        LayoutSettingsTabs();
        tabUpd.Click += (_, _) => ShowSettingsTab(2);
        tabAbout.Click += (_, _) => ShowSettingsTab(3);
        tabLanguage.Click += (_, _) => ShowSettingsTab(4);
        btnCheck.Click += async (_, _) => await CheckUpdate(true);
        btnUpdate.Click += async (_, _) => await InstallUpdate();
        btnReleaseHistory.Click += (_, _) => OpenProjectUrl(Updater.ReleasesUrl);
        btnProject.Click += (_, _) => OpenProjectUrl(Updater.RepositoryUrl);
        featureCard.Install += async () => await InstallUpdate();
        featureCard.Secondary += action =>
        {
            if (pending == null) return;
            if (action == FeatureAction.Details) OpenProjectUrl(pending.ReleaseUrl.AbsoluteUri);
            else
            {
                RememberBanner(true);
                LayoutUpdatePanel(false);
                RefreshUpdateControls();
            }
        };
        tglAuto.CheckedChanged += (_, _) => { if (settingsReady && !Program.SmokeTest) SaveSettings(); };
        updTimer.Tick += async (_, _) => await CheckUpdate();
        LayoutUpdatePanel(false);
        RefreshUpdateControls();
        ShowSettingsTab(0);
    }

    void LayoutSettingsTabs()
    {
        var tabs = new[] { tabRec, tabPers, tabUpd, tabAbout, tabLanguage };
        var fit = PivotTab.Fit(tabs.Select(t => t.Text).ToArray(), pageSettings.Width - 80);
        int x = 40;
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].SetTabFont(fit.font);
            tabs[i].SetBounds(x, 68, fit.widths[i], 34);
            x += fit.widths[i] + fit.gap;
        }
    }

    void VerifySettingsTabs()
    {
        // Exercise the actual Windows font/fallback metrics for all 46 locales.
        var keys = new[] { "Recording", "Personalization", "Software update", "About", "Language" };
        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        int available = pageSettings.Width - 80;
        foreach (var language in L.Languages)
        {
            string[] labels = keys.Select(k => L.T(k, language.Code)).ToArray();
            var fit = PivotTab.Fit(labels, available);
            if (fit.widths.Sum() + (labels.Length - 1) * fit.gap > available ||
                labels.Where((label, i) => TextRenderer.MeasureText(label, fit.font, Size.Empty, flags).Width > fit.widths[i]).Any())
                throw new InvalidOperationException("Settings tabs do not fit: " + language.Code);
        }
    }

    readonly PivotTab tabUpd = new() { Text = L.T("Software update") };
    readonly PivotTab tabAbout = new() { Text = L.T("About") };
    readonly PivotTab tabLanguage = new() { Text = L.T("Language") };
    readonly Surface panelLanguage = new();
    readonly Label lblLanguage = new() { Text = "", ForeColor = Color.White, BackColor = Color.Transparent, AutoEllipsis = true };
    readonly Label lblLanguageNote = new() { ForeColor = Theme.SubText, BackColor = Color.Transparent };
    readonly RevealButton btnLanguage = new() { Text = L.T("Choose a language"), BaseColor = Theme.Button, TabStop = true };
    readonly RevealButton btnLanguageRestart = new() { Text = L.T("Restart now"), Bordered = true, TabStop = true, Visible = false };
    readonly Surface panelUpd = new(), panelAbout = new();
    readonly UpdateStatusDisplay statusUpdate = new();
    readonly FeatureUpdateCard featureCard = new();
    readonly AboutDisplay aboutDisplay = new();
    readonly RevealButton btnCheck = new() { Text = L.T("Check for updates"), BaseColor = Theme.Button, TabStop = true };
    readonly RevealButton btnUpdate = new() { Text = L.T("Download and install"), Bordered = true, TabStop = true };
    readonly RevealButton btnReleaseHistory = new() { Text = L.T("Release history"), BaseColor = Theme.Button, TabStop = true };
    readonly RevealButton btnProject = new() { Text = L.T("GitHub project"), BaseColor = Theme.Button, TabStop = true };
    readonly Label lblAutoTitle = new() { Text = L.T("Automatic updates"), BackColor = Color.Transparent, Font = new Font("Segoe UI", 11f) };
    readonly Label lblAutoHint = new() { Text = L.T("Install routine releases when recording is idle."), ForeColor = Theme.SubText, BackColor = Color.Transparent };
    readonly Label lblCopyright = new() { Text = "© 2026 Nguyen Khoi Nguyen (FluxCM)", ForeColor = Theme.SubText, BackColor = Color.Transparent };
    readonly ToggleSwitch tglAuto = new();
    readonly System.Windows.Forms.Timer updTimer = new() { Interval = 30 * 60 * 1000 };
    readonly CancellationTokenSource updateLifetime = new();
    readonly FeatureUpdateService featureUpdates = new();
    UpdateInfo pending;
    string downloaded;

    DateTime? lastUpdateCheck;
    bool checking, updating, featureShown, settingsReady;
    UpdateState updateState;

    void ChooseLanguage()
    {
        if (recording || busySaving || updating || countdown!=null) return;
        using var picker = new LanguagePicker(L.SavedOrSystem(), false);
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        if (!L.Save(picker.SelectedCode))
        {
            MessageBox.Show(this, L.T("Error:") + " language.txt", "ScreenRec", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        lblLanguage.Text = L.Name(picker.SelectedCode) + "  (" + picker.SelectedCode + ")";
        bool changed = picker.SelectedCode != L.Current;
        lblLanguageNote.Text = changed ? L.T("Language saved. Restart ScreenRec to apply it.", picker.SelectedCode) : "";
        btnLanguageRestart.Text = L.T("Restart now", picker.SelectedCode);
        btnLanguageRestart.Visible = changed;
    }

    void OpenProjectUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { MessageBox.Show(this, "Could not open the project website.", "ScreenRec", MessageBoxButtons.OK, MessageBoxIcon.Information); }
    }

    static string BannerState=>Path.Combine(Path.GetDirectoryName(L.FilePath),"banner.txt");
    string LastBanner()
    {
        try{return File.ReadAllText(BannerState);}catch{return "";}
    }
    void RememberBanner(bool dismiss)
    {
        var id=featureCard.Content?.Fingerprint;
        if(id==null||Program.SmokeTest)return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(BannerState));
            File.WriteAllText(BannerState,(dismiss?"closed ":"seen ")+id);
        }catch{}
    }
    void LayoutUpdatePanel(bool feature)
    {
        var id=featureCard.Content?.Fingerprint;
        string last=id==null?"":LastBanner();
        featureShown=feature && featureCard.Content!=null && last!="closed "+id;
        featureCard.Present(featureShown,!featureShown||last!="seen "+id);
        RefreshUpdateControls();
    }
    void LayoutProgress(double value)
    {
        featureCard.Height=Math.Max(1,(int)Math.Round(value*184));
        int V(int start,int end)=>(int)Math.Round(start+(end-start)*value);
        panelUpd.SuspendLayout();
        try
        {
            statusUpdate.SetBounds(40,V(12,200),V(678,470),78);
            btnCheck.SetBounds(V(40,530),V(100,202),V(180,188),V(32,30));
            btnUpdate.SetBounds(232,100,180,32);
            // Stagger the buttons while their horizontal positions converge.
            btnReleaseHistory.SetBounds(V(pending==null?232:424,530),V(100,240)+(int)(28*Math.Sin(Math.PI*value)),V(146,188),V(32,30));
            lblAutoTitle.SetBounds(40,V(160,293),V(490,193),25);
            lblAutoHint.SetBounds(V(40,235),V(185,296),V(520,345),23);
            tglAuto.SetBounds(590,V(160,289),116,32);
            btnUpdate.Visible=value==0 && !featureShown && pending!=null;
            if(value==0||value==1)panelUpd.Invalidate(true);
        }
        finally{panelUpd.ResumeLayout(false);}
    }

    void RefreshUpdateControls()
    {
        bool busy = checking || updating || rec!=null || countdown!=null;
        btnCheck.Enabled = !busy;
        btnCheck.Text = checking ? L.T("Checking...") : L.T("Check for updates");
        btnUpdate.Visible = !featureShown && !featureCard.Moving && pending != null;
        btnUpdate.Enabled = !busy && pending != null;
        featureCard.SetBusy(busy);
    }

    void SetUpdateState(UpdateState state, string title, string detail, int progress = -2)
    {
        updateState = state;
        statusUpdate.Set(state, title, detail, lastUpdateCheck, progress);
    }

    async System.Threading.Tasks.Task CheckUpdate(bool force=false)
    {
        if (checking || updating || rec!=null || countdown!=null || updateLifetime.IsCancellationRequested) return;
        var token = updateLifetime.Token;
        bool auto = false;
        checking = true;
        RefreshUpdateControls();
        SetUpdateState(UpdateState.Checking, L.T("Checking for updates..."), L.T("Installed version:") + " " + Updater.Current + " Re");
        try
        {
            var feedback=force?System.Threading.Tasks.Task.Delay(280,token):System.Threading.Tasks.Task.CompletedTask;
            await System.Threading.Tasks.Task.Yield();
            var info = await Updater.Check(token,force);
            await feedback;
            token.ThrowIfCancellationRequested();
            lastUpdateCheck = Updater.LastSuccessfulCheck ?? DateTime.Now;
            // Reset stale installer/marketing data if the release changed.
            if (pending?.Installer != info?.Installer)
            {
                if (downloaded != null) { try { File.Delete(downloaded); } catch { } }
                downloaded = null;
            }
            pending = info;
            if (info == null)
            {
                featureUpdates.Clear();
                featureCard.Clear();
                LayoutUpdatePanel(false);
                SetUpdateState(UpdateState.Current, L.T("ScreenRec is up to date"), L.T("Installed version:") + " " + Updater.Current + " Re");
            }
            else
            {
                FeaturePackage package = null;
                if (info.IsFeatureRelease)
                {
                    SetUpdateState(UpdateState.Checking, L.T("Preparing update information"), $"ScreenRec {info.Version} Re  •  " + L.T("Update available"));
                    package = await featureUpdates.Load(info, token);
                    token.ThrowIfCancellationRequested();
                }
                else featureUpdates.Clear();
                bool hasCard = featureCard.SetContent(package);
                LayoutUpdatePanel(hasCard);
                SetUpdateState(UpdateState.Available, L.T("Update available"),
                    $"ScreenRec {info.Version} Re  •  " + L.T("Installed version:") + $" {Updater.Current} Re");
                if (!recording) lblStatus.Text = $"ScreenRec {info.Version} Re  •  " + L.T("Update available");
                // A promoted release is optional even if auto-update is enabled.
                auto = tglAuto.Checked && !info.IsFeatureRelease && !Program.SuppressAutoUpdate;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                // A transient check failure must not discard an already verified package.
                string message = ex is UpdateCheckException || ex is InvalidDataException
                    ? ex.Message : L.T("Check your connection or try again later.");
                SetUpdateState(UpdateState.Failed, L.T("Could not check for updates"), message);
            }
        }
        finally
        {
            checking = false;
            if (!token.IsCancellationRequested) RefreshUpdateControls();
        }
        if (auto && rec==null && countdown==null && !token.IsCancellationRequested) await InstallUpdate();
    }

    // Download now; installation still waits for recording and file finalization.
    async System.Threading.Tasks.Task InstallUpdate()
    {
        if (updating || checking || rec!=null || countdown!=null || pending == null || updateLifetime.IsCancellationRequested) return;
        var token = updateLifetime.Token;
        var release = pending;
        updating = true;
        RefreshUpdateControls();
        try
        {
            if (downloaded == null || !File.Exists(downloaded))
            {
                SetUpdateState(UpdateState.Downloading, L.T("Downloading update..."), $"ScreenRec {release.Version} Re", 0);
                var progress = new Progress<int>(percent =>
                {
                    if (!token.IsCancellationRequested && updating && updateState == UpdateState.Downloading)
                        SetUpdateState(UpdateState.Downloading, L.T("Downloading update..."),
                            $"ScreenRec {release.Version} Re" + (percent >= 0 ? $"  •  {percent}%" : ""), percent);
                });
                downloaded = await Updater.Download(release, progress, token);
            }
            token.ThrowIfCancellationRequested();
            if (recording || busySaving)
                SetUpdateState(UpdateState.Waiting, L.T("Update ready"), "Installation will start when the recording has been saved.", 100);
            while (recording || busySaving) await System.Threading.Tasks.Task.Delay(3000, token);
            token.ThrowIfCancellationRequested();
            SetUpdateState(UpdateState.Installing, L.T("Installing update..."), $"ScreenRec {release.Version} Re");
            Process.Start(new ProcessStartInfo(downloaded, "/update") { UseShellExecute = true });
            Close();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch
        {
            if (downloaded != null) { try { File.Delete(downloaded); } catch { } }
            downloaded = null;
            if (!token.IsCancellationRequested)
                SetUpdateState(UpdateState.Failed, L.T("Update could not be installed"), L.T("Check your connection and try again."));
        }
        finally
        {
            updating = false;
            if (!token.IsCancellationRequested) RefreshUpdateControls();
        }
    }

    bool busySaving => rec != null;   // still recording or writing the file

    void ShowSettingsTab(int i)
    {
        if (currentTab == i || i < 0 || i > 4) return;
        var panels = new[] { panelRec, panelPers, panelUpd, panelAbout, panelLanguage };
        var tabs = new[] { tabRec, tabPers, tabUpd, tabAbout, tabLanguage };
        if (currentTab >= 0) Entrance(panels[i], i > currentTab ? 70 : -70, 0);
        currentTab = i;
        for (int n = 0; n < panels.Length; n++)
        {
            panels[n].Visible = n == i;
            tabs[n].Active = n == i;
        }
        Reveal.Refresh();
    }

    void SetAccent(Color c)
    {
        desiredAccent = c;
        swatches.Value = c;
        ChangeTint();
    }

    void ApplyTheme()
    {
        CancelVisualMotion();
        foreach (var p in new[] { home, pageSource, pageSettings, panelRec, panelPers, panelUpd, panelAbout, panelLanguage, titleBar }) p.BackColor = Theme.Bg;
        btnUpdate.BaseColor = Theme.Mix(Color.FromArgb(32,32,32), Theme.Accent, .65);
        featureCard.RefreshTheme();
        ApplyBlur();
        Invalidate(true);
    }

    void PickCustomColor()
    {
        using var d = new ColorDialog { Color = Theme.Accent, FullOpen = true, AnyColor = true };
        if (d.ShowDialog(this) == DialogResult.OK) SetAccent(d.Color);
    }

    // Apply the selected backdrop only on handle creation and theme changes.
    void ApplyBlur()
    {
        if (!IsHandleCreated) return;
        if (!Hardware.Accelerated) return;
        if (NativeBackdrop.SupportsMica)
        {
            if (Theme.BlurOn)
            {
                // Do not reapply DWM state for every accent/opacity change.
                if (!Theme.MicaActive)
                {
                    Blur.Set(Handle, Blur.Off, Color.Black, 0);
                    Theme.MicaActive = NativeBackdrop.TryMica(Handle);
                }
                if (Theme.MicaActive)
                {
                    lblBlurDesc.Text = L.T("Mica background");
                    return;
                }
                lblBlurDesc.Text = L.T("Blur background") + " • Acrylic";
            }
            else
            {
                if (Theme.MicaActive) NativeBackdrop.Disable(Handle);
                Theme.MicaActive = false;
                lblBlurDesc.Text = L.T("Mica background") + " • Windows 11";
            }
        }
        if (!Theme.BlurOn) { Blur.Set(Handle, Blur.Off, Color.Black, 0); return; }
        Blur.Set(Handle, Blur.Acrylic, Theme.BlurTint(), Theme.Opacity * 255 / 100);
    }

    Panel currentPage;
    bool openingMotionAttempted;
    int currentTab = -1;
    readonly Dictionary<Control, Point> homePos = new();   // resting position of every animated control

    void CancelVisualMotion()
    {
        if (pageMotion.Running) FinishPageMotion();
        foreach (var tile in new[] { tRec, tSource, tVideos, tSettings }) tile.CancelMotion();
    }

    void FinishPageMotion()
    {
        bool running = pageMotion.Running;
        if (running) pageMotion.BeginHandoff();
        try
        {
            if (currentPage != home)
                foreach (var tile in new[] { tRec, tSource, tVideos, tSettings }) tile.CancelMotion(false);
            foreach (var p in new[] { home, pageSource, pageSettings }) p.Visible = p == currentPage;
            // Restore live HWNDs before removing the compositor. This keeps
            // the final animation frame on-screen until native text is ready.
            if (running && currentPage != null && Visible && !IsDisposed && !Program.SmokeTest)
            {
                currentPage.BringToFront();
                MotionHandoff.PaintNow(currentPage);
            }
            else currentPage?.Invalidate(true);
        }
        finally { pageMotion.Stop(); }
        if (Visible && !IsDisposed) Reveal.Refresh();
    }

    void RestorePagePosition(Panel p)
    {
        Anim.Cancel((p, "move"));
        if (homePos.TryGetValue(p, out var resting)) p.Location = resting;
    }

    void ShowPage(Panel target)
    {
        if (pageMotion.Running) FinishPageMotion();
        if (currentPage == target) return;
        var previous = currentPage;
        currentPage = target; titleBar.Invalidate();
        // The first opening is animated separately once the form is visible.
        // Hotkey/recording and reduced-motion paths remain immediate.
        bool animate = previous != null && Visible && WindowState == FormWindowState.Normal &&
            !recording && rec == null && Hardware.Motion;
        if (!animate)
        {
            RestorePagePosition(target);
            FinishPageMotion();
            return;
        }

        Bitmap oldImage = null, newImage = null;
        try
        {
            RestorePagePosition(previous);
            RestorePagePosition(target);
            if (previous == pageSettings || target == pageSettings)
                foreach (var panel in new[] { panelRec, panelPers, panelUpd, panelAbout, panelLanguage }) RestorePagePosition(panel);
            Reveal.Clear();
            oldImage = PageTransition.CapturePage(previous, Theme.BlurOn);
            // DrawToBitmap requires children to be visible. No message-loop
            // yielding occurs here: the two captures are taken just once.
            target.Visible = true;
            Reveal.Clear();
            newImage = PageTransition.CapturePage(target, Theme.BlurOn);
            var outgoing = oldImage; var incoming = newImage;
            oldImage = null; newImage = null;
            pageMotion.Start(outgoing, incoming, target.Bounds);
            // Hiding a parent panel does not raise the tiles' OnVisibleChanged,
            // so close their press layers here or they stay on top of the next page.
            foreach (var tile in new[] { tRec, tSource, tVideos, tSettings }) tile.CancelMotion(false);
            foreach (var p in new[] { home, pageSource, pageSettings }) p.Visible = false;
            return;
        }
        catch
        {
            // Unsupported snapshot/low-memory conditions never prevent navigation.
        }
        finally { oldImage?.Dispose(); newImage?.Dispose(); }
        FinishPageMotion();
    }

    void BeginOpeningMotion()
    {
        // No outgoing page exists on launch. Reuse the same incoming scale
        // and fade curve, alpha capture and backdrop-safe compositor as Home.
        Bitmap snapshot = null;
        try
        {
            Reveal.Clear();
            snapshot = PageTransition.CapturePage(home, Theme.BlurOn);
            var incoming = snapshot; snapshot = null;
            pageMotion.Start(null, incoming, home.Bounds);
            home.Visible = false;
        }
        finally { snapshot?.Dispose(); }
    }

    void TryOpeningMotion()
    {
        if (openingMotionAttempted || Program.SmokeTest || !Visible ||
            !home.Visible || currentPage != home) return;
        openingMotionAttempted = true; // do not replay on tray restore
        if (WindowState != FormWindowState.Normal || recording || rec != null ||
            !Hardware.Motion) return;
        try
        {
            BeginOpeningMotion();
        }
        catch
        {
            // Unsupported alpha capture must never block startup.
            FinishPageMotion();
        }
    }

    // Slide the visible panel, skipping ticks that round to the same pixel.
    void Entrance(Control container, int dx, int dy)
    {
        if (!homePos.ContainsKey(container)) homePos[container] = container.Location;
        var h = homePos[container];
        Anim.Run((container, "move"), 200, t =>
        {
            // A hotkey can hide the form during a transition. Always restore
            // the resting position before the panel is shown again.
            if (t > 0 && !container.Visible)
            {
                if (container.Location != h) container.Location = h;
                return;
            }
            var next = new Point(h.X + (int)Math.Round((1 - t) * dx / 2), h.Y + (int)Math.Round((1 - t) * dy / 2));
            if (container.Location == next) return;
            container.Location = next;
            if (container.Visible) Reveal.Refresh();
        });
    }

    internal void OpenUpdateTab()
    {
        if(IsDisposed||Disposing||!Enabled)return;
        if(rec!=null||countdown!=null){lblStatus.Text=L.T("Update available");return;}
        if(!Visible||WindowState==FormWindowState.Minimized)RestoreFromTray();
        Activate();ShowPage(pageSettings);ShowSettingsTab(2);
        _=CheckUpdate(true);
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (Program.SmokeTest)
        {
            BeginInvoke(new Action(() =>
            {
                Refresh();
                Program.WindowShown = IsHandleCreated && Visible && home.Visible;
                if (Program.WindowShown && Hardware.Motion)
                {
                    Reveal.VerifyCrossTile(tRec, tSource);
                    Reveal.VerifyExclusiveHover(btnMin, btnClose);
                    tRec.VerifyMotionFrame();
                    tSettings.VerifyMotionFrame();
                    try { VerifyOpeningMotion(); VerifyPageMotion(); }
                    catch (PageTransition.TransparentCaptureException)
                    {
                        // A hosted runner may not provide a usable transparent
                        // WM_PRINT surface. Verify the solid path and allow the
                        // normal runtime instant-navigation fallback.
                        bool before = tglBlur.Checked;
                        try { tglBlur.Checked = false; VerifyOpeningMotion(); VerifyPageMotion(); }
                        finally { tglBlur.Checked = before; }
                    }
                }
                VerifySettingsTabs();
                aboutDisplay.VerifyIcon();
                VerifyUpdateUi();
                VerifyBackdropPanelColors();
                if (Theme.MicaActive && !NativeBackdrop.IsMicaConfigured(Handle))
                    throw new InvalidOperationException("DWM did not retain the native Mica backdrop.");
                if (Hardware.Accelerated && NativeBackdrop.SupportsMica)
                {
                    tglBlur.Checked = false;
                    if (NativeBackdrop.IsMicaConfigured(Handle))
                        throw new InvalidOperationException("DWM Mica did not turn off.");
                    tglBlur.Checked = true;
                    if (Theme.MicaActive && !NativeBackdrop.IsMicaConfigured(Handle))
                        throw new InvalidOperationException("DWM Mica did not restore.");
                }
                Close();
            }));
            return;
        }
        // Fallback for frameworks that report visibility before children
        // become visible. The one-shot guard prevents a duplicate animation.
        TryOpeningMotion();
        if(Environment.GetCommandLineArgs().Contains("--updates"))OpenUpdateTab();
        if (cbSource.SelectedIndex == 2) BeginInvoke(new Action(RefreshWindows));
        updTimer.Start();
        _ = CheckUpdate();
    }

    void VerifyUpdateUi()
    {
        // Local fixture only: never contact GitHub during the smoke test.
        statusUpdate.VerifyRing();
        if (featureShown || featureCard.Content != null)
            throw new InvalidOperationException("Feature card must start hidden.");
        using var stream = typeof(UpdateStatusDisplay).Assembly.GetManifestResourceStream("ScreenRec.UpdateIconWhite.png");
        if (stream == null) throw new InvalidOperationException("Update icon is missing.");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var xml = System.Text.Encoding.UTF8.GetBytes(
            "<featureUpdate schemaVersion=\"1\"><title>ScreenRec test update</title>" +
            "<description>Local feature card verification.</description></featureUpdate>");
        var package = new FeaturePackage(FeatureUpdateService.ParsePage(xml, new Version(4, 0, 0)), bytes.ToArray());
        try
        {
            if (!featureCard.SetContent(package)) throw new InvalidOperationException("Feature card fixture failed.");
            LayoutUpdatePanel(true);
            if (!featureShown || lblAutoHint.Bottom > panelUpd.Height)
                throw new InvalidOperationException("Feature card exceeds the update page.");
            pageSettings.Visible = true;
            ShowSettingsTab(2);
            RestorePagePosition(panelUpd);
            using (var image = new Bitmap(panelUpd.Width, panelUpd.Height))
                panelUpd.DrawToBitmap(image, panelUpd.ClientRectangle);
            ShowSettingsTab(3);
            RestorePagePosition(panelAbout);
            using (var image = new Bitmap(panelAbout.Width, panelAbout.Height))
                panelAbout.DrawToBitmap(image, panelAbout.ClientRectangle);
        }
        finally
        {
            featureCard.Clear();
            LayoutUpdatePanel(false);
            RefreshUpdateControls();
            ShowSettingsTab(0);
            RestorePagePosition(panelRec);
            FinishPageMotion();
        }
    }

    void VerifyBackdropPanelColors()
    {
        bool before = Theme.BlurOn;
        bool oldAccent = tglBg.Checked;
        try
        {
            tglBg.Checked = true;
            foreach (bool state in new[] { false, true })
            {
                tglBlur.Checked = state;
                if (new[] { home, pageSource, pageSettings, panelRec, panelPers, panelUpd, panelAbout, panelLanguage, titleBar }
                    .Any(p => p.BackColor.ToArgb() != Theme.Bg.ToArgb()))
                    throw new InvalidOperationException("Backdrop panel colors are not synchronized.");
            }
        }
        finally { tglBlur.Checked = before; tglBg.Checked = oldAccent; }
    }

    void VerifyOpeningMotion()
    {
        try
        {
            BeginOpeningMotion();
            if (!pageMotion.Running || home.Visible)
                throw new InvalidOperationException("Opening animation did not take ownership of the Home page.");
            using var frame = new Bitmap(pageMotion.Width, pageMotion.Height);
            pageMotion.VerifyMidFrame(frame);
        }
        finally { FinishPageMotion(); }
        if (!home.Visible || pageMotion.Running || pageMotion.Visible)
            throw new InvalidOperationException("Opening animation did not restore live Home.");
    }

    void VerifyPageMotion()
    {
        // Capture both real page trees and exercise overlay cleanup.
        Bitmap a = null, b = null;
        try
        {
            a = PageTransition.CapturePage(home, Theme.BlurOn);
            pageSettings.Visible = true;
            b = PageTransition.CapturePage(pageSettings, Theme.BlurOn);
            pageMotion.Start(a, b, home.Bounds); a = null; b = null;
            home.Visible = false; pageSettings.Visible = false;
            using var frame = new Bitmap(pageMotion.Width, pageMotion.Height);
            pageMotion.VerifyMidFrame(frame);
            FinishPageMotion();
            if (!home.Visible || pageMotion.Running || pageMotion.Visible || pageSettings.Visible)
                throw new InvalidOperationException("Page animation did not restore the live Home page.");
        }
        finally
        {
            a?.Dispose(); b?.Dispose();
            FinishPageMotion();
        }
    }

    void UpdateSummary()
    {
        if (recording) return;
        string src = cbSource.SelectedIndex switch { 1 => L.T("Region"), 2 => L.T("Window"), _ => L.T("Full screen") };
        string res = cbRes.SelectedIndex == 0 ? L.T("Native") : (string)cbRes.SelectedItem;
        tRec.Title = L.T("Record screen");
        string rate = chkFixedFps.Checked ? $"{cbFps.SelectedItem} FPS" : L.T("Up to") + $" {cbFps.SelectedItem} FPS";
        tRec.Subtitle = $"{src}  •  {res}  •  {rate}  •  {options.RecordKey}";
    }

    // ---------------------------- Capture source ----------------------------
    void UpdateSourceUi()
    {
        int s = cbSource.SelectedIndex; displays.Enabled = s!=2;
        btnRegion.Visible = s == 1;
        cbWindow.Visible = btnRefresh.Visible = s == 2;
        if (s == 1) UpdateRegionText();
        if (s == 2 && Visible) RefreshWindows();
    }

    void UpdateRegionText() =>
        btnRegion.Text = region.IsEmpty
            ? L.T("Select region...")
            : L.T("Region") + $" {region.Width} × {region.Height}  •  " + L.T("Select region...");

    void PickRegion()
    {
        bool wasVisible = Visible;
        Hide();
        DwmFlushSafe();
        using var f = new RegionForm(SelectedScreen.Bounds);
        if (f.ShowDialog() == DialogResult.OK) region = f.Selected;
        if (wasVisible) { Show(); Activate(); }
        UpdateRegionText();
        UpdateSummary();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<(IntPtr Handle, string Title)> ReadWindows() =>
        Recorder.GetWindows()
            .Where(w => !string.IsNullOrWhiteSpace(w.Title))
            .OrderBy(w => w.Title)
            .Select(w => (w.Handle, w.Title))
            .ToList();

    void RefreshWindows()
    {
        try
        {
            Program.CheckCaptureFiles();
            windows = ReadWindows();
        }
        catch (Exception ex)
        {
            windows.Clear();
            Program.Report("ScreenRec could not list capture windows", ex);
        }

        cbWindow.Items.Clear();
        foreach (var w in windows)
            cbWindow.Items.Add(w.Title.Length > 60 ? w.Title[..60] + "…" : w.Title);
        if (cbWindow.Items.Count > 0) cbWindow.SelectedIndex = 0;
    }

    // ------------------------ Save folder + drive info ------------------------
    void BrowseFolder()
    {
        using var d = new FolderBrowserDialog
        {
            Description = L.T("Choose where to save videos (any drive)"),
            SelectedPath = Directory.Exists(outDir) ? outDir : "",
            UseDescriptionForTitle = true
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        outDir = d.SelectedPath;
        txtFolder.Text = outDir;
        UpdateFreeSpace();
    }

    void UpdateFreeSpace()
    {
        try
        {
            var di = new DriveInfo(Path.GetPathRoot(outDir)!);
            lblFree.Text = L.T("Drive") + $" {di.Name}  •  {di.AvailableFreeSpace / 1073741824.0:0.0} " + L.T("GB free");
        }
        catch { lblFree.Text = ""; }
    }

    // ------------------------------- Settings -------------------------------
    void LoadSettings()
    {
        try
        {
            if (!File.Exists(settingsFile)) return;
            foreach (var line in File.ReadAllLines(settingsFile))
            {
                var kv = line.Split('=', 2);
                if (kv.Length != 2) continue;
                string v = kv[1];
                void Sel(RevealCombo c) { if (int.TryParse(v, out int i) && i >= 0 && i < c.Items.Count) c.SelectedIndex = i; }
                switch (kv[0])
                {
                    case "folder": if (v.Length > 0) outDir = v; break;
                    case "audio": Sel(cbAudio); break;
                    case "res": Sel(cbRes); break;
                    case "fps": Sel(cbFps); break;
                    case "fixedfps": chkFixedFps.Checked = v == "1"; break;
                    case "codec": Sel(cbCodec); break;
                    case "cursor": chkCursor.Checked = v == "1"; break;
                    case "tray": chkTray.Checked = v == "1"; break;
                    case "accent":
                        if (int.TryParse(v, out int ac)) { Theme.Accent = Color.FromArgb(255, Color.FromArgb(ac)); swatches.Value = Theme.Accent; }
                        break;
                    case "blur": tglBlur.Checked = v == "1"; break;
                    case "auto": tglAuto.Checked = v == "1"; break;
                    case "bgfollow": tglBg.Checked = v == "1"; break;
                    case "bgop": if (int.TryParse(v, out int op)) { sldOpacity.Value = op; Theme.Opacity = sldOpacity.Value; } break;
                }
            }
        }
        catch { }
    }

    bool savedBlur;
    void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllLines(settingsFile, new[]
            {
                $"folder={outDir}", $"audio={cbAudio.SelectedIndex}", $"res={cbRes.SelectedIndex}",
                $"fps={cbFps.SelectedIndex}", $"fixedfps={(chkFixedFps.Checked ? 1 : 0)}", $"codec={cbCodec.SelectedIndex}",
                $"cursor={(chkCursor.Checked ? 1 : 0)}", $"tray={(chkTray.Checked ? 1 : 0)}",
                $"accent={desiredAccent.ToArgb()}", $"blur={((Hardware.Accelerated?Theme.BlurOn:savedBlur)?1:0)}",
                $"auto={(tglAuto.Checked ? 1 : 0)}", $"bgfollow={(Theme.BgFollow ? 1 : 0)}", $"bgop={sldOpacity.Value}"
            });
        }
        catch { }
    }

    // -------------------------------- Hotkey --------------------------------
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.MicaActive = false;
        ApplyBlur();
        if(settingsReady && !Program.SmokeTest) RegisterShortcuts();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) Shortcut(m.WParam.ToInt32());
        else if (m.Msg == WM_ENTERSIZEMOVE) { DragState(true); Reveal.Pause(); }
        else if (m.Msg == WM_EXITSIZEMOVE) { DragState(false); Reveal.Resume(); }
        base.WndProc(ref m);
        if (m.Msg == 0x031E /* WM_DWMCOMPOSITIONCHANGED */ && NativeBackdrop.SupportsMica && IsHandleCreated)
        {
            Theme.MicaActive = false;
            ApplyBlur();
            Invalidate(true);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if(busySaving && e.CloseReason==CloseReason.UserClosing)
        {
            e.Cancel=true; closeAfterSave=true;
            if(recording) Stop();
            return;
        }
        countdown?.Cancel();
        CloseFeatures();
        tintTimer.Dispose();
        updTimer.Stop();
        updateLifetime.Cancel();
        CancelVisualMotion();
        if (!Program.SmokeTest)
        {
            SaveSettings();
            UnregisterShortcuts();
        }
        Application.RemoveMessageFilter(revealFilter);
        if (recording) { try { stopCapture?.Invoke(); } catch { } }
        tray.Visible = false;
        tray.Dispose();
        TilePulse.Release();
        base.OnFormClosing(e);
    }

    void Toggle()
    {
        if (recording) Stop();
        else if (rec == null) _=StartCountdown();  // the previous file may still be finalizing
    }

    // --------------------------- Recorder options ---------------------------
    // Returns null if something is missing (the reason is put in lblStatus)
    RecorderOptions BuildOptions()
    {
        var scr = SelectedScreen.Bounds;
        RecordingSourceBase src;
        int srcW, srcH;

        switch (cbSource.SelectedIndex)
        {
            case 1: // Region
                if (region.IsEmpty) { lblStatus.Text = L.T("No region selected. Open Capture source and pick one."); return null; }
                var d = new DisplayRecordingSource(SelectedScreen.DeviceName);
                d.SourceRect = new ScreenRect(region.X, region.Y, region.Width, region.Height);
                src = d; srcW = region.Width; srcH = region.Height;
                break;

            case 2: // Window
                if (cbWindow.SelectedIndex < 0 || cbWindow.SelectedIndex >= windows.Count)
                { lblStatus.Text = L.T("No window selected. Open Capture source and pick one."); return null; }
                var win = windows[cbWindow.SelectedIndex];
                src = new WindowRecordingSource(win.Handle);
                if (GetWindowRect(win.Handle, out var r) && r.R > r.L && r.B > r.T)
                { srcW = r.R - r.L; srcH = r.B - r.T; }
                else { srcW = scr.Width; srcH = scr.Height; }
                break;

            default: // Full screen
                src = new DisplayRecordingSource(SelectedScreen.DeviceName);
                srcW = scr.Width; srcH = scr.Height;
                break;
        }

        // Output resolution: keep source aspect ratio, even numbers, downscale only
        int targetH = cbRes.SelectedIndex switch { 1 => 1080, 2 => 720, 3 => 480, _ => 0 };
        ScreenSize size = null;
        if (targetH > 0 && (targetH < srcH || options.Upscale))
        {
            int w = (int)Math.Round(srcW * (targetH / (double)srcH) / 2.0) * 2;
            size = new ScreenSize(Math.Max(2,w), targetH);
        }

        if(size==null && ((srcW|srcH)&1)!=0)size=new ScreenSize(Math.Max(2,srcW&~1),Math.Max(2,srcH&~1));
        src.IsVideoFramePreviewEnabled = false;
        if(src is DisplayRecordingSource display && options.Wgc)display.RecorderApi=RecorderApi.WindowsGraphicsCapture;
        int fps = int.Parse((string)cbFps.SelectedItem);
        int audioMode = cbAudio.SelectedIndex; // 0 = system, 1 = system + mic, 2 = none

        IVideoEncoder encoder = cbCodec.SelectedIndex == 1
            ? new H265VideoEncoder
            {
                BitrateMode = H265BitrateControlMode.Quality,
                EncoderProfile = H265Profile.Main
            }
            : new H264VideoEncoder
            {
                BitrateMode = H264BitrateControlMode.Quality,
                EncoderProfile = H264Profile.Main
            };

        recordSize=size==null?$"{srcW} × {srcH}":$"{size.Width} × {size.Height}";
        recordCodec=cbCodec.SelectedIndex==1?"HEVC":"H.264";
        return new RecorderOptions
        {
            SourceOptions = new SourceOptions { RecordingSources = { src } },
            OutputOptions = new OutputOptions
            {
                RecorderMode = RecorderMode.Video,
                IsVideoFramePreviewEnabled = false,
                OutputFrameSize = size,          // null = keep source size
                Stretch = StretchMode.Uniform
            },
            AudioOptions = new AudioOptions
            {
                IsAudioEnabled = audioMode != 2,
                IsOutputDeviceEnabled = audioMode == 0 || audioMode == 1, // system audio (loopback)
                IsInputDeviceEnabled = audioMode is 1 or 3,
                AudioInputDevice=options.Input, AudioOutputDevice=options.Output,
                InputVolume=options.MicVolume/100f, OutputVolume=options.SystemVolume/100f,
                ForceInputDeviceMono=options.Mono,                    // default microphone
                Bitrate = AudioBitrate.bitrate_192kbps,
                Channels = AudioChannels.Stereo
            },
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = fps,
                // Avoid sending duplicate frames for a static desktop unless CFR is requested.
                IsFixedFramerate = chkFixedFps.Checked,
                IsThrottlingDisabled = false,
                IsHardwareEncodingEnabled = Hardware.Accelerated && !options.Software,
                IsLowLatencyEnabled = true,
                IsMp4FastStartEnabled = !options.Recovery,
                IsFragmentedMp4Enabled=options.Recovery,
                Encoder = encoder,
                Quality = options.Quality
            },
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = chkCursor.Checked,
                IsMouseClicksDetected = options.Clicks,
                MouseClickDetectionMode = MouseDetectionMode.Polling
            }
        };
    }

    // ------------------------------ Start / Stop ------------------------------
    void DispatchCapture(Action action)
    {
        if(IsDisposed||Disposing||!IsHandleCreated)return;
        try{BeginInvoke(action);}catch(InvalidOperationException)when(IsDisposed||Disposing||!IsHandleCreated){}
    }
    void Start()
    {
        try
        {
            Program.CheckCaptureFiles();
            StartCapture();
        }
        catch (Exception ex)
        {
            if (recording) SetUiRecording(false);
            CleanupRecorder();
            lblStatus.Text = L.T("Could not start recording.");
            Program.Report("ScreenRec could not start recording", ex);
        }
    }

    // The caller can catch a native loader failure even if it happens before
    // the first instruction of this method executes.
    [MethodImpl(MethodImplOptions.NoInlining)]
    void StartCapture()
    {
        var opts = BuildOptions();
        if (opts == null) { ShowPage(home); return; }

        Directory.CreateDirectory(outDir);
        if(FreeBytes()<128L*1024*1024) throw new IOException(L.T("Low disk space"));
        string file = Path.Combine(outDir, $"ScreenRec_{DateTime.Now:yyyyMMdd_HHmmss_fff}"+(options.Recovery?".partial":"")+".mp4");
        currentFile=file;
        recordingMutex = new System.Threading.Mutex(false, "ScreenRecRecording");
        BeginMetrics();
        CancelVisualMotion();
        TilePulse.Release();
        SaveSettings();

        var engine = Recorder.CreateRecorder(opts);
        rec = engine;
        stopCapture = () => engine.Stop();
        engine.OnRecordingComplete += (_, e) => DispatchCapture(() =>
        {
            if(!ReferenceEquals(rec,engine))return;
            SetUiRecording(false);
            string saved=FinishCapture(e.FilePath);
            lblStatus.Text = L.T("Saved:") + " " + Path.GetFileName(saved);
            CleanupRecorder();
            UpdateFreeSpace();
            tray.ShowBalloonTip(2000, "ScreenRec", L.T("Saved:") + " " + Path.GetFileName(saved), ToolTipIcon.Info);
            if(closeAfterSave)Close(); else if(!Visible) RestoreFromTray();
        });
        engine.OnRecordingFailed += (_, e) => DispatchCapture(() =>
        {
            if(!ReferenceEquals(rec,engine))return;
            SetUiRecording(false);
            lblStatus.Text = L.T("Error:") + " " + e.Error + (cbCodec.SelectedIndex == 1 ? " (try H.264 instead)" : "");
            CleanupRecorder();
            RestoreFromTray();
            if(closeAfterSave)Close();
        });

        engine.Record(file);

        sw.Restart();
        SetUiRecording(true);
        ShowPage(home);
        try { StartMonitor(engine); } catch (Exception ex) { lblStatus.Text=ex.Message; }

        if (chkTray.Checked)
        {
            tray.Visible = true;
            Hide();
        }
    }

    void Stop()
    {
        if(!recording)return;
        SetUiRecording(false);
        lblStatus.Text = L.T("Saving file...");
        try { stopCapture?.Invoke(); }
        catch (Exception ex) { lblStatus.Text = L.T("Error:") + " " + ex.Message; CleanupRecorder(); }
        RestoreFromTray();
    }

    void UpdateRecordingClock()
    {
        tRec.Subtitle = $"{sw.Elapsed:hh\\:mm\\:ss}  •  " + (paused ? L.T("Paused") : L.T("Press F9 to stop").Replace("F9",options.RecordKey));
    }

    void SyncRecordingClock()
    {
        bool showTime = recording && Visible && WindowState != FormWindowState.Minimized;
        if (showTime && !timer.Enabled) UpdateRecordingClock();
        timer.Enabled = showTime;
    }

    void SetUiRecording(bool on)
    {
        recording = on;
        UpdateActions();
        SyncRecordingClock();

        if (on)
        {
            tRec.Title = L.T("Stop recording");
            lblStatus.Text = L.T("Recording...");
            tRec.Glyph = "\uE15B";
        }
        else
        {
            sw.Stop();
            tRec.Glyph = "\uE714";
            UpdateSummary();
        }
    }

    void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        tray.Visible = false;
    }

    System.Threading.Mutex recordingMutex;   // tells the installer not to interrupt

    void CleanupRecorder()
    {
        StopMonitor();
        recordingMutex?.Dispose(); recordingMutex = null;
        stopCapture = null;
        try { rec?.Dispose(); } catch { }
        rec = null; UpdateActions();
    }
}
