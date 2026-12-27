using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using ScreenRecorderLib;
using Timer=System.Windows.Forms.Timer;

internal sealed record Preferences
{
    public string Display {get;set;}="";
    public string Input {get;set;}="";
    public string Output {get;set;}="";
    public string RecordKey {get;set;}="F9";
    public string PauseKey {get;set;}="F10";
    public string ShotKey {get;set;}="F8";
    public int Countdown {get;set;}
    public int Quality {get;set;}=70;
    public int MicVolume {get;set;}=100;
    public int SystemVolume {get;set;}=100;
    public bool Mono {get;set;}
    public bool Gate {get;set;}
    public bool Clicks {get;set;}
    public bool Bar {get;set;}
    public bool Upscale {get;set;}
    public bool Recovery {get;set;}
    public bool Software {get;set;}
    public bool Notifications {get;set;}=true;
    public bool Wgc {get;set;}
    static string PathName=>Path.Combine(Path.GetDirectoryName(L.FilePath)!,"preferences.json");
    internal static Preferences Read()
    {
        try
        {
            var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(PathName));
            if(p.Countdown is not (0 or 3 or 5 or 10) || p.Quality is <1 or >100 ||
               p.MicVolume is <0 or >100 || p.SystemVolume is <0 or >100 ||
               new[]{p.RecordKey,p.PauseKey,p.ShotKey}.Any(x=>!Hotkeys.Contains(x)))return new();
            return p;
        }
        catch{return new();}
    }
    internal static string[] Hotkeys=>Enumerable.Range(1,12).Select(i=>"F"+i).Concat(new[]{"Ctrl+Shift+R","Ctrl+Shift+P","Ctrl+Shift+S","Alt+F8","Alt+F9","Alt+F10"}).ToArray();
    internal void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllText(PathName+".new",JsonSerializer.Serialize(this));
        File.Move(PathName+".new",PathName,true);
    }
}

