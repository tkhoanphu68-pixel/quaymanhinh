using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenRecorderLib;

ApplicationConfiguration.Initialize();
Application.Run(new MainForm());

sealed class MainForm : Form
{
    // ---- Hotkey F9: bắt đầu / dừng quay (hoạt động cả khi cửa sổ đang ẩn) ----
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    const int WM_HOTKEY = 0x0312;
    const int HOTKEY_ID = 1;
    const uint VK_F9 = 0x78;

    readonly ComboBox cbAudio = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbRes   = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox cbFps   = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    readonly CheckBox chkCursor = new() { Text = "Hiện con trỏ chuột", Checked = true, AutoSize = true };
    readonly CheckBox chkTray   = new() { Text = "Thu nhỏ xuống khay khi quay", Checked = true, AutoSize = true };
    readonly Button btnRec = new() { Text = "● Bắt đầu quay (F9)", Height = 42 };
    readonly Button btnFolder = new() { Text = "Mở thư mục video", Height = 28 };
    readonly Label lblStatus = new() { Text = "Sẵn sàng", AutoSize = false, Height = 22, TextAlign = ContentAlignment.MiddleLeft };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "ScreenRec" };

    readonly string outDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "ScreenRec");

    Recorder rec;
    Stopwatch sw = new();
    bool recording;

    public MainForm()
    {
        Text = "ScreenRec – Quay màn hình siêu nhẹ";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(340, 330);
        Font = new Font("Segoe UI", 9.5f);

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

        int y = 15;
        void Row(string label, Control c)
        {
            Controls.Add(new Label { Text = label, Left = 15, Top = y + 4, Width = 110 });
            c.Left = 130; c.Top = y; c.Width = 195;
            Controls.Add(c);
            y += 36;
        }
        Row("Âm thanh:", cbAudio);
        Row("Độ phân giải:", cbRes);
        Row("FPS:", cbFps);

        chkCursor.Left = 15; chkCursor.Top = y; Controls.Add(chkCursor); y += 28;
        chkTray.Left = 15;   chkTray.Top = y;   Controls.Add(chkTray);   y += 38;

        btnRec.Left = 15; btnRec.Top = y; btnRec.Width = 310;
        btnRec.BackColor = Color.FromArgb(220, 53, 69); btnRec.ForeColor = Color.White;
        btnRec.FlatStyle = FlatStyle.Flat; btnRec.FlatAppearance.BorderSize = 0;
        btnRec.Font = new Font(Font, FontStyle.Bold);
        btnRec.Click += (_, _) => Toggle();
        Controls.Add(btnRec); y += 50;

        btnFolder.Left = 15; btnFolder.Top = y; btnFolder.Width = 310;
        btnFolder.Click += (_, _) => { Directory.CreateDirectory(outDir); Process.Start("explorer.exe", outDir); };
        Controls.Add(btnFolder); y += 36;

        lblStatus.Left = 15; lblStatus.Top = y; lblStatus.Width = 310;
        Controls.Add(lblStatus);

        timer.Tick += (_, _) => lblStatus.Text = $"● Đang quay  {sw.Elapsed:hh\\:mm\\:ss}";

        tray.Visible = false;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Hiện cửa sổ", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Dừng quay", null, (_, _) => { if (recording) Toggle(); });
        menu.Items.Add("Thoát", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
    }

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

    RecorderOptions BuildOptions()
    {
        // Độ phân giải đầu ra (giữ đúng tỉ lệ màn hình, số chẵn)
        var scr = Screen.PrimaryScreen.Bounds;
        int targetH = cbRes.SelectedIndex switch { 1 => 1080, 2 => 720, 3 => 480, _ => scr.Height };
        ScreenSize size = null;
        if (targetH < scr.Height)
        {
            int w = (int)Math.Round(scr.Width * (targetH / (double)scr.Height) / 2.0) * 2;
            size = new ScreenSize(w, targetH);
        }

        int fps = int.Parse((string)cbFps.SelectedItem);
        int audioMode = cbAudio.SelectedIndex; // 0 = hệ thống, 1 = hệ thống + mic, 2 = không

        var o = new RecorderOptions
        {
            SourceOptions = new SourceOptions
            {
                RecordingSources = { DisplayRecordingSource.MainMonitor }
            },
            OutputOptions = new OutputOptions
            {
                RecorderMode = RecorderMode.Video,
                OutputFrameSize = size,          // null = giữ nguyên độ phân giải gốc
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
                Encoder = new H264VideoEncoder
                {
                    BitrateMode = H264BitrateControlMode.Quality,
                    EncoderProfile = H264Profile.Main
                },
                Quality = 70
            },
            MouseOptions = new MouseOptions
            {
                IsMousePointerEnabled = chkCursor.Checked
            }
        };
        return o;
    }

    void Start()
    {
        try
        {
            Directory.CreateDirectory(outDir);
            string file = Path.Combine(outDir, $"ScreenRec_{DateTime.Now:yyyyMMdd_HHmmss}.mp4");

            rec = Recorder.CreateRecorder(BuildOptions());
            rec.OnRecordingComplete += (_, e) => BeginInvoke(() =>
            {
                lblStatus.Text = "Đã lưu: " + Path.GetFileName(e.FilePath);
                CleanupRecorder();
                tray.ShowBalloonTip(2000, "ScreenRec", "Đã lưu: " + Path.GetFileName(e.FilePath), ToolTipIcon.Info);
            });
            rec.OnRecordingFailed += (_, e) => BeginInvoke(() =>
            {
                SetUiRecording(false);
                lblStatus.Text = "Lỗi: " + e.Error;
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
            lblStatus.Text = "Lỗi: " + ex.Message;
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
        cbAudio.Enabled = cbRes.Enabled = cbFps.Enabled = chkCursor.Enabled = chkTray.Enabled = !on;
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
