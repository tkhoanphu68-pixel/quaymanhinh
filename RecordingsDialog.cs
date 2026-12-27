using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualBasic.FileIO;


sealed class RecordingsDialog:Form
{
    readonly ListBox files=new(){BorderStyle=BorderStyle.None,BackColor=Theme.Field,ForeColor=Color.White,IntegralHeight=false};
    readonly TextBox search=new(){PlaceholderText=L.T("Search"),BackColor=Theme.Field,ForeColor=Color.White,BorderStyle=BorderStyle.FixedSingle};
    readonly RevealCombo order=new();
    readonly PictureBox image=new(){SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.Black};
    readonly Label meta=new(){ForeColor=Color.Gainsboro,AutoEllipsis=true};
    readonly string folder;
    FileInfo Current=>files.SelectedItem as FileInfo;
    FileInfo[] all=Array.Empty<FileInfo>();
    int generation,loadIndex;
    readonly SemaphoreSlim decoder=new(1);
    public RecordingsDialog(string dir)
    {
        folder=dir;Text="ScreenRec   /   "+L.T("Recordings");Font=new Font("Segoe UI",10);
        BackColor=Color.FromArgb(24,27,28);StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(724,400);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
        search.SetBounds(18,20,305,30);order.SetBounds(332,18,130,30);
        order.Items.AddRange(new[]{"Newest","Name","Size"}.Select(k=>L.T(k)).ToArray());order.SelectedIndex=0;
        files.SetBounds(18,62,400,274);files.DisplayMember="Name";files.HorizontalScrollbar=true;
        image.SetBounds(434,62,272,154);meta.SetBounds(434,222,274,118);
        Controls.AddRange(new Control[]{files,search,order,image,meta});
        files.SelectedIndexChanged+=(_,_)=>Preview();
        search.TextChanged+=(_,_)=>Filter();order.SelectedIndexChanged+=(_,_)=>Filter();
        void Add(string name,int x,int y,int width,Action run)
        {
            var b=new RevealButton{Text=L.T(name),BaseColor=Theme.Button,TabStop=true};
            b.SetBounds(x,y,width,32);Controls.Add(b);
            b.Click+=(_,_)=>{try{if(Current!=null||name=="Open folder")run();}catch(Exception ex){MessageBox.Show(this,ex.Message);}};
        }
        Add("Open folder",530,17,176,()=>Launch(dir));
        Add("Play",18,350,104,()=>Launch(Current.FullName));
        Add("Rename",130,350,118,Rename);
        Add("Copy path",256,350,146,()=>Clipboard.SetText(Current.FullName));
        Add("Recover",410,350,140,Recover);
        Add("Delete",558,350,148,Delete);
        files.DoubleClick+=(_,_)=>{if(Current!=null)Launch(Current.FullName);};
        Shown+=(_,_)=>Reload();
        FormClosed+=(_,_)=>{generation++;image.Image?.Dispose();};
    }
    static void Launch(string file){try{Process.Start(new ProcessStartInfo(file){UseShellExecute=true});}catch(Exception ex){MessageBox.Show(ex.Message);}}
    void Delete()
    {
        if(MessageBox.Show(this,Current.Name+"\n"+L.T("Move to Recycle Bin?"),Text,MessageBoxButtons.YesNo)!=DialogResult.Yes)return;
        FileSystem.DeleteFile(Current.FullName,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin);Reload();
    }
    void Rename()
    {
        var item=Current;
        var suffix=item.Name.EndsWith(".partial.mp4")?".partial.mp4":".mp4";
        var name=Microsoft.VisualBasic.Interaction.InputBox(L.T("Name"),Text,item.Name[..^suffix.Length]).Trim();
        if(name.Length==0||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return;
        File.Move(item.FullName,Path.Combine(folder,name+suffix));Reload();
    }
    async void Recover()
    {
        string path=Current.FullName;Enabled=false;
        try{await Task.Run(()=>Recovery.Copy(path));if(!IsDisposed)Reload();}
        catch(Exception ex){if(!IsDisposed)MessageBox.Show(this,ex.Message);}
        finally{if(!IsDisposed)Enabled=true;}
    }
    async void Reload()
    {
        int version=++loadIndex;
        try
        {
            var list=await Task.Run(()=>new DirectoryInfo(folder).GetFiles("*.mp4"));
            if(IsDisposed||version!=loadIndex)return;
            all=list;Filter();
        }catch(Exception ex){if(!IsDisposed)meta.Text=ex.Message;}
    }
    void Filter()
    {
        var q=all.Where(f=>f.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase));
        var items=order.SelectedIndex switch{1=>q.OrderBy(f=>f.Name),2=>q.OrderByDescending(f=>f.Length),_=>q.OrderByDescending(f=>f.LastWriteTimeUtc)};
        files.BeginUpdate();files.Items.Clear();files.Items.AddRange(items.ToArray());files.EndUpdate();
        if(files.Items.Count>0)files.SelectedIndex=0;else Preview();
    }
    async void Preview()
    {
        int v=++generation;var f=Current;
        image.Image?.Dispose();image.Image=null;
        meta.Text=f==null?L.T("No recordings"):$"{f.Length/1048576d:0.0} MB   •   {f.LastWriteTime:g}";
        if(f==null)return;
        await Task.Delay(150);
        if(v!=generation||IsDisposed)return;
        await decoder.WaitAsync();
        try
        {
            if(v!=generation||IsDisposed)return;
            var data=await Task.Run(()=>ReadShell(f.FullName));
            if(v!=generation||IsDisposed){data.Item1?.Dispose();return;}
            image.Image=data.Item1;meta.Text+="\n"+data.Item2;
        }
        catch{ /* Metadata handlers are optional on stripped Windows installations. */ }
        finally{decoder.Release();}
    }
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory{[PreserveSig]int GetImage(Size size,uint flags,out IntPtr bmp);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr bind,ref Guid id,out IShellItemImageFactory factory);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
    static (Bitmap,string) ReadShell(string path)
    {
        Bitmap result=null;string info="";
        try
        {
            var id=typeof(IShellItemImageFactory).GUID;
            if(SHCreateItemFromParsingName(path,IntPtr.Zero,ref id,out var shell)>=0)
            {
                try{if(shell.GetImage(new Size(384,216),8,out var hb)>=0){try{result=Image.FromHbitmap(hb);}finally{DeleteObject(hb);}}}
                finally{Marshal.ReleaseComObject(shell);}
            }
            dynamic app=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!);
            dynamic folder=app.NameSpace(Path.GetDirectoryName(path));
            dynamic item=folder.ParseName(Path.GetFileName(path));
            try
            {
                long Number(string name)=>Convert.ToInt64(item.ExtendedProperty("System."+name));
                var duration=TimeSpan.FromTicks(Number("Media.Duration"));
                info=$"{duration:hh\\:mm\\:ss}   •   {Number("Video.FrameWidth")} × {Number("Video.FrameHeight")}\n{Number("Video.FrameRate")/1000d:0.##} FPS   •   {item.ExtendedProperty("System.Video.Compression")}";
            }
            finally{Marshal.ReleaseComObject(item);Marshal.ReleaseComObject(folder);Marshal.ReleaseComObject(app);}
        }catch{}
        return(result,info);
    }
}
