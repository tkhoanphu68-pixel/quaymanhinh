using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenRecorderLib;
using GPath = System.Drawing.Drawing2D.GraphicsPath;
using PGBrush = System.Drawing.Drawing2D.PathGradientBrush;

static class Program
{
    // [STAThread] is REQUIRED: folder/file dialogs freeze the app without it
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}

// ================================ Theme ================================
static class Theme
{
    public static readonly Color Bg      = Color.Black;
    public static readonly Color Frame   = Color.FromArgb(64, 64, 64);
    public static readonly Color Accent  = Color.FromArgb(222, 38, 72);
    public static readonly Color Field   = Color.FromArgb(32, 32, 32);
    public static readonly Color Button  = Color.FromArgb(51, 51, 51);
    public static readonly Color SubText = Color.FromArgb(175, 175, 175);
}

// ============ Windows 10 "Reveal" light effect (glow follows the cursor) ============
static class Reveal
{
    public const int Radius = 140;
    static readonly List<Control> items = new();
    static Point last = new(-9999, -9999);

    public static void Register(Control c) => items.Add(c);

    // true when the mouse pointer is over our window
    public static bool Active(Control c)
    {
        var f = c.FindForm();
        return f != null && f.Visible && f.Bounds.Contains(Control.MousePosition);
    }

    // Called on every mouse move: repaint only the controls near the pointer
    public static void OnMove()
    {
        var p = Control.MousePosition;
        if (p == last) return;
        var prev = last; last = p;
        foreach (var c in items)
        {
            if (!c.Visible || !c.IsHandleCreated) continue;
            var r = c.RectangleToScreen(c.ClientRectangle);
            r.Inflate(Radius, Radius);
            if (r.Contains(p) || r.Contains(prev)) c.Invalidate();
        }
    }

    public static void Clear()
    {
        foreach (var c in items)
            if (c.Visible && c.IsHandleCreated) c.Invalidate();
    }

    // Soft radial light (brightest under the cursor, fades to nothing)
    public static void FillGlow(Graphics g, Point p, int radius, int alpha)
    {
        using var gp = new GPath();
        gp.AddEllipse(p.X - radius, p.Y - radius, radius * 2, radius * 2);
        using var br = new PGBrush(gp)
        {
            CenterPoint = p,
            CenterColor = Color.FromArgb(alpha, 255, 255, 255),
            SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) }
        };
        g.FillPath(br, gp);
    }

    // The same light, but only on the border of a rectangle
    public static void BorderGlow(Graphics g, Rectangle r, Point p, int radius, int alpha, int thickness)
    {
        int dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        int dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        if (dx * dx + dy * dy > radius * radius) return;

        using var ring = new Region(r);
        ring.Exclude(Rectangle.Inflate(r, -thickness, -thickness));
        g.Clip = ring;
        FillGlow(g, p, radius, alpha);
        g.ResetClip();
    }
}

sealed class RevealFilter : IMessageFilter
{
    const int WM_MOUSEMOVE = 0x0200, WM_MOUSELEAVE = 0x02A3;
    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg == WM_MOUSEMOVE) Reveal.OnMove();
        else if (m.Msg == WM_MOUSELEAVE) Reveal.Clear();
        return false;
    }
}

// Double-buffered panel (no flicker)
sealed class Surface : Panel
{
    public Surface()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }
}

// ===================== Big tile (like Windows Settings) =====================
sealed class Tile : Control
{
    static readonly Font IconFont  = new("Segoe MDL2 Assets", 26f);
    static readonly Font TitleFont = new("Segoe UI", 13f);
    static readonly Font SubFont   = new("Segoe UI", 10f);

    string glyph = "", title = "", subtitle = "";
    bool hot, pressed, filled;

    public string Glyph    { get => glyph;    set { glyph = value;    Invalidate(); } }
    public string Title    { get => title;    set { title = value;    Invalidate(); } }
    public string Subtitle { get => subtitle; set { subtitle = value; Invalidate(); } }
    public bool Filled     { get => filled;   set { filled = value;   Invalidate(); } }

