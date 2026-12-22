using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenRecorderLib;

ApplicationConfiguration.Initialize();
Application.Run(new MainForm());

// ======================= Cửa sổ kéo chọn vùng quay =======================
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
        // Kích thước chẵn để mã hóa video không lỗi
        Selected = new Rectangle(rect.X & ~1, rect.Y & ~1, rect.Width & ~1, rect.Height & ~1);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.DrawString("Kéo chuột để chọn vùng quay  •  Esc để hủy",
            Font, Brushes.White, 20, 20);
        if (rect.IsEmpty) return;
        e.Graphics.FillRectangle(Brushes.White, rect);
        using var pen = new Pen(Color.Red, 2);
        e.Graphics.DrawRectangle(pen, rect);
        e.Graphics.DrawString($"{rect.Width} x {rect.Height}", Font, Brushes.Yellow, rect.X + 4, rect.Y + 4);
    }
}

// ============================== Cửa sổ chính ==============================
sealed class MainForm : Form
{
    // ---- Hotkey F9: bắt đầu / dừng quay (hoạt động cả khi cửa sổ đang ẩn) ----
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    const int WM_HOTKEY = 0x0312;
    const int HOTKEY_ID = 1;
    const uint VK_F9 = 0x78;

    readonly ComboBox cbSource = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbWindow = new() { DropDownStyle = ComboBoxStyle.DropDownList, Visible = false };
    readonly Button btnRefresh = new() { Text = "↻", Visible = false };
    readonly Button btnRegion = new() { Text = "Chọn vùng...", Visible = false };
    readonly ComboBox cbAudio = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbRes   = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbFps   = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbCodec = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox txtFolder = new() { ReadOnly = true };
    readonly Button btnBrowse = new() { Text = "Chọn..." };
    readonly Label lblFree = new() { AutoSize = false, Height = 20, ForeColor = Color.DimGray };
    readonly CheckBox chkCursor = new() { Text = "Hiện con trỏ chuột", Checked = true, AutoSize = true };
    readonly CheckBox chkTray   = new() { Text = "Thu nhỏ xuống khay khi quay", Checked = true, AutoSize = true };
    readonly Button btnRec = new() { Text = "● Bắt đầu quay (F9)", Height = 42 };
    readonly Button btnFolder = new() { Text = "Mở thư mục video", Height = 28 };
    readonly Label lblStatus = new() { Text = "Sẵn sàng", AutoSize = false, Height = 22, TextAlign = ContentAlignment.MiddleLeft };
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
        Text = "ScreenRec – Quay màn hình siêu nhẹ";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(360, 490);
        Font = new Font("Segoe UI", 9.5f);

        cbSource.Items.AddRange(new object[] { "Toàn màn hình", "Một vùng (kéo chọn)", "Một cửa sổ" });
        cbSource.SelectedIndex = 0;
        cbAudio.Items.AddRange(new object[]
        {
            "Chỉ âm thanh hệ thống",
            "Âm thanh hệ thống + Micro",
            "Không ghi âm thanh"
        });
        cbAudio.SelectedIndex = 0;
        cbRes.Items.AddRange(new object[] { "Gốc (native)", "1080p", "720p", "480p" });
        cbRes.SelectedIndex = 0;
        cbFps.Items.AddRange(new object[] { "24", "30", "60" });
        cbFps.SelectedIndex = 1;
        cbCodec.Items.AddRange(new object[] { "H.264 (tương thích tốt)", "HEVC / H.265 (file nhỏ hơn)" });
        cbCodec.SelectedIndex = 0;

        int y = 15;
        void Row(string label, Control c)
        {
            Controls.Add(new Label { Text = label, Left = 15, Top = y + 4, Width = 100 });
            c.Left = 120; c.Top = y; c.Width = 225;
            Controls.Add(c);
            y += 36;
        }
        Row("Nguồn quay:", cbSource);

        // Hàng chi tiết: chọn cửa sổ hoặc chọn vùng (cùng một vị trí)
        Controls.Add(new Label { Text = "Chi tiết:", Left = 15, Top = y + 4, Width = 100 });
        cbWindow.SetBounds(120, y, 195, 28);
        btnRefresh.SetBounds(319, y - 1, 26, 28);
        btnRegion.SetBounds(120, y - 1, 225, 28);
        Controls.Add(cbWindow); Controls.Add(btnRefresh); Controls.Add(btnRegion);
        y += 36;

