using ScreenRecorderLib;

sealed class AdvancedDialog:Form
{
    public Preferences Value {get;private set;}
    readonly Surface body=new(){AutoScroll=true};
    int y=8;
    Control Row(string name,Control c)
    {
        var label=new Label{Text=L.T(name),ForeColor=Color.White,BackColor=Color.Transparent,AutoEllipsis=true};
        label.SetBounds(8,y+5,221,28);
        c.SetBounds(235,y,300,30);c.AccessibleName=label.Text;
        body.Controls.AddRange(new[]{label,c});y+=42;
        return c;
    }
    void Section(string name)
    {
        var heading=new Label{Text=L.T(name),ForeColor=Theme.Mix(Theme.Accent,Color.White,.53),BackColor=Color.Transparent};
        heading.SetBounds(8,y+8,490,28);body.Controls.Add(heading); y+=40;
    }
    ToggleSwitch Flag(string name,bool value)=>(ToggleSwitch)Row(name,new ToggleSwitch{Checked=value,TabStop=true});
    RevealCombo SelectOne(string name,string[] choices,int index)
    {
        var c=new RevealCombo();c.Items.AddRange(choices);c.SelectedIndex=Math.Max(0,index);Row(name,c);return c;
    }
    NumericUpDown Number(string key,int value,int min=0)=>(NumericUpDown)Row(key,new NumericUpDown{
        Minimum=min,Maximum=100,Value=value,ForeColor=Color.White,BackColor=Theme.Field,BorderStyle=BorderStyle.FixedSingle});
    Func<string> Device(bool input,string selected)
    {
        var names=new List<string>{L.T("System default")};var ids=new List<string>{""};
        try
        {
            foreach(var device in Recorder.GetSystemAudioDevices(input?AudioDeviceSource.InputDevices:AudioDeviceSource.OutputDevices))
            {names.Add(device.FriendlyName);ids.Add(device.DeviceName);}
        }catch{}
        if(!ids.Contains(selected)){ids.Add(selected);names.Add(L.T("Device unavailable"));}
        var c=SelectOne(input?"Microphone":"System audio",names.ToArray(),ids.IndexOf(selected));
        return ()=>ids[c.SelectedIndex];
    }
    public AdvancedDialog(Preferences p)
    {
        Value=p;
        Text="ScreenRec   /   "+L.T("Advanced");StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(608,514);Font=new Font("Segoe UI",10);FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;ForeColor=Color.White;BackColor=Color.FromArgb(26,29,30);
        body.BackColor=BackColor;body.SetBounds(16,10,576,445);Controls.Add(body);
        Section("Recording");
        var countdown=SelectOne("Countdown",new[]{"0 s","3 s","5 s","10 s"},Array.IndexOf(new[]{0,3,5,10},p.Countdown));
        var profiles=new[]{55,70,88};
        var preset=SelectOne("Preset",new[]{"Performance","Balanced","High quality","Custom"}.Select(k=>L.T(k)).ToArray(),
            profiles.Contains(p.Quality)?Array.IndexOf(profiles,p.Quality):3);
        var quality=Number("Quality (%)",p.Quality,1);
        preset.SelectedIndexChanged+=(_,_)=>{if(preset.SelectedIndex is >=0 and <3)quality.Value=profiles[preset.SelectedIndex];};
        quality.ValueChanged+=(_,_)=>{if(preset.SelectedIndex is >=0 and <3 && quality.Value!=profiles[preset.SelectedIndex])preset.SelectedIndex=3;};
        var capture=SelectOne("Display capture",new[]{"DXGI Desktop Duplication","Windows Graphics Capture"},p.Wgc?1:0);
        var software=Flag("Force software encoding",p.Software);
        var upscale=Flag("Allow upscaling",p.Upscale);
        var recovery=Flag("Recoverable MP4 (fMP4)",p.Recovery);
        var clicks=Flag("Highlight mouse clicks",p.Clicks);
        var bar=Flag("Recording control bar",p.Bar);
        Section("Audio");
        var output=Device(false,p.Output); var vol=Number("System volume (%)",p.SystemVolume);
        var input=Device(true,p.Input); var mic=Number("Microphone volume (%)",p.MicVolume);
        var mono=Flag("Mic mono (channel 1)",p.Mono);
        var gate=Flag("Mic noise gate",p.Gate);
        Section("Shortcuts");
        var keys=Preferences.Hotkeys;
        var record=SelectOne("Record / Stop",keys,Array.IndexOf(keys,p.RecordKey));
        var pause=SelectOne("Pause / Resume",keys,Array.IndexOf(keys,p.PauseKey));
        var snap=SelectOne("Screenshot",keys,Array.IndexOf(keys,p.ShotKey));
        Section("Software update");
        var notify=Flag("Background notifications",p.Notifications);
        var ok=new RevealButton{BaseColor=Theme.Mix(Theme.Button,Theme.Accent,.65),Text=L.T("Apply"),TabStop=true};
        var cancel=new RevealButton{BaseColor=Theme.Button,Text=L.T("Cancel"),TabStop=true};
        ok.SetBounds(310,466,130,32);cancel.SetBounds(448,466,130,32);
        Controls.AddRange(new Control[]{ok,cancel});
        cancel.Click+=(_,_)=>Close();
        ok.Click+=(_,_)=>{
            if(new[]{record.SelectedIndex,pause.SelectedIndex,snap.SelectedIndex}.Distinct().Count()!=3)
            {MessageBox.Show(this,L.T("Choose different shortcuts."));return;}
            Value=p with{Quality=(int)quality.Value,Countdown=new[]{0,3,5,10}[countdown.SelectedIndex],Software=software.Checked,
                Recovery=recovery.Checked,Bar=bar.Checked,Clicks=clicks.Checked,Upscale=upscale.Checked,Wgc=capture.SelectedIndex==1,
                Input=input(),Output=output(),Mono=mono.Checked,Gate=gate.Checked,MicVolume=(int)mic.Value,SystemVolume=(int)vol.Value,
                RecordKey=keys[record.SelectedIndex],PauseKey=keys[pause.SelectedIndex],ShotKey=keys[snap.SelectedIndex],Notifications=notify.Checked};
            DialogResult=DialogResult.OK;
        };
    }
}