    public Tile()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseEnter(EventArgs e) { hot = true;  Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool on = Enabled;

        Color back = filled ? Color.FromArgb(170, 24, 52) : Theme.Bg;
        if (pressed && on) back = filled ? Color.FromArgb(140, 18, 42) : Color.FromArgb(24, 24, 24);
        using (var b = new SolidBrush(back)) g.FillRectangle(b, ClientRectangle);

        // Reveal light: background glow on the hovered tile, border glow on every tile near the cursor
        if (on && Reveal.Active(this))
        {
            var p = PointToClient(MousePosition);
            if (hot && !pressed) Reveal.FillGlow(g, p, Reveal.Radius, filled ? 55 : 36);
            Reveal.BorderGlow(g, ClientRectangle, p, Reveal.Radius, filled ? 170 : 200, hot ? 2 : 1);
        }

        int o = pressed && on ? 1 : 0; // slight "press" offset
        Color iconCol  = !on ? Color.FromArgb(90, 90, 90) : (filled ? Color.White : Theme.Accent);
        Color titleCol = !on ? Color.FromArgb(110, 110, 110) : Color.White;
        Color subCol   = !on ? Color.FromArgb(90, 90, 90) : (filled ? Color.FromArgb(245, 215, 220) : Theme.SubText);

        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.Top;
        TextRenderer.DrawText(g, glyph, IconFont, new Rectangle(20 + o, 22 + o, 60, 56), iconCol, F);
        TextRenderer.DrawText(g, title, TitleFont, new Rectangle(90 + o, 22 + o, Width - 104, 30), titleCol,
            F | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, subtitle, SubFont, new Rectangle(90 + o, 54 + o, Width - 104, Height - 64), subCol,
            F | TextFormatFlags.WordBreak);
    }
}

// ============ Flat button with Reveal light (also used for caption buttons) ============
sealed class RevealButton : Control
{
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
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    protected override void OnMouseEnter(EventArgs e) { hot = true;  Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool on = Enabled;

        Color back = BaseColor;
        if (pressed && on)
            back = PressColor ?? Color.FromArgb(Math.Min(255, BaseColor.R + 45), Math.Min(255, BaseColor.G + 45), Math.Min(255, BaseColor.B + 45));
        else if (hot && on && HoverColor.HasValue)
            back = HoverColor.Value;
        using (var b = new SolidBrush(back)) g.FillRectangle(b, ClientRectangle);

        if (Bordered)
        {
            using var pen = new Pen(Color.FromArgb(95, 95, 95));
            g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        if (on && Reveal.Active(this) && !(hot && HoverColor.HasValue))
        {
            var p = PointToClient(MousePosition);
            if (hot && !pressed) Reveal.FillGlow(g, p, 90, 40);
            Reveal.BorderGlow(g, ClientRectangle, p, 90, 180, 1);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle,
            on ? Color.White : Color.FromArgb(110, 110, 110),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }
}

// ======================= Region selection overlay =======================
sealed class RegionForm : Form
{
    public Rectangle Selected;
    Point start;
    Rectangle rect;
    bool drag;

    public RegionForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Screen.PrimaryScreen.Bounds;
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
        e.Graphics.DrawString("Drag to select the area to record  •  Esc to cancel",
            Font, Brushes.White, 20, 20);
        if (rect.IsEmpty) return;
        e.Graphics.FillRectangle(Brushes.White, rect);
        using var pen = new Pen(Color.Red, 2);
        e.Graphics.DrawRectangle(pen, rect);
        e.Graphics.DrawString($"{rect.Width} x {rect.Height}", Font, Brushes.Yellow, rect.X + 4, rect.Y + 4);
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
    readonly ComboItems items;
    int sel = -1;
    bool hot, open;
    long lastClose;
    DropList pop;

    public ComboItems Items => items;
    public event EventHandler SelectedIndexChanged;

    public RevealCombo()
    {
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

        pop = new DropList(items.Strings(), sel, top, itemH, new Rectangle(origin.X, y, Width, h));
        open = true;
        Invalidate();
        pop.FormClosed += (_, _) =>
        {
            int chosen = pop.Chosen;
            pop = null;
            open = false;
            lastClose = Environment.TickCount64;
            Invalidate();
            if (chosen >= 0) SelectedIndex = chosen;
        };
        pop.Show(FindForm());
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);

        Color border = open ? Theme.Accent
                     : hot ? Color.FromArgb(235, 235, 235)
                     : Color.FromArgb(150, 150, 150);
        using (var pen = new Pen(border, 2))
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);

        if (Enabled && hot && !open && Reveal.Active(this))
            Reveal.BorderGlow(g, ClientRectangle, PointToClient(MousePosition), 90, 110, 2);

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
        BackColor = Color.FromArgb(38, 38, 38);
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

    int Rows => ClientSize.Height / itemH;

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Close(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        lastPt = e.Location;
        int i = top + e.Y / itemH;
        hover = (e.Y >= 0 && i < items.Count) ? i : -1;
        Invalidate();
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && hover >= 0) { Chosen = hover; Close(); }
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
        if (e.KeyCode == Keys.Escape) Close();
        else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
        {
            int cur = hover < 0 ? selected : hover;
            hover = Math.Clamp(cur + (e.KeyCode == Keys.Down ? 1 : -1), 0, items.Count - 1);
            if (hover < top) top = hover;
            if (hover >= top + Rows) top = hover - Rows + 1;
            Invalidate();
        }
        else if (e.KeyCode == Keys.Enter && hover >= 0) { Chosen = hover; Close(); }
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

            Color? bg = null;
            if (i == selected) bg = i == hover ? Color.FromArgb(125, 12, 36) : Color.FromArgb(92, 0, 20);
            else if (i == hover) bg = Color.FromArgb(72, 72, 72);
            if (bg.HasValue) { using var b = new SolidBrush(bg.Value); g.FillRectangle(b, rc); }

            if (i == hover)   // Reveal light inside the hovered row
            {
                g.SetClip(rc);
                Reveal.FillGlow(g, lastPt, 110, 38);
                g.ResetClip();
            }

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
        g.Clear(Theme.Bg);
        using (var pen = new Pen(Color.FromArgb(110, 110, 110), 2))
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(12, 0, Width - 24, Height), Color.White,
            TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
    }
}