        Row("Âm thanh:", cbAudio);
        Row("Độ phân giải:", cbRes);
        Row("FPS:", cbFps);
        Row("Codec:", cbCodec);

        Controls.Add(new Label { Text = "Lưu vào:", Left = 15, Top = y + 4, Width = 100 });
        txtFolder.SetBounds(120, y, 160, 28);
        btnBrowse.SetBounds(285, y - 1, 60, 28);
        Controls.Add(txtFolder); Controls.Add(btnBrowse);
        y += 32;
        lblFree.SetBounds(120, y, 225, 20); Controls.Add(lblFree);
        y += 26;

        chkCursor.Left = 15; chkCursor.Top = y; Controls.Add(chkCursor); y += 28;
        chkTray.Left = 15;   chkTray.Top = y;   Controls.Add(chkTray);   y += 38;

        btnRec.SetBounds(15, y, 330, 42);
        btnRec.BackColor = Color.FromArgb(220, 53, 69); btnRec.ForeColor = Color.White;
        btnRec.FlatStyle = FlatStyle.Flat; btnRec.FlatAppearance.BorderSize = 0;
        btnRec.Font = new Font(Font, FontStyle.Bold);
        Controls.Add(btnRec); y += 50;

        btnFolder.SetBounds(15, y, 330, 28); Controls.Add(btnFolder); y += 36;
        lblStatus.SetBounds(15, y, 330, 22); Controls.Add(lblStatus);

        // ---- Sự kiện ----
        btnRec.Click += (_, _) => Toggle();
        btnFolder.Click += (_, _) => { Directory.CreateDirectory(outDir); Process.Start("explorer.exe", outDir); };
        btnBrowse.Click += (_, _) => BrowseFolder();
        btnRegion.Click += (_, _) => PickRegion();
        btnRefresh.Click += (_, _) => RefreshWindows();
        cbSource.SelectedIndexChanged += (_, _) => UpdateSourceUi();
        timer.Tick += (_, _) => lblStatus.Text = $"● Đang quay  {sw.Elapsed:hh\\:mm\\:ss}";