sealed partial class MainForm
{
    Preferences options=Program.SmokeTest?new():Preferences.Read();
    readonly RevealCombo displays=new();
    Screen[] screens;
    Screen SelectedScreen=>Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==options.Display)??Screen.PrimaryScreen!;
    readonly RevealButton pauseButton=ActionButton("Pause"),shotButton=ActionButton("Screenshot"),
        statsButton=ActionButton("Statistics"),advanced=ActionButton("Advanced");
    static RevealButton ActionButton(string name)=>new(){Text=L.T(name),BaseColor=Theme.Button,TabStop=true};
    void BuildQuickActions()
    {
        var buttons=new[]{shotButton,pauseButton,statsButton,advanced};
        for(int i=0;i<buttons.Length;i++)
        {
            buttons[i].SetBounds(24+i*181,331,167,34);
            home.Controls.Add(buttons[i]);
        }
        pauseButton.Click+=(_,_)=>PauseResume();
        statsButton.Click+=(_,_)=>ShowStats();
        advanced.Click+=(_,_)=>EditOptions();
        shotButton.Click+=(_,_)=>ChooseShot(shotButton);
    }
    void InitializeFeatures()
    {
        AddRow(pageSource,202,L.T("Display"),displays);
        RefreshDisplays();
        displays.SelectedIndexChanged+=(_,_)=>{
            if(displays.SelectedIndex<0 || screens==null)return;
            string device=screens[displays.SelectedIndex].DeviceName;
            if(options.Display!=device) {options.Display=device; region=Rectangle.Empty;UpdateRegionText();}
        };
        pageSource.VisibleChanged+=(_,_)=>{if(pageSource.Visible)RefreshDisplays();};
        var more=ActionButton("Advanced");
        more.SetBounds(550,284,165,32);
        more.Click+=(_,_)=>EditOptions();
        panelRec.Controls.Add(more);
        watchdog.Tick+=(_,_)=>MonitorRecording();
        UpdateActions();
        if(!Program.SmokeTest && IsHandleCreated)RegisterShortcuts();
    }
    void RefreshDisplays()
    {
        var list=Screen.AllScreens;
        if(screens!=null && screens.Select(s=>(s.DeviceName,s.Bounds)).SequenceEqual(list.Select(s=>(s.DeviceName,s.Bounds))))return;
        screens=null;
        displays.Items.Clear();
        foreach(var m in list)displays.Items.Add($"{m.DeviceName.Split('\\').Last()}   •   {m.Bounds.Width} × {m.Bounds.Height}");
        var selected=SelectedScreen;
        displays.SelectedIndex=Array.FindIndex(list,s=>s.DeviceName==selected.DeviceName);
        options.Display=selected.DeviceName; screens=list; region=Rectangle.Empty;
        UpdateRegionText();
    }
    bool editing;
    async void EditOptions()
    {
        if(editing || rec!=null || countdown!=null)return;
        editing=true;
        try
        {
            using var dialog=new AdvancedDialog(options);
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            var result=dialog.Value;
            if(result.Notifications!=options.Notifications)
                await Task.Run(()=>AgentSetup.Configure(AppContext.BaseDirectory,result.Notifications));
            if(IsDisposed)return;
            result.Save();
            options=result; RegisterShortcuts(); UpdateSummary();
        }
        catch(Exception ex){Program.Report("Settings",ex);}
        finally{editing=false;}
    }
    void UnregisterShortcuts(){for(int i=1;i<=3;i++)UnregisterHotKey(Handle,i);}
    void RegisterShortcuts()
    {
        UnregisterShortcuts();
        int id=0; var errors=new List<string>();
        foreach(string key in new[]{options.RecordKey,options.PauseKey,options.ShotKey})
        {
            uint mods=key.StartsWith("Ctrl+")?6u:key.StartsWith("Alt+")?1u:0u;
            var vk=Enum.Parse<Keys>(key.Split('+').Last());
            if(!RegisterHotKey(Handle,++id,mods|0x4000,(uint)vk))errors.Add(key);
        }
        if(errors.Count!=0)lblStatus.Text=L.T("Shortcut unavailable")+"  "+string.Join(", ",errors);
    }
    void Shortcut(int id)
    {
        if(OwnedForms.Any(f=>f.Modal)||picking ||!Enabled)return;
        if(id==1)Toggle();
        if(id==2)PauseResume();
        if(id==3)_=Screenshot(false);
    }
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    static void DwmFlushSafe(){try{DwmFlush();}catch{}}
    bool picking,paused,closeAfterSave,muted,lowSpace,checkingDisk;
    CancellationTokenSource countdown;
    string currentFile,recordSize,recordCodec;
    readonly Timer watchdog=new(){Interval=1000};
    Form bar,stats;
    Label meter;
    Button pauseTool,micTool;
    Label clock;
    long lastMs,lastFrames;
    double realFps;
    int diskCounter;
    void UpdateActions()
    {
        RefreshUpdateControls();
        pauseButton.Enabled=recording;
        pauseButton.Text=L.T(paused?"Resume":"Pause");
        statsButton.Enabled=recording;
        tVideos.Enabled=advanced.Enabled=rec==null && countdown==null;
        shotButton.Enabled=countdown==null && (rec==null||recording);
        tSource.Enabled=tSettings.Enabled=rec==null&&countdown==null;
        tRec.Enabled=rec==null||recording;
    }
    async Task StartCountdown()
    {
        if(countdown!=null){countdown.Cancel();return;}
        if(picking || editing || updating || IsDisposed || rec!=null)return;
        using var cts=new CancellationTokenSource();
        countdown=cts;
        try
        {
            UpdateActions();
            for(int n=options.Countdown;n>0;n--)
            {
                lblStatus.Text=$"{n}  •  {options.RecordKey}  {L.T("Cancel")}";
                tRec.Title=L.T("Cancel");
                await Task.Delay(1000,cts.Token);
            }
            if(options.Display!="" && SelectedScreen.DeviceName!=options.Display)
            {lblStatus.Text=L.T("Display unavailable");return;}
            if(region.Width>SelectedScreen.Bounds.Width-region.Left || region.Height>SelectedScreen.Bounds.Height-region.Top)
                region=Rectangle.Empty;
            if(!IsDisposed&&!updating)Start();
        }
        catch(OperationCanceledException){if(!IsDisposed)lblStatus.Text=L.T("Ready");}
        finally {countdown=null;if(!IsDisposed){UpdateActions();UpdateSummary();}}
    }
    void ChooseShot(Control origin)
    {
        if(recording){_=Screenshot(false);return;}
        var menu=new ContextMenuStrip();
        menu.Items.Add(L.T("Full screen"),null,async(_,_)=>await Screenshot(false));
        menu.Items.Add(L.T("Region"),null,async(_,_)=>await Screenshot(true));
        menu.Closed+=(_,_)=>BeginInvoke(menu.Dispose);
        menu.Show(origin,0,origin.Height);
    }
    async Task Screenshot(bool select)
    {
        if(picking||countdown!=null||(!recording&&rec!=null))return;
        picking=true;
        bool restore=!recording&&Visible;
        try
        {
            Directory.CreateDirectory(outDir);
            string path=Path.Combine(outDir,$"ScreenRec_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            if(recording)
            {
                if(!CaptureStill(path))lblStatus.Text=L.T("Snapshot unavailable");
                return;
            }
            var bounds=SelectedScreen.Bounds;
            if(restore)Hide();
            await Task.Delay(90); if(IsDisposed)return;
            if(select)
            {
                using var picker=new RegionForm(bounds);
                if(picker.ShowDialog()!=DialogResult.OK)return;
                var area=picker.Selected;area.Offset(bounds.Location);bounds=area;
                DwmFlushSafe();
            }
            using var image=new Bitmap(bounds.Width,bounds.Height,System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using(var g=Graphics.FromImage(image))g.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);
            await Task.Run(()=>image.Save(path,System.Drawing.Imaging.ImageFormat.Png));
            if(!IsDisposed)lblStatus.Text=L.T("Saved:")+" "+Path.GetFileName(path);
        }
        catch(Exception ex){if(!IsDisposed)lblStatus.Text=L.T("Error:")+" "+ex.Message;}
        finally{picking=false;if(restore&&!IsDisposed)RestoreFromTray();}
    }
    bool CaptureStill(string path)=>rec is Recorder engine && engine.TakeSnapshot(path);
    void PauseResume()
    {
        if(!recording || rec is not Recorder engine)return;
        try
        {
            if(paused){engine.Resume();sw.Start();}else{engine.Pause();sw.Stop();}
            paused=!paused;
            UpdateActions(); UpdateRecordingClock();
            lblStatus.Text=L.T(paused?"Paused":"Recording...");
            if(bar!=null)pauseTool.Text=pauseButton.Text;
        }catch(Exception ex){lblStatus.Text=ex.Message;}
    }
    void Mute()
    {
        if(!recording || paused || rec is not Recorder engine)return;
        try
        {
            if(!engine.GetDynamicOptionsBuilder().SetDynamicAudioOptions(new DynamicAudioOptions{
                InputVolume=muted?options.MicVolume/100f:0f}).Apply())return;
            muted=!muted;micTool.Text=L.T(muted?"Unmute":"Mute");
        }catch(Exception ex){lblStatus.Text=ex.Message;}
    }
    long FreeBytes(){try{return new DriveInfo(Path.GetPathRoot(outDir)!).AvailableFreeSpace;}catch{return long.MaxValue;}}
    void BeginMetrics()
    {
        lastMs=lastFrames=0;realFps=0;paused=muted=lowSpace=false;diskCounter=0;
        Environment.SetEnvironmentVariable("SCREENREC_PULL_STATS","1");
        Environment.SetEnvironmentVariable("SCREENREC_MIC_GATE",options.Gate?"1":"0");
    }
    void StartMonitor(Recorder engine)
    {
        watchdog.Start();
        if(!options.Bar)return;
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(4)};
        bar=Overlay(489,46);
        clock=new Label{Width=138,Height=32,TextAlign=ContentAlignment.MiddleCenter};
        panel.Controls.Add(clock);
        Button Add(string text,Action press)
        {
            var b=new Button{Text=L.T(text),Width=78,Height=32,BackColor=Theme.Button,FlatStyle=FlatStyle.Flat};
            b.FlatAppearance.BorderSize=0;
            b.Click+=(_,_)=>press();panel.Controls.Add(b);return b;
        }
        micTool=Add("Mute",Mute);micTool.Enabled=cbAudio.SelectedIndex is 1 or 3;
        pauseTool=Add("Pause",PauseResume); Add("PNG",()=>_=Screenshot(false));Add("Stop",Stop).BackColor=Color.FromArgb(163,38,48);
        bar.Controls.Add(panel);
        var move=new WindowDrag(bar,clock);
        clock.Cursor=Cursors.SizeAll;clock.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left)move.Begin(e.Location,false);};
        clock.Text="00:00:00";ShowExcluded(bar);
    }
    Form Overlay(int width,int height)
    {
        var r=SelectedScreen.WorkingArea;
        return new Form{ClientSize=new Size(width,height),StartPosition=FormStartPosition.Manual,
            Location=new Point(r.Left+(r.Width-width)/2,r.Top+12),FormBorderStyle=FormBorderStyle.None,
            TopMost=true,ShowInTaskbar=false,BackColor=Color.FromArgb(28,33,31),ForeColor=Color.White,Font=Font};
    }
    void ShowExcluded(Form form)
    {
        if(OperatingSystem.IsWindowsVersionAtLeast(10,0,19041)&&Recorder.SetExcludeFromCapture(form.Handle,true))form.Show();
        else {form.Hide();lblStatus.Text=L.T("Overlay unavailable");tray.ShowBalloonTip(2000,"ScreenRec",lblStatus.Text,ToolTipIcon.Warning);}
    }
    void ShowStats()
    {
        if(!recording)return;
        if(stats!=null && !stats.IsDisposed){stats.Close();return;}
        stats=Overlay(400,194);stats.Top+=52;
        meter=new Label{Dock=DockStyle.Fill,Padding=new Padding(16),Cursor=Cursors.Hand};
        meter.Click+=(_,_)=>stats.Close();stats.Controls.Add(meter);
        meter.Text=L.T("Statistics");ShowExcluded(stats);
    }
    async void MonitorRecording()
    {
        if(!recording || rec is not Recorder engine)return;
        long time=sw.ElapsedMilliseconds, frames=CaptureMetrics.Frames(engine);
        if(time>lastMs)realFps=(frames-lastFrames)*1000d/(time-lastMs);
        lastMs=time;lastFrames=frames;
        if(bar?.Visible==true)clock.Text=$"{sw.Elapsed:hh\\:mm\\:ss}  •  {(paused?0:realFps):0.#} fps";
        if(stats?.Visible==true)
        {
            long bytes=0;try{bytes=new FileInfo(currentFile).Length;}catch{}
            meter.Text=$"{recordCodec}    {recordSize}    {realFps:0.0} FPS\n{frames} frames    {bytes*.008/Math.Max(1,time):0.00} Mbps (file)\n"+
                CaptureMetrics.Read(cbSource.SelectedIndex!=2&&!options.Wgc,cbAudio.SelectedIndex!=2)+"\n\n"+L.T("Click to close");
        }
        if(++diskCounter%5!=0 || checkingDisk)return;
        checkingDisk=true;
        long remaining=await Task.Run(FreeBytes);
        checkingDisk=false;
        if(!recording || !ReferenceEquals(rec,engine))return;
        if(remaining<512L*1024*1024&&!lowSpace)
        {
            lowSpace=true;lblStatus.Text=L.T("Low disk space");
            tray.ShowBalloonTip(3000,"ScreenRec",lblStatus.Text,ToolTipIcon.Warning);
        }
        if(remaining<128L*1024*1024)Stop();
    }
    void StopMonitor()
    {
        watchdog.Stop();bar?.Dispose();stats?.Dispose();bar=stats=null;paused=false;
    }
    string FinishCapture(string file)
    {
        if(file!=null && file.EndsWith(".partial.mp4",StringComparison.OrdinalIgnoreCase))
        {
            try{var dest=file[..^12]+".mp4";File.Move(file,dest);return dest;}catch{}
        }
        return file;
    }
    void CloseFeatures(){StopMonitor();watchdog.Dispose();featureCard.StopAnimation();}
    void OpenRecordings()
    {
        try {Directory.CreateDirectory(outDir);using var f=new RecordingsDialog(outDir); f.ShowDialog(this);}
        catch(Exception ex){Program.Report("Recordings",ex);}
    }
}

static class CaptureMetrics
{
    [DllImport("ScreenRecorderLib.dll",ExactSpelling=true)]
    static extern int ScreenRecFrameCount();
    static bool nativeFrames=true;
    public static int Frames(Recorder engine)
    {
        if(nativeFrames)try{return ScreenRecFrameCount();}catch{nativeFrames=false;}
        return engine.CurrentFrameNumber;
    }
    [DllImport("ScreenRecorderLib.dll",EntryPoint="ScreenRecMetrics",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int ReadNative(System.Text.StringBuilder encoder,int length,out long missed,out long skew,out long overflow);
    public static string Read(bool duplication,bool audio)
    {
        try
        {
            var name=new System.Text.StringBuilder(256);ReadNative(name,name.Capacity,out long drops,out long drift,out long lost);
            return $"Encoder   {name}\nDXGI skipped   {(duplication?drops.ToString():"—")}\nA/V Δ (est.)   {(audio?drift/10000.0+" ms":"—")}   •   Audio overruns   {lost}";
        }catch{return "Encoder / DXGI / A/V   —";}
    }
}
