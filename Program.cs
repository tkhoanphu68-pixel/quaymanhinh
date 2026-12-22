using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenRecorderLib;

ApplicationConfiguration.Initialize();
Application.Run(new MainForm());

// ================================ Theme ================================
static class Theme
{
    public static readonly Color Bg      = Color.Black;
    public static readonly Color Accent  = Color.FromArgb(222, 38, 72);
    public static readonly Color Hover   = Color.FromArgb(40, 40, 40);
    public static readonly Color Field   = Color.FromArgb(32, 32, 32);
    public static readonly Color SubText = Color.FromArgb(175, 175, 175);
}

// ===================== Big tile (like Windows Settings) =====================
sealed class Tile : Control
{
    static readonly Font IconFont  = new("Segoe MDL2 Assets", 26f);
    static readonly Font TitleFont = new("Segoe UI", 13f);
    static readonly Font SubFont   = new("Segoe UI", 10f);

    string glyph = "", title = "", subtitle = "";
    bool hot, filled;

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
    protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool on = Enabled;

        Color back = filled
            ? (hot && on ? Color.FromArgb(205, 40, 72) : Color.FromArgb(170, 24, 52))
            : (hot && on ? Theme.Hover : Theme.Bg);
        using (var b = new SolidBrush(back)) g.FillRectangle(b, ClientRectangle);

        if (hot && on)
        {
            using var pen = new Pen(Color.FromArgb(150, 150, 150), 2);
            g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        }

        Color iconCol  = !on ? Color.FromArgb(90, 90, 90) : (filled ? Color.White : Theme.Accent);
        Color titleCol = !on ? Color.FromArgb(110, 110, 110) : Color.White;
        Color subCol   = !on ? Color.FromArgb(90, 90, 90) : (filled ? Color.FromArgb(240, 210, 215) : Theme.SubText);

        const TextFormatFlags F = TextFormatFlags.NoPadding | TextFormatFlags.Left | TextFormatFlags.Top;
        TextRenderer.DrawText(g, glyph, IconFont, new Rectangle(20, 22, 60, 56), iconCol, F);
        TextRenderer.DrawText(g, title, TitleFont, new Rectangle(90, 22, Width - 104, 30), titleCol,
            F | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, subtitle, SubFont, new Rectangle(90, 54, Width - 104, Height - 64), subCol,
            F | TextFormatFlags.WordBreak);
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

// ================================ Main form ================================
sealed class MainForm : Form
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    const int WM_HOTKEY = 0x0312;
    const int HOTKEY_ID = 1;
    const uint VK_F9 = 0x78;

    // ---- pages ----
    readonly Panel home = new();
    readonly Panel pageSource = new();
    readonly Panel pageSettings = new();

    // ---- home tiles ----
    readonly Tile tRec = new() { Glyph = "\uE714", Title = "Record screen", Filled = true };
    readonly Tile tSource = new() { Glyph = "\uE7F4", Title = "Capture source", Subtitle = "Full screen, region, window" };
    readonly Tile tVideos = new() { Glyph = "\uE8B7", Title = "Recordings", Subtitle = "View and open your videos" };
    readonly Tile tSettings = new() { Glyph = "\uE713", Title = "Settings", Subtitle = "Audio, resolution, FPS, codec" };
    readonly Label lblStatus = new() { Text = "Ready", AutoSize = false, ForeColor = Theme.SubText, BackColor = Color.Transparent };

    // ---- source page ----
    readonly ComboBox cbSource = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbWindow = new() { DropDownStyle = ComboBoxStyle.DropDownList, Visible = false };
    readonly Button btnRefresh = new() { Text = "\uE72C", Visible = false };
    readonly Button btnRegion = new() { Text = "Select region...", Visible = false };