        tray.Visible = false;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Hiện cửa sổ", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Dừng quay", null, (_, _) => { if (recording) Toggle(); });
        menu.Items.Add("Thoát", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;

        LoadSettings();
        txtFolder.Text = outDir;
        UpdateFreeSpace();
        UpdateSourceUi();
    }

    // ---------------------------- Nguồn quay ----------------------------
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
            ? "Chọn vùng..."
            : $"Vùng {region.Width}x{region.Height} (bấm để chọn lại)";

    void PickRegion()
    {
        bool wasVisible = Visible;
        Hide();
        Thread.Sleep(200); // chờ cửa sổ ẩn hẳn
        using var f = new RegionForm();
        if (f.ShowDialog() == DialogResult.OK) region = f.Selected;
        if (wasVisible) { Show(); Activate(); }
        UpdateRegionText();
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

    // ----------------------- Thư mục lưu + ổ đĩa -----------------------
    void BrowseFolder()
    {
        using var d = new FolderBrowserDialog
        {
            Description = "Chọn thư mục lưu video (có thể chọn ổ khác)",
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
            lblFree.Text = $"Ổ {di.Name} còn trống {di.AvailableFreeSpace / 1073741824.0:0.0} GB";
        }
        catch { lblFree.Text = ""; }
    }

    // ---------------------------- Cài đặt ----------------------------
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

    // ----------------------------- Hotkey -----------------------------
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!RegisterHotKey(Handle, HOTKEY_ID, 0, VK_F9))
            lblStatus.Text = "Không đăng ký được phím F9 (đang bị app khác dùng)";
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

    // ------------------------- Tạo cấu hình quay -------------------------
    // Trả về null nếu thiếu lựa chọn (và đặt thông báo vào lblStatus)
    RecorderOptions BuildOptions()
    {
        var scr = Screen.PrimaryScreen.Bounds;
        RecordingSourceBase src;
        int srcW, srcH;

        switch (cbSource.SelectedIndex)
        {
            case 1: // Một vùng
                if (region.IsEmpty) { lblStatus.Text = "Chưa chọn vùng quay"; return null; }
                var d = DisplayRecordingSource.MainMonitor;
                d.SourceRect = new ScreenRect(region.X, region.Y, region.Width, region.Height);
                src = d; srcW = region.Width; srcH = region.Height;
                break;

            case 2: // Một cửa sổ
                if (cbWindow.SelectedIndex < 0 || cbWindow.SelectedIndex >= windows.Count)
                { lblStatus.Text = "Chưa chọn cửa sổ để quay"; return null; }
                var win = windows[cbWindow.SelectedIndex];
                src = new WindowRecordingSource(win.Handle);
                if (GetWindowRect(win.Handle, out var r) && r.R > r.L && r.B > r.T)
                { srcW = r.R - r.L; srcH = r.B - r.T; }
                else { srcW = scr.Width; srcH = scr.Height; }
                break;

            default: // Toàn màn hình
                src = DisplayRecordingSource.MainMonitor;
                srcW = scr.Width; srcH = scr.Height;
                break;
        }

        // Độ phân giải đầu ra (giữ tỉ lệ nguồn, số chẵn; chỉ thu nhỏ, không phóng to)
        int targetH = cbRes.SelectedIndex switch { 1 => 1080, 2 => 720, 3 => 480, _ => 0 };
        ScreenSize size = null;
        if (targetH > 0 && targetH < srcH)
        {
            int w = (int)Math.Round(srcW * (targetH / (double)srcH) / 2.0) * 2;
            size = new ScreenSize(w, targetH);
        }

        int fps = int.Parse((string)cbFps.SelectedItem);
        int audioMode = cbAudio.SelectedIndex; // 0 = hệ thống, 1 = hệ thống + mic, 2 = không

        VideoEncoderBase encoder = cbCodec.SelectedIndex == 1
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
                OutputFrameSize = size,          // null = giữ nguyên kích thước nguồn
                Stretch = StretchMode.Uniform
            },
            AudioOptions = new AudioOptions
            {
                IsAudioEnabled = audioMode != 2,
                IsOutputDeviceEnabled = audioMode == 0 || audioMode == 1, // âm thanh hệ thống (loopback)
                IsInputDeviceEnabled = audioMode == 1,                    // micro mặc định
                Bitrate = AudioBitrate.bitrate_128kbps,
                Channels = AudioChannels.Stereo
            },
            VideoEncoderOptions = new VideoEncoderOptions
            {
                Framerate = fps,
                IsFixedFramerate = true,
                IsHardwareEncodingEnabled = true,   // mã hóa bằng GPU -> CPU gần như 0%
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

    void Start()
    {
        try
        {
            var opts = BuildOptions();
            if (opts == null) return;

            Directory.CreateDirectory(outDir);
            string file = Path.Combine(outDir, $"ScreenRec_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");
            SaveSettings();

            rec = Recorder.CreateRecorder(opts);
            rec.OnRecordingComplete += (_, e) => BeginInvoke(() =>
            {
                lblStatus.Text = "Đã lưu: " + Path.GetFileName(e.FilePath);
                CleanupRecorder();
                UpdateFreeSpace();
                tray.ShowBalloonTip(2000, "ScreenRec", "Đã lưu: " + Path.GetFileName(e.FilePath), ToolTipIcon.Info);
            });
            rec.OnRecordingFailed += (_, e) => BeginInvoke(() =>
            {
                SetUiRecording(false);
                lblStatus.Text = "Lỗi: " + e.Error + (cbCodec.SelectedIndex == 1 ? " (thử chọn H.264)" : "");
                CleanupRecorder();
                RestoreFromTray();
            });

            rec.Record(file);

            sw.Restart();
            timer.Start();
            SetUiRecording(true);

            if (chkTray.Checked)
            {
                tray.Visible = true;
                Hide();
            }
        }
        catch (Exception ex)
        {
            lblStatus.Text = "Lỗi: " + ex.Message + (cbCodec.SelectedIndex == 1 ? " (thử chọn H.264)" : "");
            CleanupRecorder();
        }
    }

    void Stop()
    {
        timer.Stop();
        sw.Stop();
        SetUiRecording(false);
        lblStatus.Text = "Đang lưu file...";
        try { rec?.Stop(); } catch (Exception ex) { lblStatus.Text = "Lỗi: " + ex.Message; }
        RestoreFromTray();
    }

    void SetUiRecording(bool on)
    {
        recording = on;
        foreach (Control c in new Control[]
        {
            cbSource, cbWindow, btnRefresh, btnRegion, cbAudio, cbRes, cbFps, cbCodec,
            btnBrowse, chkCursor, chkTray
        })
            c.Enabled = !on;
        btnRec.Text = on ? "■ Dừng quay (F9)" : "● Bắt đầu quay (F9)";
        btnRec.BackColor = on ? Color.FromArgb(60, 60, 60) : Color.FromArgb(220, 53, 69);
        if (!on) timer.Stop();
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
