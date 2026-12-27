using System.Diagnostics;

sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer tintTimer = new(){Interval=15};
    long tickColor;
    readonly double[] shownColor = new double[4];
    Color desiredAccent;
    bool dragActive;
    void InitializeTint()
    {
        desiredAccent=Theme.Accent;
        tintTimer.Tick+=(_,_)=>AdvanceTint(false);
        AdvanceTint(true);
    }
    void ChangeTint()
    {
        if(!settingsReady || !Hardware.Motion || Program.SmokeTest || !Visible) { AdvanceTint(true); return; }
        if(sldOpacity.Capture && Stopwatch.GetElapsedTime(tickColor).TotalMilliseconds>=33) {AdvanceTint(true); tickColor=Stopwatch.GetTimestamp(); return;}
        if(tintTimer.Enabled)return;
        tickColor=Stopwatch.GetTimestamp();
        tintTimer.Start();
    }
    void AdvanceTint(bool finish)
    {
        if(!finish && (dragActive || !Visible || WindowState==FormWindowState.Minimized)) {tintTimer.Stop(); return;}
        var rgb=settingsReady?desiredAccent:Theme.Accent;
        Span<double> target=stackalloc double[]{rgb.R,rgb.G,rgb.B,sldOpacity.Value*2.55};
        var now=Stopwatch.GetTimestamp();
        double dt=Math.Clamp(Stopwatch.GetElapsedTime(tickColor,now).TotalMilliseconds,1,40);
        tickColor=now;
        double delta=0;
        for(int i=0;i<4;i++) delta=Math.Max(delta,Math.Abs(target[i]-shownColor[i]));
        finish|=delta<.55||sldOpacity.Capture;
        double k=finish?1:1-Math.Exp(-dt/(12+62*delta/255));
        for(int i=0;i<4;i++) shownColor[i]+=(target[i]-shownColor[i])*k;
        if(finish)tintTimer.Stop();
        Color next=Color.FromArgb((int)Math.Round(shownColor[0]),(int)Math.Round(shownColor[1]),(int)Math.Round(shownColor[2]));
        int alpha=(int)Math.Round(shownColor[3]/2.55);
        bool accent=Theme.Accent.ToArgb()!=next.ToArgb();
        if(!accent && Theme.Opacity==alpha)return;
        Theme.Accent=next; Theme.Opacity=alpha;
        if(!settingsReady)return;
        if(!Theme.BlurOn && Theme.BgFollow)
        {
            foreach(var p in new[]{home,pageSource,pageSettings,panelRec,panelPers,panelUpd,panelAbout,panelLanguage,titleBar})
                p.BackColor=Theme.Bg;
        }
        if(accent)
        {
            btnUpdate.BaseColor=Theme.Mix(Theme.Button,next,.65);
            pageSettings.Invalidate(true);
            if(finish)featureCard.RefreshTheme();
        }
        if(Theme.BlurOn && !Theme.MicaActive && Theme.BgFollow) ApplyBlur();
        if(Theme.MicaActive && Theme.BgFollow) currentPage?.Invalidate(true);
    }
    void DragState(bool start)
    {
        dragActive=start;
        if(start)tintTimer.Stop();
        else if(settingsReady&&!IsDisposed)ChangeTint();
    }
}
