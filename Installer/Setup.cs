using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenRecSetup
{
    enum Mode { Install, Uninstall }

    // ============================== Entry point ==============================
    static class Program
    {
        public const string AppName = "ScreenRec";
        public static readonly string Num = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
        public static readonly string Ver = Num + " Re";
        public static bool Auto;   // started by the app's updater
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenRec";

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.AddMessageFilter(new RevealFilter());
            L.Use(L.SavedOrSystem());

            string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";

            if (mode == "/uninstall")
            {
                // Run from a temporary copy so the install folder (and this exe) can be deleted.
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string tmp = Path.Combine(Path.GetTempPath(), "ScreenRecUninstall_" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(Application.ExecutablePath, tmp, true);
                Process.Start(new ProcessStartInfo(tmp, "/uninstallrun \"" + dir + "\"") { UseShellExecute = false });
                return;
            }

            if (mode == "/uninstallrun" && args.Length > 1)
            {
                Application.Run(new SetupForm(Mode.Uninstall, args[1]));
                try
                {
                    Process.Start(new ProcessStartInfo("cmd.exe",
                        "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + Application.ExecutablePath + "\"")
                    { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
                }
                catch { }
                return;
            }

            Program.Auto = mode == "/update";
            // Explicit selection on every fresh install and update, with the
            // previously chosen language already highlighted. Cancel is inert.
            using (var picker = new LanguagePicker(L.Current, true))
            {
                if (picker.ShowDialog() != DialogResult.OK)
                {
                    if (Auto) ReopenAfterCancelledUpdate();
                    return;
                }
                L.Use(picker.SelectedCode);
            }
            Application.Run(new SetupForm(Mode.Install, null));
        }

        static void ReopenAfterCancelledUpdate()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    var dir = k == null ? null : k.GetValue("InstallLocation") as string;
                    if (string.IsNullOrWhiteSpace(dir)) return;
                    string exe = Path.Combine(dir, "ScreenRec.exe");
                    if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "--skip-auto-update") { WorkingDirectory = dir });
                }
            }
            catch { }
        }
    }

    // ================================ Helpers ================================
    static class Dpi
    {
        public static readonly float S = Calc();
        static float Calc() { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
        public static int P(int v) { return (int)Math.Round(v * S); }
        public static Rectangle R(int x, int y, int w, int h) { return new Rectangle(P(x), P(y), P(w), P(h)); }
    }

    static class Theme
    {
        public static readonly Color Bg = Color.Black;
        public static readonly Color Box = Color.FromArgb(43, 43, 43);

        // The black background must stay transparent (alpha 0) so the acrylic blur shows through.
        public static void FillBg(Graphics g, Rectangle r, Color c)
        {
            if (c.ToArgb() == Bg.ToArgb())
            {
                var old = g.CompositingMode;
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var b = new SolidBrush(Color.FromArgb(0, 0, 0, 0))) g.FillRectangle(b, r);
                g.CompositingMode = old;
            }
            else
            {
                using (var b = new SolidBrush(c)) g.FillRectangle(b, r);
            }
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
            if(!Hardware.Accelerated)return;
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
                var data = new WcaData { Attribute = 19, Data = ptr, SizeOfData = (UIntPtr)(uint)size };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            catch { }
            finally { Marshal.FreeHGlobal(ptr); }
        }
    }

    // ================================ Controls ================================
    sealed class Page : Panel
    {
        public Page() { DoubleBuffered = true; BackColor = Color.Black; Visible = false; }
    }

    // Flat button with hover / press states + Reveal light (also used for the caption buttons)
    sealed class RevealButton : Control
    {
        bool hot, pressed;
        public Color BaseColor = Color.Black;
        public Color? HoverColor;
        public Color? PressColor;
        public bool Glow = true;

        public RevealButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Reveal.Register(this, Dpi.P(90));
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { hot = pressed = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            bool on = Enabled;

            Color back = BaseColor;
            if (on && pressed)
                back = PressColor ?? Color.FromArgb(Math.Min(255, BaseColor.R + 40), Math.Min(255, BaseColor.G + 40), Math.Min(255, BaseColor.B + 40));
            else if (on && hot && HoverColor.HasValue)
                back = HoverColor.Value;
            Theme.FillBg(g, ClientRectangle, back);

            if (on && Glow && Reveal.Center(this) is Point p)
            {
                bool inside = ClientRectangle.Contains(p);
                if (inside && !pressed) Reveal.FillGlow(g, p, Dpi.P(90), 38);
                Reveal.BorderGlow(g, ClientRectangle, p, Dpi.P(90), inside ? 170 : 105, 1);
            }

            TextRenderer.DrawText(g, Text, Font, ClientRectangle,
                on ? Color.White : Color.FromArgb(95, 95, 95),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    // 22x22 check box (white 1px border, dark grey fill) exactly like the design
    sealed class CheckBoxEx : Control
    {
        static readonly Font TickFont = new Font("Segoe MDL2 Assets", 11f);
        bool on, hot;
        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return on; }
            set { if (on == value) return; on = value; Invalidate(); var h = CheckedChanged; if (h != null) h(this, EventArgs.Empty); }
        }

        public CheckBoxEx()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
            Reveal.Register(this, Dpi.P(40));
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Checked = !on; base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.FillBg(g, ClientRectangle, Theme.Box);
            using (var pen = new Pen(Color.White, 1))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            if (on)
                TextRenderer.DrawText(g, "\uE73E", TickFont, ClientRectangle, Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            if (hot && Reveal.Center(this) is Point p && ClientRectangle.Contains(p))
                Reveal.FillGlow(g, p, Dpi.P(40), 45);
        }
    }

    // Progress bar: white border, dark grey track, white fill that glides smoothly to its target
    sealed class ProgressBarEx : Control
    {
        float shown;
        int target;
        readonly Timer t = new Timer { Interval = 16 };
        public event Action<int> ShownChanged;
        public float Shown { get { return shown; } }

        public ProgressBarEx()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            t.Tick += delegate
            {
                float d = target - shown;
                if (Math.Abs(d) < 0.2f) { shown = target; t.Stop(); }
                else shown += d * 0.14f;
                Invalidate();
                var h = ShownChanged; if (h != null) h((int)Math.Round(shown));
            };
        }

        public int Value
        {
            get { return target; }
            set { target = Math.Max(0, Math.Min(100, value)); if (!t.Enabled) t.Start(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Theme.FillBg(g, ClientRectangle, Theme.Box);
            int inner = (int)((Width - 4) * shown / 100f);
            if (inner > 0)
                using (var b = new SolidBrush(Color.FromArgb(240, 240, 240)))
                    g.FillRectangle(b, 2, 2, inner, Height - 4);
            using (var pen = new Pen(Color.White, 1))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        protected override void Dispose(bool disposing) { if (disposing) t.Dispose(); base.Dispose(disposing); }
    }

    // Path field with the "v" drop-down cell
    sealed class PathBox : Control
    {
        static readonly Font ChevFont = new Font("Segoe MDL2 Assets", 8f);
        bool hot;
        DropList pop;
        long lastClose;
        public Func<List<string>> ItemsProvider;
        public event Action<int> ItemChosen;

        public PathBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            TabStop = false;
            Reveal.Register(this, Dpi.P(70));
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || pop != null || ItemsProvider == null) return;
            if (Environment.TickCount - lastClose < 250) return;   // the click that closed the list must not reopen it

            var items = ItemsProvider();
            int rowH = Dpi.P(28);
            var origin = PointToScreen(new Point(0, Height));
            var list = new DropList(items, new Rectangle(origin.X, origin.Y, Width, rowH * items.Count), rowH);
            pop = list;
            list.FormClosed += delegate
            {
                if (pop != list) return;          // may be raised more than once
                int chosen = list.Chosen;
                pop = null;
                lastClose = Environment.TickCount;
                Invalidate();
                if (chosen >= 0 && IsHandleCreated)
                    BeginInvoke((Action)delegate { var h = ItemChosen; if (h != null) h(chosen); });
            };
            list.Show(FindForm());
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int cell = Dpi.P(23);
            var left = new Rectangle(0, 0, Width - cell, Height);
            var right = new Rectangle(Width - cell, 0, cell, Height);
            Theme.FillBg(g, left, Color.FromArgb(12, 12, 12));
            Theme.FillBg(g, right, hot || pop != null ? Color.FromArgb(52, 52, 52) : Color.FromArgb(30, 30, 30));

            using (var pen = new Pen(Color.White, 1))
            {
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
                g.DrawLine(pen, Width - cell, 0, Width - cell, Height - 1);
            }

            TextRenderer.DrawText(g, Text, Font, new Rectangle(Dpi.P(8), 0, Width - cell - Dpi.P(12), Height),
                Color.FromArgb(205, 205, 205),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
            TextRenderer.DrawText(g, "\uE70D", ChevFont, right, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

            if (pop == null && Reveal.Center(this) is Point p)
                Reveal.BorderGlow(g, ClientRectangle, p, Dpi.P(70), 90, 1);
        }
    }

    // Pop-up list (acrylic, dark rows, light on hover)
    sealed class DropList : Form
    {
        static readonly Font ItemFont = new Font("Segoe UI", 9.5f);
        readonly List<string> items;
        readonly int rowH;
        int hover = -1;
        Point lastPt;
        public int Chosen = -1;

        public DropList(List<string> items, Rectangle bounds, int rowH)
        {
            this.items = items; this.rowH = rowH;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            BackColor = Color.Black;
            DoubleBuffered = true;
            KeyPreview = true;
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; cp.ExStyle |= 0x80; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Blur.Set(Handle, Blur.Acrylic, Color.Black, 0xCC);
        }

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
            if (!closing && IsHandleCreated) BeginInvoke((Action)CloseOnce);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int previous = hover;
            lastPt = e.Location;
            int i = e.Y / rowH;
            hover = (e.Y >= 0 && i < items.Count) ? i : -1;
            if (previous != hover && previous >= 0) Invalidate(new Rectangle(0, previous * rowH, Width, rowH));
            if (hover >= 0) Invalidate(new Rectangle(0, hover * rowH, Width, rowH));
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && hover >= 0) { Chosen = hover; CloseOnce(); }
            base.OnMouseClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) CloseOnce();
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            for (int i = 0; i < items.Count; i++)
            {
                var rc = new Rectangle(0, i * rowH, Width, rowH);
                if (!e.ClipRectangle.IntersectsWith(rc)) continue;
                if (i == hover)
                {
                    using (var b = new SolidBrush(Color.FromArgb(58, 58, 58))) g.FillRectangle(b, rc);
                    var saved = g.Save();
                    g.IntersectClip(rc);
                    Reveal.FillGlow(g, lastPt, Dpi.P(100), 36);
                    g.Restore(saved);
                }
                if (i == hover) Reveal.BorderGlow(g, rc, lastPt, Dpi.P(80), 170, 1);
                TextRenderer.DrawText(g, items[i], ItemFont, new Rectangle(Dpi.P(10), rc.Y, Width - Dpi.P(20), rowH), Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                    TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
            }
            using (var pen = new Pen(Color.FromArgb(90, 90, 90)))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    // ============================ Terms and license ============================
    sealed class TermsForm : Form
    {
        const string TermsText =
@"ScreenRec - Terms and License

1. License
ScreenRec is provided free of charge. You may install and use it on your own computers for personal or commercial purposes, and share the unmodified installer with others.

2. No warranty
ScreenRec is provided ""as is"", without warranty of any kind, express or implied, including but not limited to merchantability, fitness for a particular purpose and non-infringement.

3. Limitation of liability
In no event shall the authors be liable for any claim, damages or other liability arising from the use of, or inability to use, this software, including loss of data or recordings.

4. Privacy
ScreenRec works entirely on your computer. It does not collect, upload or share your recordings or personal data. Videos are saved only in the folder you choose in Settings.

5. Your responsibility
You are responsible for the content you record and for having the right to record it, including other people's voices, images, calls and copyrighted material.

6. Third-party components
ScreenRec uses ScreenRecorderLib and the .NET runtime, which are distributed under their own open-source licenses (MIT).

7. Uninstalling
You can remove ScreenRec at any time from Windows Settings > Apps, or by running Uninstall.exe in the installation folder. Videos you recorded are not deleted.";

        public TermsForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            DoubleBuffered = true;
            ClientSize = new Size(Dpi.P(540), Dpi.P(380));

            var box = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None, BackColor = Color.FromArgb(14, 14, 14), ForeColor = Color.FromArgb(215, 215, 215),
                Font = new Font("Segoe UI", 9.5f), Text = TermsText.Replace("\r\n", "\n").Replace("\n", "\r\n"),
                TabStop = false
            };
            box.SetBounds(Dpi.P(24), Dpi.P(64), Dpi.P(492), Dpi.P(240));
            Controls.Add(box);

            var close = new RevealButton
            {
                Text = L.T("Close"), Font = new Font("Segoe UI", 11f),
                HoverColor = Color.FromArgb(20, 20, 20), PressColor = Color.FromArgb(40, 40, 40)
            };
            close.SetBounds(Dpi.P(540 - 24 - 114), Dpi.P(380 - 24 - 43), Dpi.P(114), Dpi.P(43));
            close.Click += delegate { Close(); };
            Controls.Add(close);
            box.Select(0, 0);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!NativeBackdrop.TryMica(Handle)) Blur.Set(Handle, Blur.Acrylic, Color.Black, 0xCC);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, L.T("Terms and license"), new Font("Segoe UI Light", 16f),
                new Rectangle(Dpi.P(24), Dpi.P(14), Dpi.P(400), Dpi.P(40)), Color.White,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            base.OnPaint(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) Close();
            base.OnKeyDown(e);
        }
    }

    // ================================ Main window ================================
    sealed class SetupForm : Form
    {
        const int WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
        readonly WindowDrag drag;
        bool micaActive;

        // design size (px at 100%) and where the pages start
        const int W = 597, H = 225, PageTop = 70;

        readonly Mode mode;
        string installDir;
        readonly string defaultDir;

        readonly Image logo;
        readonly Font titleFont = new Font("Segoe UI Light", 18.5f);
        readonly Font verFont = new Font("Segoe UI", 7.5f);
        readonly Font bodyFont = new Font("Segoe UI", 10.5f);
        readonly Font btnFont = new Font("Segoe UI", 11f);

        readonly RevealButton btnMin = new RevealButton { Text = "\uE921", Font = new Font("Segoe MDL2 Assets", 9f) };
        readonly RevealButton btnClose = new RevealButton
        {
            Text = "\uE8BB", Font = new Font("Segoe MDL2 Assets", 9f), Glow = false,
            HoverColor = Color.FromArgb(232, 17, 35), PressColor = Color.FromArgb(241, 112, 122)
        };

        Page cur;
        readonly Timer slide = new Timer { Interval = 15 };
        int slideStep;
        Page slidePage;

        // install pages
        PathBox pathBox; Label hint1; CheckBoxEx chkAgree; RevealButton btnNext2, btnBack3;
        CheckBoxEx chkOpen;
        // shared
        ProgressBarEx bar; Label lblPct, lblStatus;
        Page pFirst, pTerms, pProgress, pDone, pConfirm;
        RevealButton btnExitProgress;
        bool working;
        bool languageSaved = true;
        int lastReported = -1;
        readonly Timer waitBar = new Timer { Interval = 60 };
        Page afterBar;

        public SetupForm(Mode mode, string uninstallDir)
        {
            this.mode = mode;
            drag = new WindowDrag(this, this);
            defaultDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ScreenRec");
            installDir = mode == Mode.Uninstall ? uninstallDir : (ExistingDir() ?? defaultDir);

            Text = L.T("ScreenRec Installer");
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            ForeColor = Color.White;
            DoubleBuffered = true;
            ClientSize = new Size(Dpi.P(W), Dpi.P(H));
            MaximizeBox = false;

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using (var s = asm.GetManifestResourceStream("logo.png")) if (s != null) logo = new Bitmap(s);
                using (var s = asm.GetManifestResourceStream("app.ico")) if (s != null) Icon = new Icon(s);
            }
            catch { }

            // caption buttons use Windows' own glyphs (Segoe MDL2 Assets: Minimize E921, Close E8BB)
            btnMin.SetBounds(Dpi.P(W - 92), 0, Dpi.P(46), Dpi.P(45));
            btnClose.SetBounds(Dpi.P(W - 46), 0, Dpi.P(46), Dpi.P(45));
            btnMin.Click += delegate { WindowState = FormWindowState.Minimized; };
            btnClose.Click += delegate { Close(); };
            Controls.Add(btnMin); Controls.Add(btnClose);

            if (mode == Mode.Install) BuildInstall(); else BuildUninstall();

            slide.Tick += SlideTick;
            waitBar.Tick += delegate
            {
                if (bar.Shown >= 99.5f)
                {
                    waitBar.Stop(); working = false; ShowPage(afterBar);
                    if (mode == Mode.Install && !languageSaved)
                        MessageBox.Show(this, L.T("Error:") + " language.txt", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    if (mode == Mode.Install && Program.Auto) Close();
                }
            };

            Activated += (_, _) => Reveal.Refresh();
            Deactivate += (_, _) => Reveal.Clear();
            ShowPage(pFirst);
        }

        // ------------------------------ layout helpers ------------------------------
        Page NewPage()
        {
            var p = new Page();
            p.SetBounds(0, Dpi.P(PageTop), Dpi.P(W), Dpi.P(H - PageTop));
            Controls.Add(p);
            return p;
        }

        void At(Control c, Page p, int x, int y, int w, int h)
        {
            c.SetBounds(Dpi.P(x), Dpi.P(y - PageTop), Dpi.P(w), Dpi.P(h));
            p.Controls.Add(c);
        }

        // text line whose vertical centre is cy (design coordinates)
        Label AddLabel(Page p, string text, int x, double cy, int w, int h = 22)
        {
            var l = new Label
            {
                Text = text, ForeColor = Color.White, BackColor = Color.Transparent, Font = bodyFont,
                AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
            At(l, p, x, (int)Math.Round(cy - h / 2.0), w, h);
            return l;
        }

        RevealButton AddButton(Page p, string text, int x)
        {
            var b = new RevealButton
            {
                Text = text, Font = btnFont,
                HoverColor = Color.FromArgb(20, 20, 20), PressColor = Color.FromArgb(40, 40, 40)
            };
            At(b, p, x, 165, 114, 43);
            return b;
        }

        // ---------------------------------- install ----------------------------------
        void BuildInstall()
        {
            // Page 1: welcome + location
            pFirst = NewPage();
            string old = InstalledVersion();
            AddLabel(pFirst, old == null ? L.T("Welcome to ScreenRec Installer") : L.T("Update") + " ScreenRec " + old + "  \u2192  " + Program.Num + " Re", 97, 86, 420);
            AddLabel(pFirst, L.T("Installation location:"), 97, 136, 140, 24);
            pathBox = new PathBox { Font = new Font("Segoe UI", 9f), Text = installDir };
            At(pathBox, pFirst, 238, 124, 274, 24);
            pathBox.Enabled = old == null;
            pathBox.ItemsProvider = delegate
            {
                var list = new List<string> { defaultDir };
                string ex = ExistingDir();
                if (ex != null && !string.Equals(ex, defaultDir, StringComparison.OrdinalIgnoreCase)) list.Add(ex);
                list.Add(L.T("Browse..."));
                return list;
            };
            pathBox.ItemChosen += delegate (int i)
            {
                var list = pathBox.ItemsProvider();
                if (i == list.Count - 1)
                {
                    using (var d = new FolderBrowserDialog { Description = L.T("Choose where to install ScreenRec") })
                    {
                        if (d.ShowDialog(this) == DialogResult.OK)
                        {
                            string sel = d.SelectedPath;
                            pathBox.Text = string.Equals(Path.GetFileName(sel.TrimEnd('\\')), "ScreenRec", StringComparison.OrdinalIgnoreCase)
                                ? sel : Path.Combine(sel, "ScreenRec");
                        }
                    }
                }
                else pathBox.Text = list[i];
            };
            hint1 = AddLabel(pFirst, L.T("Click \u201Cnext\u201D to begin the installer"), 97, 188, 360);
            var next1 = AddButton(pFirst, old == null ? L.T("Next") : L.T("Update"), 464);
            if (old != null) hint1.Text = L.T("Your settings and videos are kept.");
            next1.Click += delegate
            {
                string p = (pathBox.Text ?? "").Trim();
                bool ok = false;
                try { ok = p.Length > 3 && Path.IsPathRooted(p) && Path.GetFullPath(p).Length > 3; } catch { }
                if (!ok)
                {
                    hint1.Text = L.T("Please choose a valid folder.");
                    hint1.ForeColor = Color.FromArgb(255, 130, 130);
                    return;
                }
                installDir = Path.GetFullPath(p);
                hint1.Text = L.T("Click \u201Cnext\u201D to begin the installer");
                hint1.ForeColor = Color.White;
                if (old != null) StartInstall(); else ShowPage(pTerms);
            };

            // Page 2: terms
            pTerms = NewPage();
            chkAgree = new CheckBoxEx();
            At(chkAgree, pTerms, 104, 88, 22, 22);
            var agree = AddLabel(pTerms, L.T("I have read, understood, and agreed to the software's terms and license."), 153, 99, 360, 40);
            agree.Cursor = Cursors.Hand;
            agree.Click += delegate { chkAgree.Checked = !chkAgree.Checked; };
            var link = AddLabel(pTerms, L.T("You can read the terms and license here."), 153, 137.5, 300, 24);
            link.Font = new Font(bodyFont, FontStyle.Underline);
            link.Cursor = Cursors.Hand;
            link.Click += delegate { using (var t = new TermsForm()) t.ShowDialog(this); };
            AddLabel(pTerms, L.T("Click \u201Cnext\u201D to begin the installer"), 97, 188, 228);
            AddButton(pTerms, L.T("Back"), 331).Click += delegate { ShowPage(pFirst); };
            btnNext2 = AddButton(pTerms, L.T("Next"), 464);
            btnNext2.Enabled = false;
            chkAgree.CheckedChanged += delegate { btnNext2.Enabled = chkAgree.Checked; };
            btnNext2.Click += delegate { StartInstall(); };

            // Page 3: progress
            pProgress = NewPage();
            BuildProgress(pProgress, L.T("Installing..."));
            btnBack3 = AddButton(pProgress, L.T("Next"), 464);
            btnBack3.Enabled = false;
            btnBack3.Click += delegate { ShowPage(pFirst); };

            // Page 4: done
            pDone = NewPage();
            AddLabel(pDone, L.T("Thank you for trusting, downloading, and using the ScreenRec."), 97, 96, 365, 38);
            chkOpen = new CheckBoxEx { Checked = true };
            At(chkOpen, pDone, 98, 131, 22, 22);
            var open = AddLabel(pDone, L.T("Open after exiting the installer"), 136, 142, 320);
            open.Cursor = Cursors.Hand;
            open.Click += delegate { chkOpen.Checked = !chkOpen.Checked; };
            var exit4 = AddButton(pDone, L.T("Exit"), 464);
            exit4.Click += delegate { Close(); };
        }

        static string InstalledVersion()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(Program.UninstallKey)) return k == null ? null : k.GetValue("DisplayVersion") as string; }
            catch { return null; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (Program.Auto) StartInstall();
        }

        void BuildProgress(Page p, string status)
        {
            bar = new ProgressBarEx();
            At(bar, p, 98, 91, 366, 22);
            lblPct = AddLabel(p, "0%", 476, 102, 50, 22);
            lblStatus = AddLabel(p, status, 97, 146, 380);
            bar.ShownChanged += delegate (int v) { lblPct.Text = v + "%"; };
        }

        void StartInstall()
        {
            working = true;
            btnBack3.Enabled = false;
            btnBack3.Text = L.T("Next");
            lblStatus.ForeColor = Color.White;
            lblStatus.Text = L.T("Installing...");
            lastReported = -1;
            ShowPage(pProgress);

            string dir = installDir;
            var th = new System.Threading.Thread(delegate ()
            {
                try
                {
                    DoInstall(dir);
                    languageSaved = L.Save(L.Current);
                    BeginInvoke((Action)delegate { afterBar = pDone; waitBar.Start(); });
                }
                catch (Exception ex)
                {
                    string msg = ex.Message;
                    BeginInvoke((Action)delegate
                    {
                        working = false;
                        bar.Value = 0;
                        lblStatus.ForeColor = Color.FromArgb(255, 130, 130);
                        lblStatus.Text = L.T("Error:") + " " + msg;
                        btnBack3.Text = L.T("Back");
                        btnBack3.Enabled = true;
                    });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void Report(int v)
        {
            if (v == lastReported) return;
            lastReported = v;
            try { BeginInvoke((Action)delegate { bar.Value = v; }); } catch { }
        }

        void DoInstall(string dir)
        {
            System.Threading.Mutex busy;
            if (System.Threading.Mutex.TryOpenExisting("ScreenRecRecording", out busy))
            {
                busy.Dispose();
                throw new InvalidOperationException("ScreenRec is recording. Stop it and try again.");
            }
            KillApp();
            Directory.CreateDirectory(dir);

            // make sure we can write here (clear message instead of a half install)
            string probe = Path.Combine(dir, ".write_test");
            try { File.WriteAllText(probe, "x"); File.Delete(probe); }
            catch (Exception) { throw new InvalidOperationException("Cannot write to this folder. Choose another location."); }

            long zipStart, zipLen;
            if (!TryGetPayload(out zipStart, out zipLen))
                throw new InvalidOperationException("The installer package is incomplete (payload missing).");

            byte[] zipBytes = new byte[zipLen];
            using (var fs = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                fs.Seek(zipStart, SeekOrigin.Begin);
                int off = 0;
                while (off < zipBytes.Length)
                {
                    int n = fs.Read(zipBytes, off, zipBytes.Length - off);
                    if (n <= 0) throw new EndOfStreamException();
                    off += n;
                }
            }

            using (var rs = new MemoryStream(zipBytes, false))
            using (var zip = new ZipArchive(rs, ZipArchiveMode.Read))
            {
                long total = 0;
                foreach (var en in zip.Entries) total += en.Length;
                if (total < 1) total = 1;
                long done = 0;
                byte[] buf = new byte[81920];
                string root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";

                foreach (var en in zip.Entries)
                {
                    string rel = en.FullName.Replace('/', '\\');
                    if (rel.Length == 0) continue;
                    string dest = Path.GetFullPath(Path.Combine(dir, rel));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // zip-slip guard
                    if (rel.EndsWith("\\")) { Directory.CreateDirectory(dest); continue; }

                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (var src = en.Open())
                    using (var dst = File.Create(dest))
                    {
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            dst.Write(buf, 0, n);
                            done += n;
                            Report((int)(done * 92 / total));
                        }
                    }
                }
            }
            zipBytes = null;

            // the uninstaller is this same exe
            string uninstaller = Path.Combine(dir, "Uninstall.exe");
            if (!string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(uninstaller), StringComparison.OrdinalIgnoreCase))
            {
                if (!File.Exists(uninstaller)) CopyStub(Application.ExecutablePath, uninstaller);
            }
            Report(94);

            CreateShortcut(Path.Combine(dir, "ScreenRec.exe"), dir);
            AgentSetup.Configure(dir,AgentSetup.Enabled);
            Report(97);

            long bytes = 0;
            try { foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) bytes += new FileInfo(f).Length; } catch { }
            using (var k = Registry.CurrentUser.CreateSubKey(Program.UninstallKey))
            {
                k.SetValue("DisplayName", "ScreenRec");
                k.SetValue("DisplayVersion", Program.Num);
                k.SetValue("Publisher", "FluxCM");
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", Path.Combine(dir, "ScreenRec.exe"));
                k.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(bytes / 1024), RegistryValueKind.DWord);
            }
            Report(100);
        }

        // --------------------------------- uninstall ---------------------------------
        void BuildUninstall()
        {
            pFirst = NewPage();
            AddLabel(pFirst, L.T("Welcome to ScreenRec Installer"), 97, 111, 420);
            AddLabel(pFirst, L.T("Click \u201Cnext\u201D to begin the installer"), 97, 143.5, 360);
            var next = AddButton(pFirst, L.T("Next"), 464);
            next.Click += delegate { ShowPage(pConfirm); };

            pConfirm = NewPage();
            AddLabel(pConfirm, L.T("Are you sure you want to uninstall?"), 97, 89, 380);
            AddButton(pConfirm, L.T("Back"), 210).Click += delegate { ShowPage(pFirst); };
            var yes = AddButton(pConfirm, L.T("Yes"), 331);
            var exit2 = AddButton(pConfirm, L.T("Exit"), 464);
            exit2.Click += delegate { Close(); };
            yes.Click += delegate { StartUninstall(); };

            pProgress = NewPage();
            BuildProgress(pProgress, L.T("Uninstalling..."));
            btnExitProgress = AddButton(pProgress, L.T("Exit"), 464);
            btnExitProgress.Enabled = false;
            btnExitProgress.Click += delegate { Close(); };

            pDone = NewPage();
            AddLabel(pDone, L.T("The application has been successfully uninstalled!"), 97, 92, 460, 24);
            var exit4 = AddButton(pDone, L.T("Exit"), 464);
            exit4.Click += delegate { Close(); };
        }

        void StartUninstall()
        {
            working = true;
            lastReported = -1;
            ShowPage(pProgress);
            string dir = installDir;
            var th = new System.Threading.Thread(delegate ()
            {
                try
                {
                    DoUninstall(dir);
                    BeginInvoke((Action)delegate { afterBar = pDone; waitBar.Start(); });
                }
                catch (Exception ex)
                {
                    string msg = ex.Message;
                    BeginInvoke((Action)delegate
                    {
                        working = false;
                        lblStatus.ForeColor = Color.FromArgb(255, 130, 130);
                        lblStatus.Text = L.T("Error:") + " " + msg;
                        btnExitProgress.Enabled = true;
                    });
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        void DoUninstall(string dir)
        {
            if(System.Threading.Mutex.TryOpenExisting("ScreenRecRecording",out var active)){active.Dispose();throw new IOException("Stop recording first.");}
            AgentSetup.Configure(dir,false,true);
            KillApp();
            Report(5);

            if (Directory.Exists(dir))
            {
                string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    try { File.SetAttributes(files[i], FileAttributes.Normal); File.Delete(files[i]); } catch { }
                    Report(5 + (int)(85L * (i + 1) / Math.Max(1, files.Length)));
                }
                try { Directory.Delete(dir, true); } catch { }
            }

            try { File.Delete(ShortcutPath()); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(Program.UninstallKey, false); } catch { }
            try
            {
                string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec");
                if (Directory.Exists(settings)) Directory.Delete(settings, true);
            }
            catch { }
            Report(100);
        }

        // ------------------------------ shared helpers ------------------------------
        // Payload layout appended to the end of this exe:  [exe][payload.zip][int64 zipLength][int64 magic]
        const long Magic = 0x53435245435A4950;

        static bool TryGetPayload(out long zipStart, out long zipLen)
        {
            zipStart = 0; zipLen = 0;
            try
            {
                using (var fs = new FileStream(Application.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    // search the tail: a digital signature may follow the payload footer
                    var tail = new byte[(int)Math.Min(65536, fs.Length)];
                    fs.Seek(-tail.Length, SeekOrigin.End);
                    int got = 0, n;
                    while (got < tail.Length && (n = fs.Read(tail, got, tail.Length - got)) > 0) got += n;
                    for (int i = got - 8; i >= 8; i--)
                    {
                        if (BitConverter.ToInt64(tail, i) != Magic) continue;
                        long len = BitConverter.ToInt64(tail, i - 8);
                        long footer = fs.Length - got + i - 8;
                        if (len <= 0 || len > footer || len > int.MaxValue) continue;
                        zipLen = len; zipStart = footer - len;
                        return true;
                    }
                    return false;
                }
            }
            catch { return false; }
        }

        // copy only the program itself (without the big payload) -> Uninstall.exe stays tiny
        static void CopyStub(string src, string dest)
        {
            long zipStart, zipLen;
            long stubLen = TryGetPayload(out zipStart, out zipLen) ? zipStart : -1;
            using (var i = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var o = File.Create(dest))
            {
                long remaining = stubLen >= 0 ? stubLen : i.Length;
                byte[] buf = new byte[81920];
                while (remaining > 0)
                {
                    int n = i.Read(buf, 0, (int)Math.Min(buf.Length, remaining));
                    if (n <= 0) break;
                    o.Write(buf, 0, n);
                    remaining -= n;
                }
            }
        }

        static string ExistingDir()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Program.UninstallKey))
                {
                    var v = k == null ? null : k.GetValue("InstallLocation") as string;
                    return string.IsNullOrEmpty(v) ? null : v;
                }
            }
            catch { return null; }
        }

        static string ShortcutPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ScreenRec.lnk");
        }

        static void CreateShortcut(string target, string workDir)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { ShortcutPath() });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "ScreenRec" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
            }
            catch { }
        }

        static void KillApp()
        {
            foreach (var p in Process.GetProcessesByName("ScreenRec"))
            {
                try
                {
                    if (!p.CloseMainWindow() || !p.WaitForExit(1500)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch { }
            }
        }

        // ------------------------------ page transition ------------------------------
        void ShowPage(Page p)
        {
            if (cur != null && cur != p) cur.Visible = false;
            cur = p;
            p.Left = Dpi.P(36);
            p.Visible = true;
            p.BringToFront();
            btnMin.BringToFront(); btnClose.BringToFront();
            slidePage = p; slideStep = 0;
            slide.Start();
            Reveal.Refresh();
        }

        void SlideTick(object s, EventArgs e)
        {
            slideStep++;
            double t = Math.Min(1.0, slideStep / 12.0);
            double ease = 1 - Math.Pow(1 - t, 3);                  // ease-out
            int x = (int)Math.Round(Dpi.P(36) * (1 - ease));
            if (x == 0) slide.Stop();
            if (x == slidePage.Left) return;
            slidePage.Left = x;
            Reveal.Refresh();
        }

        // ---------------------------- window chrome ----------------------------
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= 0x20000 | 0x80000;   // WS_MINIMIZEBOX | WS_SYSMENU (taskbar minimize works)
                cp.ClassStyle |= 0x20000;        // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            micaActive = NativeBackdrop.TryMica(Handle);
            if (!micaActive) Blur.Set(Handle, Blur.Acrylic, Color.Black, 0xCC);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ENTERSIZEMOVE) Reveal.Pause();
            else if (m.Msg == WM_EXITSIZEMOVE) Reveal.Resume();
            base.WndProc(ref m);
            if (m.Msg == 0x031E && NativeBackdrop.SupportsMica && IsHandleCreated)
            {
                micaActive = NativeBackdrop.TryMica(Handle);
                if (!micaActive) Blur.Set(Handle, Blur.Acrylic, Color.Black, 0xCC);
                Invalidate(true);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.Y < Dpi.P(PageTop))
            {
                drag.Begin(e.Location);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason != CloseReason.WindowsShutDown)
            {
                if (working)
                {
                    e.Cancel = true;
                    MessageBox.Show(this, "Please wait until the current step finishes.", Text);
                }
                else if (!Program.Auto && MessageBox.Show(this, "Are you sure you want to exit the installer?", Text,
                             MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    e.Cancel = true;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (mode == Mode.Install && (Program.Auto && !working && lastReported == 100 || cur == pDone && chkOpen.Checked))
                try { Process.Start(new ProcessStartInfo(Path.Combine(installDir, "ScreenRec.exe")) { WorkingDirectory = installDir }); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            if (logo != null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logo, Dpi.R(0, 0, 80, 80));
            }
            const TextFormatFlags F = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, L.T("ScreenRec Installer"), titleFont, Dpi.R(98, 21, 380, 36), Color.White, F);
            TextRenderer.DrawText(g, Program.Ver, verFont, Dpi.R(15, 200, 120, 16), Color.FromArgb(133, 133, 133), F);
        }
    }
}