// ================================ Main form ================================
sealed class MainForm : Form
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    const int WM_HOTKEY = 0x0312;
    const int WM_NCLBUTTONDOWN = 0xA1;
    const int HTCAPTION = 2;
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

    // ---- home tiles ----
    readonly Tile tRec = new() { Glyph = "\uE714", Title = "Record screen", Filled = true };
    readonly Tile tSource = new() { Glyph = "\uE7F4", Title = "Capture source", Subtitle = "Full screen, region, window" };
    readonly Tile tVideos = new() { Glyph = "\uE8B7", Title = "Recordings", Subtitle = "View and open your videos" };
    readonly Tile tSettings = new() { Glyph = "\uE713", Title = "Settings", Subtitle = "Audio, resolution, FPS, codec" };
    readonly Label lblStatus = new() { Text = "Ready", AutoSize = false, ForeColor = Theme.SubText, BackColor = Color.Transparent };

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
        Text = "Select region...", BaseColor = Theme.Button, Visible = false
    };

    // ---- settings page ----
    readonly RevealCombo cbAudio = new();
    readonly RevealCombo cbRes = new();
    readonly RevealCombo cbFps = new();
    readonly RevealCombo cbCodec = new();
    readonly FieldBox txtFolder = new();
    readonly RevealButton btnBrowse = new() { Text = "Browse...", BaseColor = Theme.Button };
    readonly Label lblFree = new() { AutoSize = false, ForeColor = Theme.SubText, BackColor = Color.Transparent };
    readonly CheckBox chkCursor = new() { Text = "Show mouse cursor", Checked = true, AutoSize = true };
    readonly CheckBox chkTray   = new() { Text = "Minimize to tray while recording", Checked = true, AutoSize = true };

    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "ScreenRec" };
    readonly RevealFilter revealFilter = new();

    readonly string settingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec", "settings.txt");

    string outDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScreenRec");
    Rectangle region = Rectangle.Empty;
    List<RecordableWindow> windows = new();

    Recorder rec;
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

        cbSource.Items.AddRange(new object[] { "Full screen", "Region (drag to select)", "Window" });
        cbSource.SelectedIndex = 0;
        cbAudio.Items.AddRange(new object[] { "System audio only", "System audio + Microphone", "No audio" });
        cbAudio.SelectedIndex = 0;
        cbRes.Items.AddRange(new object[] { "Native", "1080p", "720p", "480p" });
        cbRes.SelectedIndex = 0;
        cbFps.Items.AddRange(new object[] { "24", "30", "60" });
        cbFps.SelectedIndex = 1;
        cbCodec.Items.AddRange(new object[] { "H.264 (best compatibility)", "HEVC / H.265 (smaller files)" });
        cbCodec.SelectedIndex = 0;

        BuildHome();
        BuildSourcePage();
        BuildSettingsPage();
        BuildTitleBar();
        ShowPage(home);

        foreach (var c in new Control[] { tRec, tSource, tVideos, tSettings, btnMin, btnClose, btnBrowse, btnRegion, btnRefresh,
                                         cbSource, cbWindow, cbAudio, cbRes, cbFps, cbCodec })
            Reveal.Register(c);
        Application.AddMessageFilter(revealFilter);

        // ---- events ----
        tRec.Click += (_, _) => Toggle();
        tSource.Click += (_, _) => ShowPage(pageSource);
        tSettings.Click += (_, _) => ShowPage(pageSettings);
        tVideos.Click += (_, _) => { Directory.CreateDirectory(outDir); Process.Start("explorer.exe", outDir); };
        btnBrowse.Click += (_, _) => BrowseFolder();
        btnRegion.Click += (_, _) => PickRegion();
        btnRefresh.Click += (_, _) => RefreshWindows();
        btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        btnClose.Click += (_, _) => Close();
        cbSource.SelectedIndexChanged += (_, _) => { UpdateSourceUi(); UpdateSummary(); };
        cbRes.SelectedIndexChanged += (_, _) => UpdateSummary();
        cbFps.SelectedIndexChanged += (_, _) => UpdateSummary();
        timer.Tick += (_, _) =>
        {
            tRec.Subtitle = $"{sw.Elapsed:hh\\:mm\\:ss}  •  Press F9 to stop";
            lblStatus.Text = "Recording...";
        };

        tray.Visible = false;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show window", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Stop recording", null, (_, _) => { if (recording) Toggle(); });
        menu.Items.Add("Exit", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;

        LoadSettings();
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
        titleBar.Paint += (_, e) =>
        {
            const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(e.Graphics, "\uE714", iconFont, new Rectangle(12, 0, 22, TITLE_H), Theme.Accent, F);
            TextRenderer.DrawText(e.Graphics, "ScreenRec", titleFont, new Rectangle(38, 0, 300, TITLE_H), Color.White, F);
        };
        titleBar.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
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
        home.Controls.Add(new Label
        {
            Text = "ScreenRec",
            Font = new Font("Segoe UI Light", 24f),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(22, 14)
        });

        tRec.SetBounds(24, 80, 345, 140);
        tSource.SetBounds(389, 80, 345, 140);
        tVideos.SetBounds(24, 240, 345, 140);
        tSettings.SetBounds(389, 240, 345, 140);
        lblStatus.SetBounds(30, 400, 700, 24);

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
        Reveal.Register(back);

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
            Text = label, Left = 40, Top = y + 7, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        c.SetBounds(210, y, width, 32);
        p.Controls.Add(c);
        return y + 46;
    }

    void BuildSourcePage()
    {
        BuildPage(pageSource, "Capture source");
        int y = 100;
        y = AddRow(pageSource, y, "Record", cbSource);

        // Window picker and region button share the same row
        pageSource.Controls.Add(new Label
        {
            Text = "Details", Left = 40, Top = y + 5, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        cbWindow.SetBounds(210, y, 290, 32);
        btnRefresh.SetBounds(506, y, 34, 32);
        btnRegion.SetBounds(210, y, 330, 32);
        pageSource.Controls.AddRange(new Control[] { cbWindow, btnRefresh, btnRegion });
    }

    void BuildSettingsPage()
    {
        BuildPage(pageSettings, "Settings");
        int y = 90;
        y = AddRow(pageSettings, y, "Audio", cbAudio);
        y = AddRow(pageSettings, y, "Resolution", cbRes);
        y = AddRow(pageSettings, y, "Frame rate (FPS)", cbFps);
        y = AddRow(pageSettings, y, "Video codec", cbCodec);

        // Save location
        pageSettings.Controls.Add(new Label
        {
            Text = "Save to", Left = 40, Top = y + 5, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        txtFolder.SetBounds(210, y, 240, 32);
        btnBrowse.SetBounds(458, y, 82, 32);
        pageSettings.Controls.AddRange(new Control[] { txtFolder, btnBrowse });
        y += 38;
        lblFree.SetBounds(210, y, 330, 22);
        pageSettings.Controls.Add(lblFree);
        y += 32;

        foreach (var c in new[] { chkCursor, chkTray })
        {
            c.ForeColor = Color.White;
            c.BackColor = Color.Transparent;
            c.Left = 40; c.Top = y;
            pageSettings.Controls.Add(c);
            y += 32;
        }
    }

    void ShowPage(Panel target)
    {
        foreach (var p in new[] { home, pageSource, pageSettings })
            p.Visible = p == target;
        Reveal.Clear();
    }

    void UpdateSummary()
    {
        if (recording) return;
        string src = cbSource.SelectedIndex switch { 1 => "Region", 2 => "Window", _ => "Full screen" };
        string res = cbRes.SelectedIndex == 0 ? "Native" : (string)cbRes.SelectedItem;
        tRec.Title = "Record screen";
        tRec.Subtitle = $"{src}  •  {res}  •  {cbFps.SelectedItem} FPS  •  F9";
    }

    // ---------------------------- Capture source ----------------------------
    void UpdateSourceUi()
    {
        int s = cbSource.SelectedIndex;
        btnRegion.Visible = s == 1;
        cbWindow.Visible = btnRefresh.Visible = s == 2;
        if (s == 1) UpdateRegionText();
        if (s == 2) RefreshWindows();
    }

    void UpdateRegionText() =>
        btnRegion.Text = region.IsEmpty
            ? "Select region..."
            : $"Region {region.Width} x {region.Height}  (click to change)";

    void PickRegion()
    {
        bool wasVisible = Visible;
        Hide();
        Thread.Sleep(200); // let the window disappear completely
        using var f = new RegionForm();
        if (f.ShowDialog() == DialogResult.OK) region = f.Selected;
        if (wasVisible) { Show(); Activate(); }
        UpdateRegionText();
        UpdateSummary();
    }

    void RefreshWindows()
    {
        try
        {
            windows = Recorder.GetWindows()
                .Where(w => !string.IsNullOrWhiteSpace(w.Title))
                .OrderBy(w => w.Title)
                .ToList();
        }
        catch { windows = new(); }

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
            Description = "Choose where to save videos (any drive)",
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
            lblFree.Text = $"Drive {di.Name}  •  {di.AvailableFreeSpace / 1073741824.0:0.0} GB free";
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
                    case "codec": Sel(cbCodec); break;
                    case "cursor": chkCursor.Checked = v == "1"; break;
                    case "tray": chkTray.Checked = v == "1"; break;
                }
            }
        }
        catch { }
    }

    void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);
            File.WriteAllLines(settingsFile, new[]
            {
                $"folder={outDir}", $"audio={cbAudio.SelectedIndex}", $"res={cbRes.SelectedIndex}",
                $"fps={cbFps.SelectedIndex}", $"codec={cbCodec.SelectedIndex}",
                $"cursor={(chkCursor.Checked ? 1 : 0)}", $"tray={(chkTray.Checked ? 1 : 0)}"
            });
        }
        catch { }
    }

    // -------------------------------- Hotkey --------------------------------
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!RegisterHotKey(Handle, HOTKEY_ID, 0, VK_F9))
            lblStatus.Text = "Could not register F9 (another app is using it)";
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID) Toggle();
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        SaveSettings();
        Application.RemoveMessageFilter(revealFilter);
        UnregisterHotKey(Handle, HOTKEY_ID);
        if (recording) { try { rec?.Stop(); } catch { } }
        tray.Visible = false;
        tray.Dispose();
        base.OnFormClosing(e);
    }

    void Toggle()
    {
        if (!recording) Start(); else Stop();
    }

    // --------------------------- Recorder options ---------------------------
    // Returns null if something is missing (the reason is put in lblStatus)
    RecorderOptions BuildOptions()
    {
        var scr = Screen.PrimaryScreen.Bounds;
        RecordingSourceBase src;
        int srcW, srcH;

        switch (cbSource.SelectedIndex)
        {
            case 1: // Region
                if (region.IsEmpty) { lblStatus.Text = "No region selected. Open Capture source and pick one."; return null; }
                var d = DisplayRecordingSource.MainMonitor;
                d.SourceRect = new ScreenRect(region.X, region.Y, region.Width, region.Height);
                src = d; srcW = region.Width; srcH = region.Height;
                break;

            case 2: // Window
                if (cbWindow.SelectedIndex < 0 || cbWindow.SelectedIndex >= windows.Count)
                { lblStatus.Text = "No window selected. Open Capture source and pick one."; return null; }
                var win = windows[cbWindow.SelectedIndex];
                src = new WindowRecordingSource(win.Handle);
                if (GetWindowRect(win.Handle, out var r) && r.R > r.L && r.B > r.T)
                { srcW = r.R - r.L; srcH = r.B - r.T; }
                else { srcW = scr.Width; srcH = scr.Height; }
                break;

            default: // Full screen
                src = DisplayRecordingSource.MainMonitor;
                srcW = scr.Width; srcH = scr.Height;
                break;
        }

        // Output resolution: keep source aspect ratio, even numbers, downscale only
        int targetH = cbRes.SelectedIndex switch { 1 => 1080, 2 => 720, 3 => 480, _ => 0 };
        ScreenSize size = null;
        if (targetH > 0 && targetH < srcH)
        {
            int w = (int)Math.Round(srcW * (targetH / (double)srcH) / 2.0) * 2;
            size = new ScreenSize(w, targetH);
        }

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

        return new RecorderOptions
        {
            SourceOptions = new SourceOptions { RecordingSources = { src } },
            OutputOptions = new OutputOptions
            {
                RecorderMode = RecorderMode.Video,
                OutputFrameSize = size,          // null = keep source size
                Stretch = StretchMode.Uniform
            },
            AudioOptions = new AudioOptions
            {
                IsAudioEnabled = audioMode != 2,
                IsOutputDeviceEnabled = audioMode == 0 || audioMode == 1, // system audio (loopback)
                IsInputDeviceEnabled = audioMode == 1,                    // default microphone
                Bitrate = AudioBitrate.bitrate_128kbps,
                Channels = AudioChannels.Stereo
            },
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = fps,
                IsFixedFramerate = true,
                IsHardwareEncodingEnabled = true,   // GPU encoding -> near-zero CPU
                IsLowLatencyEnabled = true,
                IsMp4FastStartEnabled = true,
                Encoder = encoder,
                Quality = 70
            },
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = chkCursor.Checked
            }
        };
    }

    // ------------------------------ Start / Stop ------------------------------
    void Start()
    {
        try
        {
            var opts = BuildOptions();
            if (opts == null) { ShowPage(home); return; }

            Directory.CreateDirectory(outDir);
            string file = Path.Combine(outDir, $"ScreenRec_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            SaveSettings();

            rec = Recorder.CreateRecorder(opts);
            rec.OnRecordingComplete += (_, e) => BeginInvoke(() =>
            {
                lblStatus.Text = "Saved: " + Path.GetFileName(e.FilePath);
                CleanupRecorder();
                UpdateFreeSpace();
                tray.ShowBalloonTip(2000, "ScreenRec", "Saved: " + Path.GetFileName(e.FilePath), ToolTipIcon.Info);
            });
            rec.OnRecordingFailed += (_, e) => BeginInvoke(() =>
            {
                SetUiRecording(false);
                lblStatus.Text = "Error: " + e.Error + (cbCodec.SelectedIndex == 1 ? " (try H.264 instead)" : "");
                CleanupRecorder();
                RestoreFromTray();
            });

            rec.Record(file);

            sw.Restart();
            timer.Start();
            ShowPage(home);
            SetUiRecording(true);

            if (chkTray.Checked)
            {
                tray.Visible = true;
                Hide();
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Error: " + ex.Message + (cbCodec.SelectedIndex == 1 ? " (try H.264 instead)" : "");
            CleanupRecorder();
        }
    }

    void Stop()
    {
        timer.Stop();
        sw.Stop();
        SetUiRecording(false);
        lblStatus.Text = "Saving file...";
        try { rec?.Stop(); } catch (Exception ex) { lblStatus.Text = "Error: " + ex.Message; }
        RestoreFromTray();
    }

    void SetUiRecording(bool on)
    {
        recording = on;
        tSource.Enabled = tSettings.Enabled = !on;
        if (on)
        {
            tRec.Title = "Stop recording";
            tRec.Subtitle = "00:00:00  •  Press F9 to stop";
            tRec.Glyph = "\uE15B";
        }
        else
        {
            timer.Stop();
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

    void CleanupRecorder()
    {
        try { rec?.Dispose(); } catch { }
        rec = null;
        GC.Collect();
    }
}
