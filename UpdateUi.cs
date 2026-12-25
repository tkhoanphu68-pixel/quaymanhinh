using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

internal enum UpdateState { Idle, Checking, Current, Available, Downloading, Waiting, Installing, Failed }

// UI follows ScreenRec's existing accent and compact rectangular layout. The
// only image here is the supplied update artwork, not a system Settings page.
internal sealed class UpdateStatusDisplay : Control
{
    static readonly Font Large = new("Segoe UI", 15f);
    static readonly Font Small = new("Segoe UI", 9.5f);
    Bitmap white, black;
    string heading = "Software updates", detail = "Installed version: " + Updater.Current;
    string checkedText = "Not checked yet";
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
        checkedText = last.HasValue ? "Last checked: " + last.Value.ToString("dd/MM/yyyy HH:mm") : "Not checked yet";
        AccessibleDescription = title + ". " + message + ". " + checkedText;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        Color face = Theme.Mix(Color.FromArgb(43, 43, 46), Theme.Accent, .34);
        using (var brush = new SolidBrush(face)) g.FillRectangle(brush, 0, 4, 64, 64);
        bool light = .2126 * face.R + .7152 * face.G + .0722 * face.B > 145;
        var icon = light ? black : white;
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
    readonly RevealButton primary = new() { Text = "Download and install", Bordered = true, TabStop = true };
    readonly RevealButton secondary = new() { Text = "Release notes", BaseColor = Theme.Button, TabStop = true };
    Bitmap artwork;
    public FeaturePackage Content { get; private set; }
    public event Action Install;
    public event Action<FeatureAction> Secondary;

    public FeatureUpdateCard()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "Featured ScreenRec update";
        primary.SetBounds(16, 108, 218, 32);
        secondary.SetBounds(244, 108, 174, 32);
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
            int w = 248, h = 152;
            next = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(next))
            {
                g.Clear(Color.FromArgb(32, 32, 37));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                double scale = Math.Max((double)w / img.Width, (double)h / img.Height);
                float rw = (float)(img.Width * scale), rh = (float)(img.Height * scale);
                g.DrawImage(img, new RectangleF((w-rw)/2,(h-rh)/2,rw,rh));
            }
            artwork = next; next = null;
            Content = package;
            primary.Text = package.Page.PrimaryLabel;
            secondary.Text = package.Page.SecondaryLabel;
            AccessibleDescription = package.Page.Title + ". " + package.Page.Description;
            Invalidate();
            return true;
        }
        catch { Clear(); return false; }
        finally { next?.Dispose(); }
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
        Color surface = Theme.Mix(Color.FromArgb(30,30,34), Theme.Accent, .18);
        using (var b = new SolidBrush(surface)) g.FillRectangle(b, ClientRectangle);
        if (artwork != null)
            g.DrawImageUnscaled(artwork, Width-artwork.Width, 0);
        using (var pen = new Pen(Theme.Mix(surface, Theme.Accent, .4)))
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        if (Content == null) return;
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(g, Content.Page.Title, Heading, new Rectangle(16, 9, 408, 52), Color.White, F);
        TextRenderer.DrawText(g, Content.Page.Description, Body, new Rectangle(16, 61, 408, 44),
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
    Bitmap icon;

    public AboutDisplay()
    {
        SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleName = "About ScreenRec";
        AccessibleDescription = "ScreenRec " + Updater.Current + ", by FluxCM. Windows screen recorder.";
    }
    public void SetIcon(Icon logo)
    {
        icon?.Dispose(); icon = logo?.ToBitmap(); Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        Theme.FillBg(g, ClientRectangle, Theme.Bg);
        using (var b = new SolidBrush(Theme.Mix(Color.FromArgb(30,30,34), Theme.Accent, .24)))
            g.FillRectangle(b, 0, 6, 80, 80);
        if (icon != null) g.DrawImage(icon, new Rectangle(8, 14, 64, 64));
        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(g, "ScreenRec", Head, new Rectangle(98, 4, Width-98, 45), Color.White, F);
        TextRenderer.DrawText(g, "Version " + Updater.Current + " Re  •  FluxCM", LabelFont,
            new Rectangle(100, 50, Width-100, 24), Theme.SubText, F);
        TextRenderer.DrawText(g, "A lightweight Windows screen recorder for full screen, selected regions and windows. " +
            "Record system audio and microphone, choose resolution and frame rate, and save to your own folder.",
            LabelFont, new Rectangle(0, 102, Width, 56), Color.FromArgb(235,235,235),
            TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
        using (var line = new Pen(Theme.Frame)) g.DrawLine(line, 0, 169, Width, 169);
        TextRenderer.DrawText(g, "Developer", Strong, new Rectangle(0, 183, 165, 23), Color.White, F);
        TextRenderer.DrawText(g, "Nguyen Khoi Nguyen  /  FluxCM", LabelFont,
            new Rectangle(175, 183, Width-175, 23), Theme.SubText, F);
        TextRenderer.DrawText(g, "Platform", Strong, new Rectangle(0, 216, 165, 23), Color.White, F);
        TextRenderer.DrawText(g, "Windows 10 / 11  •  x64  •  .NET 8", LabelFont,
            new Rectangle(175, 216, Width-175, 23), Theme.SubText, F);
        TextRenderer.DrawText(g, "Components", Strong, new Rectangle(0, 249, 165, 23), Color.White, F);
        TextRenderer.DrawText(g, "ScreenRecorderLib  •  Update icon by Icons8", LabelFont,
            new Rectangle(175, 249, Width-175, 23), Theme.SubText, F);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) icon?.Dispose();
        base.Dispose(disposing);
    }
}