    // ---- settings page ----
    readonly ComboBox cbAudio = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbRes   = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbFps   = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbCodec = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox txtFolder = new() { ReadOnly = true };
    readonly Button btnBrowse = new() { Text = "Browse..." };
    readonly Label lblFree = new() { AutoSize = false, ForeColor = Theme.SubText, BackColor = Color.Transparent };
    readonly CheckBox chkCursor = new() { Text = "Show mouse cursor", Checked = true, AutoSize = true };
    readonly CheckBox chkTray   = new() { Text = "Minimize to tray while recording", Checked = true, AutoSize = true };

    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "ScreenRec" };

    readonly string settingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenRec", "settings.txt");

    string outDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScreenRec");
    Rectangle region = Rectangle.Empty;
    List<RecordableWindow> windows = new();

    Recorder rec;
    Stopwatch sw = new();
    bool recording;

    public MainForm()
    {
        Text = "ScreenRec";
        BackColor = Theme.Bg;
        ForeColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(760, 450);
        Font = new Font("Segoe UI", 10f);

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
        ShowPage(home);

        // ---- events ----
        tRec.Click += (_, _) => Toggle();
        tSource.Click += (_, _) => ShowPage(pageSource);
        tSettings.Click += (_, _) => ShowPage(pageSettings);
        tVideos.Click += (_, _) => { Directory.CreateDirectory(outDir); Process.Start("explorer.exe", outDir); };
        btnBrowse.Click += (_, _) => BrowseFolder();
        btnRegion.Click += (_, _) => PickRegion();
        btnRefresh.Click += (_, _) => RefreshWindows();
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
    void BuildHome()
    {
        home.Dock = DockStyle.Fill;
        home.BackColor = Theme.Bg;

        home.Controls.Add(new Label
        {
            Text = "ScreenRec",
            Font = new Font("Segoe UI Light", 24f),
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(22, 16)
        });

        tRec.SetBounds(25, 84, 345, 140);
        tSource.SetBounds(390, 84, 345, 140);
        tVideos.SetBounds(25, 244, 345, 140);
        tSettings.SetBounds(390, 244, 345, 140);
        lblStatus.SetBounds(30, 405, 700, 24);

        home.Controls.AddRange(new Control[] { tRec, tSource, tVideos, tSettings, lblStatus });
        Controls.Add(home);
    }

    Panel BuildPage(Panel p, string title)
    {
        p.Dock = DockStyle.Fill;
        p.BackColor = Theme.Bg;
        p.Visible = false;

        var back = new Button
        {
            Text = "\uE72B",
            Font = new Font("Segoe MDL2 Assets", 14f),
            FlatStyle = FlatStyle.Flat,
            ForeColor = Color.White,
            BackColor = Theme.Bg,
            Bounds = new Rectangle(20, 18, 44, 40),
            TabStop = false
        };
        back.FlatAppearance.BorderSize = 0;
        back.FlatAppearance.MouseOverBackColor = Theme.Hover;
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
        return p;
    }

    static void StyleInput(Control c)
    {
        c.BackColor = Theme.Field;
        c.ForeColor = Color.White;
        if (c is ComboBox cb) cb.FlatStyle = FlatStyle.Flat;
        if (c is TextBox tb) tb.BorderStyle = BorderStyle.FixedSingle;
        if (c is Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 90);
            b.FlatAppearance.MouseOverBackColor = Theme.Hover;
        }
    }

    int AddRow(Panel p, int y, string label, Control c, int width = 330)
    {
        p.Controls.Add(new Label
        {
            Text = label, Left = 40, Top = y + 5, Width = 160,
            ForeColor = Color.White, BackColor = Color.Transparent
        });
        StyleInput(c);
        c.SetBounds(210, y, width, 28);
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
        StyleInput(cbWindow); StyleInput(btnRefresh); StyleInput(btnRegion);
        btnRefresh.Font = new Font("Segoe MDL2 Assets", 11f);
        cbWindow.SetBounds(210, y, 290, 28);
        btnRefresh.SetBounds(506, y - 1, 34, 30);
        btnRegion.SetBounds(210, y - 1, 330, 30);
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
        StyleInput(txtFolder); StyleInput(btnBrowse);
        txtFolder.SetBounds(210, y, 240, 28);
        btnBrowse.SetBounds(458, y - 1, 82, 30);
        pageSettings.Controls.AddRange(new Control[] { txtFolder, btnBrowse });
        y += 34;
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
        if (d.ShowDialog() != DialogResult.OK) return;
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
                void Sel(ComboBox c) { if (int.TryParse(v, out int i) && i >= 0 && i < c.Items.Count) c.SelectedIndex = i; }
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
